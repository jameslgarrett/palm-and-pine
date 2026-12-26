using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace MealPlanner.Tests;

/// <summary>
/// A phone with notifications turned on. It decrypts what arrives with code of its own, written after the standard
/// (https://www.rfc-editor.org/rfc/rfc8291), and refuses a message without the app's valid signature, as a real one does.
/// </summary>
public sealed class PretendPhone(RecipeSite site, string name) : IDisposable
{
    /// <summary>The address the app was open at. The app has to give it to the phone's maker, as a contact.</summary>
    public string Site { get; init; } = "https://dinner.example.com";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly ECDiffieHellman _keys = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
    private readonly byte[] _secret = RandomNumberGenerator.GetBytes(16);

    /// <summary>A name that starts with "gone" or "refuses" does that.</summary>
    public string Name { get; } = $"{name}-{Guid.NewGuid():N}";
    public string Address => site.Url($"push/{Name}");
    public Guid Id { get; private set; }

    public object Answer => new { address = Address, publicKey = Base64Url.EncodeToString(Point(_keys)), secret = Base64Url.EncodeToString(_secret), site = Site };

    public async Task<PretendPhone> TurnOnAsync(HttpClient account)
    {
        var answer = await account.PostAsJsonAsync("/api/notifications/devices", Answer, Ct);
        Id = (await answer.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        return this;
    }

    public Task<HttpResponseMessage> TestAsync(HttpClient account) => account.PostAsync($"/api/notifications/devices/{Id}/test", null, Ct);

    /// <summary>What is on the screen once this many have arrived.</summary>
    public async Task<List<JsonElement>> NoticesAsync(int count)
    {
        for (var tries = 0; tries < 100 && site.Pushed(Name).Count < count; tries++) await Task.Delay(200, Ct);
        return [.. site.Pushed(Name).Select(Read)];
    }

    public async Task<List<string?>> TitlesAsync(int count) => [.. (await NoticesAsync(count)).Select(n => n.GetProperty("title").GetString())];

    private JsonElement Read(RecipeSite.Push push)
    {
        CheckSignature(push.Authorization);
        Assert.Equal("aes128gcm", push.Encoding);

        var (salt, sender, text) = (push.Body[..16], push.Body[21..86], push.Body[86..]);
        using var theirs = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new() { X = sender[1..33], Y = sender[33..] } });
        var shared = HKDF.DeriveKey(HashAlgorithmName.SHA256, _keys.DeriveRawSecretAgreement(theirs.PublicKey), 32, _secret,
            [.. "WebPush: info\0"u8, .. Point(_keys), .. sender]);
        var key = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 16, salt, "Content-Encoding: aes128gcm\0"u8.ToArray());
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 12, salt, "Content-Encoding: nonce\0"u8.ToArray());

        var read = new byte[text.Length - 16];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(nonce, text.AsSpan(..^16), text.AsSpan(^16..), read);
        return JsonElement.Parse(read.AsSpan(..read.AsSpan().LastIndexOf((byte)2)));   // the end of the text, before any padding
    }

    private void CheckSignature(string authorization)
    {
        var parts = authorization["vapid ".Length..].Split(',', StringSplitOptions.TrimEntries).ToDictionary(p => p[..1], p => p[2..]);
        var (token, point) = (parts["t"].Split('.'), Base64Url.DecodeFromChars(parts["k"]));
        using var app = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new() { X = point[1..33], Y = point[33..] } });
        Assert.True(app.VerifyData(Encoding.ASCII.GetBytes($"{token[0]}.{token[1]}"), Base64Url.DecodeFromChars(token[2]), HashAlgorithmName.SHA256));

        var claims = JsonElement.Parse(Base64Url.DecodeFromChars(token[1]));
        // The package leaves out the port. The real ones have none.
        Assert.Equal(($"http://{new Uri(Address).Host}", Site), (claims.GetProperty("aud").GetString(), claims.GetProperty("sub").GetString()));
        Assert.InRange(DateTimeOffset.FromUnixTimeSeconds(claims.GetProperty("exp").GetInt64()), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(24));
    }

    private static byte[] Point(ECDiffieHellman keys)
    {
        var point = keys.ExportParameters(includePrivateParameters: false).Q;
        return [4, .. point.X!, .. point.Y!];
    }

    public void Dispose() => _keys.Dispose();
}
