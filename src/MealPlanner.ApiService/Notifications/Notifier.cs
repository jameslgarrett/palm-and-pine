using System.Buffers.Text;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Web;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Notifications;

/// <summary>
/// Tells people something while the app is closed, on every device where they turned that on. The message goes to the maker of
/// their browser (Apple, Google, Mozilla or Microsoft), who passes it on and can't read it: https://web.dev/articles/push-notifications-web-push-protocol
/// </summary>
public sealed class Notifier(IServiceScopeFactory scopes, PublicWebReader web, ILogger<Notifier> logger) : BackgroundService
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan WorthReadingFor = TimeSpan.FromDays(1);   // a phone that is off until then gets nothing

    // The service's own name, which ServiceDefaults already listens to.
    private static readonly ActivitySource Trace = new(typeof(Notifier).Assembly.GetName().Name!);

    /// <param name="Household">Whose members to tell. Null: the master admins, whatever their household.</param>
    private sealed record Message(Notice Notice, Guid? Household, string? Only, string? Except, ActivityContext AskedBy);

    private readonly Channel<Message> _waiting = Channel.CreateUnbounded<Message>();

    /// <summary>Tells one member, if they are still in this household by now.</summary>
    public void TellMember(Guid household, string userId, Notice notice) => Queue(new(notice, household, userId, null, Asking));

    /// <summary>Tells everybody in the household but the one who did it.</summary>
    public void TellOthers(Guid household, string? userId, Notice notice) => Queue(new(notice, household, null, userId, Asking));

    /// <summary>Answers whether somebody can know by now, so that the caller can try again later.</summary>
    public Task<bool> TellMasterAdminsAsync(Notice notice, CancellationToken ct) => TellAsync(new(notice, null, null, null, Asking), ct);

    private static ActivityContext Asking => Activity.Current?.Context ?? default;

    private void Queue(Message message) => _waiting.Writer.TryWrite(message);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in _waiting.Reader.ReadAllAsync(stoppingToken))
        {
            try { await TellAsync(message, stoppingToken); }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested) { logger.LogError(ex, "Nobody was told “{Title}”", message.Notice.Title); }
        }
    }

    private async Task<bool> TellAsync(Message message, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var accounts = scope.ServiceProvider.GetRequiredService<AppIdentityDbContext>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var notice = message.Notice;
        List<string> people;
        if (message.Household is { } household)
        {
            people = await db.Members.IgnoreQueryFilters()
                .Where(m => m.TenantId == household && m.IdentityUserId != null && m.IdentityUserId != message.Except)
                .Where(m => message.Only == null || m.IdentityUserId == message.Only)
                .Select(m => m.IdentityUserId!).Distinct().ToListAsync(ct);
            // Somebody with two households may have the other one open.
            var name = await db.Households.IgnoreQueryFilters().Where(h => h.Id == household).Select(h => h.Subdomain).FirstOrDefaultAsync(ct);
            notice = notice with { Page = $"{notice.Page}?household={Uri.EscapeDataString(name ?? "")}" };
        }
        else people = await accounts.Users.Where(u => u.IsAdmin).Select(u => u.Id).ToListAsync(ct);

        var devices = await accounts.NotificationDevices.AsNoTracking().Where(d => people.Contains(d.UserId)).ToListAsync(ct);
        if (devices.Count == 0) return true;

        using var step = Trace.StartActivity("send notifications", ActivityKind.Internal, message.AskedBy);
        step?.SetTag("notification.title", notice.Title).SetTag("notification.devices", devices.Count);
        var key = await KeyAsync(accounts, ct);
        var problems = await Task.WhenAll(devices.Select(d => SendAsync(key, d, notice, ct)));

        var gone = devices.Where((_, i) => problems[i] is { Gone: true }).Select(d => d.Id).ToList();
        if (gone.Count > 0) await accounts.NotificationDevices.Where(d => gone.Contains(d.Id)).ExecuteDeleteAsync(ct);
        if (problems.All(p => p is not null)) step?.SetStatus(ActivityStatusCode.Error, "No device took it.");
        return problems.Any(p => p is null or { Gone: true });
    }

    /// <param name="Gone">Its owner turned notifications off, or removed the app. It will never work again.</param>
    /// <param name="Words">What went wrong, for the person who tries it out.</param>
    public sealed record Problem(bool Gone, string Words);

    /// <summary>Sends it to one device. Answers null when the browser's maker took it, which is all that anybody can know.</summary>
    public async Task<Problem?> SendAsync(NotificationKey key, NotificationDevice device, Notice notice, CancellationToken ct)
    {
        var host = new Uri(device.Address).Host;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Patience);
        try
        {
            using var signature = new VapidAuthentication(key.PublicKey, key.PrivateKey) { Subject = device.Site };
            var to = new PushSubscription { Endpoint = device.Address };
            to.SetKey(PushEncryptionKeyName.P256DH, device.PublicKey);
            to.SetKey(PushEncryptionKeyName.Auth, device.Secret);
            // Its address is made up by whoever adds a device, so it goes the same guarded way as other addresses that people type.
            await new PushServiceClient(web.SecretClient) { AutoRetryAfter = false }.RequestPushMessageDeliveryAsync(to,
                new PushMessage(JsonSerializer.Serialize(notice, JsonSerializerOptions.Web)) { TimeToLive = (int)WorthReadingFor.TotalSeconds, Urgency = PushMessageUrgency.High },
                signature, limit.Token);
            return null;
        }
        catch (PushServiceClientException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            logger.LogInformation("{Host} no longer knows a device, so it is forgotten here too", host);
            return new(true, "This device no longer takes notifications. Turn them off and on again.");
        }
        catch (PushServiceClientException ex)
        {
            logger.LogWarning("{Host} refused a notification ({Status}): {Answer}", host, (int)ex.StatusCode, ex.Message);
            return new(false, $"{host} refused the notification (error {(int)ex.StatusCode}).");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or IOException or OperationCanceledException or CryptographicException)
        {
            logger.LogWarning("{Host} did not take a notification: {Reason}", host, ex.GetType().Name);
            return new(false, $"{host} can’t be reached. Check this computer’s internet connection.");
        }
    }

    /// <summary>This copy's key. Made when the first person turns notifications on.</summary>
    public static async Task<NotificationKey> KeyAsync(AppIdentityDbContext accounts, CancellationToken ct)
    {
        if (await accounts.NotificationKeys.AsNoTracking().FirstOrDefaultAsync(ct) is { } saved) return saved;

        using var pair = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var made = pair.ExportParameters(includePrivateParameters: true);
        // Two people at the same moment must get the same one.
        await accounts.Database.ExecuteSqlAsync($"""
            INSERT INTO "NotificationKeys" ("Id", "PublicKey", "PrivateKey")
            VALUES (1, {Base64Url.EncodeToString([4, .. made.Q.X!, .. made.Q.Y!])}, {Base64Url.EncodeToString(made.D)}) ON CONFLICT DO NOTHING
            """, ct);
        return await accounts.NotificationKeys.AsNoTracking().FirstAsync(ct);
    }
}
