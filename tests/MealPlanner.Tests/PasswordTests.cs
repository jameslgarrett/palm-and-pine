using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace MealPlanner.Tests;

/// <summary>Changing a password, the way the form in Your Profile does it, and choosing a new one with a link after forgetting it.</summary>
public sealed class PasswordTests(MealPlannerApp app)
{
    private const string Old = MealPlannerApp.NewAccountPassword, New = "Changed!Pass456";
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_changed_password_works_and_the_old_one_does_not()
    {
        var email = await app.RegisterAsync();
        using var visitor = app.CreateApiClient();
        var earlier = await (await SignInAsync(visitor, email, Old)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        using var client = await app.SignInAsync(email, Old);

        (await ChangeAsync(client, Old, New)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(visitor, email, Old)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(visitor, email, New)).StatusCode);
        // Someone who signed in with the old password, on another device, can't keep renewing that sign-in.
        var renewal = await visitor.PostAsJsonAsync("/auth/refresh", new { refreshToken = earlier.GetProperty("refreshToken").GetString() }, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, renewal.StatusCode);
    }

    [Theory]
    [InlineData("Not!TheRight1", New, "PasswordMismatch")]
    [InlineData(Old, "Short!7", "PasswordTooShort")]   // one too few, and nothing else is wrong with it
    public async Task A_refused_change_says_why_and_keeps_the_password(string current, string next, string reason)
    {
        var email = await app.RegisterAsync();
        using var client = await app.SignInAsync(email, Old);

        var answer = await ChangeAsync(client, current, next);

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.True((await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors").TryGetProperty(reason, out _));
        using var visitor = app.CreateApiClient();
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(visitor, email, Old)).StatusCode);
    }

    /// <summary>Five wrong passwords close one account. Somebody who tries one password on every account never gets that far.</summary>
    [Fact]
    public async Task Guessing_on_many_accounts_is_soon_over_for_that_address_only()
    {
        var email = await app.RegisterAsync();
        var address = MealPlannerApp.PretendAddress();
        using var guesser = app.CreateApiClient(address);

        // All at the same moment, because then none of them has been found wrong yet when the last one comes in.
        var guesses = await Task.WhenAll(Enumerable.Range(0, 30).Select(n => SignInAsync(guesser, $"guess-{n}@example.com", "Not!TheRight1")));

        Assert.Equal(10, guesses.Count(g => g.StatusCode == HttpStatusCode.Unauthorized));
        var refused = guesses.Where(g => g.StatusCode == HttpStatusCode.TooManyRequests).ToList();
        Assert.Equal(20, refused.Count);
        Assert.All(refused, r => Assert.InRange(r.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 300));
        foreach (var sameAddress in new[] { "/auth/login", "/auth/login/", "/AUTH/Login", "/auth/logi%6e" })
            Assert.Equal(HttpStatusCode.TooManyRequests, (await guesser.PostAsJsonAsync(sameAddress, new { email, password = Old }, Ct)).StatusCode);

        using var visitor = app.CreateApiClient();
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(visitor, email, Old)).StatusCode);
        // The web app's server says where somebody really comes from, so nobody gets another address by naming one. Here that is
        // this computer, which has not guessed too often.
        using var web = new HttpClient { BaseAddress = new(app.WebUrl) };
        web.DefaultRequestHeaders.Add("X-Forwarded-For", address);
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(web, email, Old)).StatusCode);
    }

    [Fact]
    public async Task A_whole_party_can_sign_in_from_one_address()
    {
        var email = await app.RegisterAsync();
        using var visitor = app.CreateApiClient();
        for (var person = 0; person < 15; person++) Assert.Equal(HttpStatusCode.OK, (await SignInAsync(visitor, email, Old)).StatusCode);
    }

    [Fact]
    public async Task Who_forgot_their_password_chooses_a_new_one_with_a_link_that_works_once()
    {
        var email = await app.RegisterAsync();
        using var visitor = app.CreateApiClient();
        var earlier = await (await SignInAsync(visitor, email, Old)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        for (var guess = 0; guess < 5; guess++) await SignInAsync(visitor, email, "Not!TheRight1");
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(visitor, email, Old)).StatusCode);   // too many guesses, so even the right one

        var token = await LinkAsync(email.ToUpperInvariant());

        Assert.Equal(email, (await (await visitor.PostAsJsonAsync("/api/password-links/open", new { token }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("email").GetString());
        var refused = await UseAsync(visitor, token, "short");
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.True((await refused.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors").TryGetProperty("PasswordTooShort", out _));
        Assert.Equal(HttpStatusCode.NoContent, (await UseAsync(visitor, token, New)).StatusCode);   // refusing one didn't use up the link

        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(visitor, email, New)).StatusCode);   // at once
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(visitor, email, Old)).StatusCode);
        var renewal = await visitor.PostAsJsonAsync("/auth/refresh", new { refreshToken = earlier.GetProperty("refreshToken").GetString() }, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, renewal.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await UseAsync(visitor, token, "Another!Pass7")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(visitor, email, New)).StatusCode);
    }

    [Fact]
    public async Task A_link_that_is_used_twice_at_the_same_moment_works_for_one()
    {
        var email = await app.RegisterAsync();
        var token = await LinkAsync(email);
        using var visitor = app.CreateApiClient();
        string[] passwords = [.. Enumerable.Range(0, 6).Select(n => $"Racing!Pass{n}")];

        var answers = await Task.WhenAll(passwords.Select(password => UseAsync(visitor, token, password)));

        Assert.Equal(HttpStatusCode.NoContent, Assert.Single(answers, a => a.StatusCode != HttpStatusCode.NotFound).StatusCode);
        var winner = passwords[Array.FindIndex(answers, a => a.IsSuccessStatusCode)];
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(visitor, email, winner)).StatusCode);
    }

    [Theory]
    [InlineData("replaced")]
    [InlineData("expired")]
    [InlineData("made up")]
    public async Task A_link_that_is_not_good_any_more_changes_nothing(string how)
    {
        var email = await app.RegisterAsync();
        var token = await LinkAsync(email);
        if (how == "replaced") await LinkAsync(email);
        else if (how == "made up") token = new('A', token.Length);
        else Assert.Equal(1, await app.ExecuteSqlAsync("""
            UPDATE "PasswordLinks" SET "ExpiresAt" = now() - interval '1 minute' FROM "AspNetUsers" WHERE "UserId" = "Id" AND "Email" = $1
            """, email));
        using var visitor = app.CreateApiClient();

        Assert.Equal(HttpStatusCode.NotFound, (await visitor.PostAsJsonAsync("/api/password-links/open", new { token }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await UseAsync(visitor, token, New)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(visitor, email, Old)).StatusCode);
    }

    [Fact]
    public async Task Only_a_master_admin_makes_a_link_and_the_database_does_not_keep_it()
    {
        var email = await app.RegisterMemberAsync("demo");
        using var member = await app.SignInAsync(email, Old);
        using var admin = await app.SignInAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsJsonAsync("/api/password-links", new { email = MealPlannerApp.DemoEmail }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync("/api/password-links", new { email = "nobody@example.com" }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync("/api/password-links", new { email = " " }, Ct)).StatusCode);

        var token = await LinkAsync(email);
        Assert.Equal(0, await app.ExecuteSqlAsync("""UPDATE "PasswordLinks" SET "ExpiresAt" = "ExpiresAt" WHERE "TokenHash" = $1""", token));
    }

    /// <summary>A master admin who forgot their own password can't sign in to make a link. Whoever runs the app can, in Aspire.</summary>
    [Fact]
    public async Task Aspire_makes_a_link_for_whoever_runs_the_app()
    {
        var email = await app.RegisterAsync();

        var made = await MakeInAspireAsync(email);

        Assert.True(made.Success, made.Message);
        var link = new Uri(made.Data!.Value);
        Assert.Equal($"{app.WebUrl}/new-password", link.GetLeftPart(UriPartial.Path));
        using var visitor = app.CreateApiClient();
        Assert.Equal(HttpStatusCode.NoContent, (await UseAsync(visitor, link.Fragment[1..], New)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(visitor, email, New)).StatusCode);

        var refused = await MakeInAspireAsync("nobody@example.com");
        Assert.Equal((false, "Nobody signs in with this email address."), (refused.Success, refused.Message));
    }

    /// <summary>What "Make Link" in Master Admin does.</summary>
    private async Task<string> LinkAsync(string email)
    {
        using var admin = await app.SignInAsync();
        var made = await admin.PostAsJsonAsync("/api/password-links", new { email }, Ct);
        made.EnsureSuccessStatusCode();
        return (await made.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("token").GetString()!;
    }

    /// <summary>What <c>aspire resource apiservice password-link --email …</c> does.</summary>
    private Task<ExecuteCommandResult> MakeInAspireAsync(string email) => app.App.ResourceCommands.ExecuteCommandAsync(
        "apiservice", "password-link", new InteractionInputCollection([new() { Name = "email", InputType = InputType.Text, Value = email }]));

    private static Task<HttpResponseMessage> UseAsync(HttpClient client, string token, string password) =>
        client.PostAsJsonAsync("/api/password-links/use", new { token, password }, Ct);

    private static Task<HttpResponseMessage> SignInAsync(HttpClient client, string email, string password) =>
        client.PostAsJsonAsync("/auth/login", new { email, password }, Ct);

    private static Task<HttpResponseMessage> ChangeAsync(HttpClient client, string oldPassword, string newPassword) =>
        client.PostAsJsonAsync("/auth/manage/info", new { oldPassword, newPassword }, Ct);
}
