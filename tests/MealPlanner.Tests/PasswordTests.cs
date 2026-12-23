namespace MealPlanner.Tests;

/// <summary>Changing a password, the way the form in Your Profile does it.</summary>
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
    [InlineData(Old, "short", "PasswordTooShort")]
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

    private static Task<HttpResponseMessage> SignInAsync(HttpClient client, string email, string password) =>
        client.PostAsJsonAsync("/auth/login", new { email, password }, Ct);

    private static Task<HttpResponseMessage> ChangeAsync(HttpClient client, string oldPassword, string newPassword) =>
        client.PostAsJsonAsync("/auth/manage/info", new { oldPassword, newPassword }, Ct);
}
