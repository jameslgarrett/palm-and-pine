using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using MealPlanner.ApiService.Notifications;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Tenancy;
using MealPlanner.Domain.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace MealPlanner.UnitTests;

/// <summary>What the daily backup relies on. NotificationTests has the rest, with the whole app.</summary>
public sealed class NotifierTests(EmptyDatabase postgres) : IClassFixture<EmptyDatabase>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Only_master_admins_hear_that_there_is_no_backup_and_it_says_whether_they_can_know()
    {
        var address = await postgres.AddDatabaseAsync();
        await using var phones = new PretendBackblaze(HttpStatusCode.Created);   // answers whatever the test wants, so it can play this part too
        using var web = new PublicWebReader(new ConfigurationBuilder().AddInMemoryCollection([new("RecipePages:TestSite", new Uri(phones.Address).Authority)]).Build(),
            NullLogger<PublicWebReader>.Instance);
        await using var services = new ServiceCollection()
            .AddDbContext<AppIdentityDbContext>(o => o.UseNpgsql(address)).AddDbContext<AppDbContext>(o => o.UseNpgsql(address))
            .AddScoped<ITenantContext, TenantContext>().BuildServiceProvider();
        using var notifier = new Notifier(services.GetRequiredService<IServiceScopeFactory>(), web, NullLogger<Notifier>.Instance);
        Task<bool> TellAsync() => notifier.TellMasterAdminsAsync(Notice.NoBackup("The key is wrong."), Ct);

        Assert.True(await TellAsync());   // nobody wants to know, so there is no reason to try again
        await using (var scope = services.CreateAsyncScope())
        {
            var accounts = scope.ServiceProvider.GetRequiredService<AppIdentityDbContext>();
            foreach (var name in new[] { "admin", "member" })
            {
                accounts.Users.Add(new() { Id = name, UserName = name, IsAdmin = name == "admin" });
                accounts.NotificationDevices.Add(Device(name, $"{phones.Address}/{name}"));
            }
            await accounts.SaveChangesAsync(Ct);
        }

        Assert.True(await TellAsync());
        Assert.Equal("/admin", Assert.Single(phones.Requests).Path);

        phones.Answer = _ => (HttpStatusCode.InternalServerError, "");
        Assert.False(await TellAsync());
    }

    internal static NotificationDevice Device(string user, string address)
    {
        using var keys = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var point = keys.ExportParameters(includePrivateParameters: false).Q;
        return new()
        {
            UserId = user, Address = address, Site = "https://dinner.example.com",
            PublicKey = Base64Url.EncodeToString([4, .. point.X!, .. point.Y!]), Secret = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16)),
        };
    }
}
