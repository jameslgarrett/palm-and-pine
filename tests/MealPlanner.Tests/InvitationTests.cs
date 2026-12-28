namespace MealPlanner.Tests;

/// <summary>How an account gets into a household: only through a link that a member made, for one person, once.</summary>
public sealed class InvitationTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_invited_account_joins_as_that_family_member()
    {
        using var demo = await app.SignInAsync();
        var (person, token) = await InviteNewPersonAsync(demo, "Invited Aunt");
        var before = await PersonAsync(demo, person);
        var size = (await MembersAsync(demo)).Count;
        var email = await app.RegisterAsync();
        using var aunt = await app.SignInAsync(email, MealPlannerApp.NewAccountPassword);

        var invitation = await (await OpenAsync(aunt, token)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("Demo Household", invitation.GetProperty("household").GetString());
        Assert.Equal("Invited Aunt", invitation.GetProperty("member").GetString());
        Assert.Empty(await HouseholdsAsync(aunt));   // looking is not joining
        Assert.Equal("demo", (await (await AcceptAsync(aunt, token)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("subdomain").GetString());

        Assert.Equal(["demo"], await HouseholdsAsync(aunt));
        Assert.Equal(HttpStatusCode.OK, (await aunt.GetAsync("/api/recipes", Ct)).StatusCode);
        var after = await PersonAsync(aunt, person);
        Assert.Equal(email, after.GetProperty("signInEmail").GetString());
        Assert.Equal(before.GetProperty("likes").ToString(), after.GetProperty("likes").ToString());
        Assert.Equal(size, (await MembersAsync(demo)).Count);   // the same person, not one more
        await RemoveAsync(demo, person);
    }

    /// <summary>On a server anyone in the world can find the address, so having it must not be enough for an account.</summary>
    [Fact]
    public async Task Nobody_makes_an_account_without_an_invitation_that_still_works()
    {
        using var demo = await app.SignInAsync();
        var (person, token) = await InviteNewPersonAsync(demo, "Expected");
        static string NewEmail() => $"new-{Guid.NewGuid():N}@example.com";

        foreach (var wrong in new[] { null, "", "guess", new string('a', token.Length) })
            Assert.Equal(HttpStatusCode.Forbidden, (await app.RegisterWithAsync(wrong, NewEmail())).StatusCode);
        foreach (var sameAddress in new[] { "/auth/register/", "/AUTH/Register", "/auth/regist%65r" })
            Assert.Equal(HttpStatusCode.Forbidden, (await app.RegisterWithAsync("guess", NewEmail(), address: sameAddress)).StatusCode);

        var email = NewEmail();
        Assert.Equal(HttpStatusCode.OK, (await app.RegisterWithAsync(token, email)).StatusCode);
        using var expected = await app.SignInAsync(email, MealPlannerApp.NewAccountPassword);
        (await AcceptAsync(expected, token)).EnsureSuccessStatusCode();   // making the account didn't use it up
        Assert.Equal(HttpStatusCode.Forbidden, (await app.RegisterWithAsync(token, NewEmail())).StatusCode);   // joining did
        await RemoveAsync(demo, person);
    }

    [Fact]
    public async Task An_invitation_works_once()
    {
        using var demo = await app.SignInAsync();
        var (person, token) = await InviteNewPersonAsync(demo, "Only One");
        using var first = await app.SignInWithoutHouseholdAsync();
        using var second = await app.SignInWithoutHouseholdAsync();
        (await AcceptAsync(first, token)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NotFound, (await OpenAsync(second, token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AcceptAsync(second, token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await second.GetAsync("/api/recipes", Ct)).StatusCode);

        await RemoveAsync(demo, person);
        Assert.Equal(HttpStatusCode.NotFound, (await AcceptAsync(first, token)).StatusCode);   // nor to come back after being removed
        Assert.Equal(HttpStatusCode.Forbidden, (await first.GetAsync("/api/recipes", Ct)).StatusCode);
    }

    [Fact]
    public async Task Two_people_using_one_link_at_the_same_moment_do_not_both_get_in()
    {
        using var demo = await app.SignInAsync();
        for (var round = 0; round < 5; round++)
        {
            var (person, token) = await InviteNewPersonAsync(demo, "Contested");
            using var one = await app.SignInWithoutHouseholdAsync();
            using var other = await app.SignInWithoutHouseholdAsync();

            var answers = await Task.WhenAll(AcceptAsync(one, token), AcceptAsync(other, token));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.NotFound], answers.Select(a => a.StatusCode).Order());
            Assert.Single([.. await HouseholdsAsync(one), .. await HouseholdsAsync(other)]);
            await RemoveAsync(demo, person);
        }
    }

    [Fact]
    public async Task An_expired_invitation_lets_nobody_in()
    {
        using var demo = await app.SignInAsync();
        var (person, token) = await InviteNewPersonAsync(demo, "Too Late");
        var until = (await PersonAsync(demo, person)).GetProperty("invitedUntil").GetDateTimeOffset();
        Assert.InRange(until, DateTimeOffset.UtcNow.AddDays(7).AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(7));
        Assert.Equal(1, await app.ExecuteSqlAsync("""UPDATE "Invitations" SET "ExpiresAt" = now() - interval '1 second' WHERE "MemberId" = $1""", person));
        using var late = await app.SignInWithoutHouseholdAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await OpenAsync(late, token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AcceptAsync(late, token)).StatusCode);
        Assert.Empty(await HouseholdsAsync(late));
        Assert.Equal(JsonValueKind.Null, (await PersonAsync(demo, person)).GetProperty("invitedUntil").ValueKind);
        Assert.NotEqual(token, await InviteAsync(demo, person));   // and there can be a new one
        await RemoveAsync(demo, person);
    }

    [Fact]
    public async Task A_cancelled_or_replaced_link_stops_working()
    {
        using var demo = await app.SignInAsync();
        var (person, first) = await InviteNewPersonAsync(demo, "Changed Our Mind");
        using var account = await app.SignInWithoutHouseholdAsync();

        var second = await InviteAsync(demo, person);
        Assert.Equal(HttpStatusCode.NotFound, (await AcceptAsync(account, first)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await OpenAsync(account, second)).StatusCode);

        (await demo.DeleteAsync($"/api/members/{person}/invitation", Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await AcceptAsync(account, second)).StatusCode);
        Assert.Empty(await HouseholdsAsync(account));
        await RemoveAsync(demo, person);
    }

    [Fact]
    public async Task Only_a_member_can_invite()
    {
        using var demo = await app.SignInAsync();
        var person = await AddPersonAsync(demo, "Not Theirs");
        using var visitor = app.CreateApiClient();
        using var outsider = await app.SignInWithoutHouseholdAsync();
        using var home = await app.SignInAsync("home");
        foreach (var client in new[] { visitor, outsider, home })
        {
            client.DefaultRequestHeaders.Add("X-Tenant", "demo");
            client.DefaultRequestHeaders.Add("X-Active-Tenant", "demo");
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await PostInvitationAsync(visitor, person)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostInvitationAsync(outsider, person)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostInvitationAsync(home, person)).StatusCode);

        Assert.Equal(JsonValueKind.Null, (await PersonAsync(demo, person)).GetProperty("invitedUntil").ValueKind);
        await RemoveAsync(demo, person);
    }

    [Fact]
    public async Task A_member_who_opens_the_link_does_not_use_it_up()
    {
        using var demo = await app.SignInAsync();
        var (person, token) = await InviteNewPersonAsync(demo, "Someone Else");
        using var account = await app.SignInWithoutHouseholdAsync();

        Assert.True((await (await OpenAsync(demo, token)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("alreadyMember").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await AcceptAsync(demo, token)).StatusCode);

        (await AcceptAsync(account, token)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await PostInvitationAsync(demo, person)).StatusCode);   // signs in already
        await RemoveAsync(demo, person);
    }

    [Fact]
    public async Task Removing_a_member_ends_their_access_and_the_invitations_they_made()
    {
        using var demo = await app.SignInAsync();
        var (person, token) = await InviteNewPersonAsync(demo, "Leaving");
        using var leaving = await app.SignInWithoutHouseholdAsync();
        (await AcceptAsync(leaving, token)).EnsureSuccessStatusCode();
        var (friend, friendsToken) = await InviteNewPersonAsync(leaving, "Friend of Leaving");
        var (other, othersToken) = await InviteNewPersonAsync(demo, "Invited by Demo");
        using var account = await app.SignInWithoutHouseholdAsync();

        await RemoveAsync(demo, person);

        Assert.Equal(HttpStatusCode.Forbidden, (await leaving.GetAsync("/api/recipes", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AcceptAsync(account, friendsToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await OpenAsync(account, othersToken)).StatusCode);
        await RemoveAsync(demo, friend);
        await RemoveAsync(demo, other);
    }

    [Fact]
    public async Task The_last_person_who_can_sign_in_stays()
    {
        using var home = await app.SignInAsync("home");
        await RemoveOthersWhoSignInAsync(home, MealPlannerApp.HomeEmail);
        var self = (await MembersAsync(home)).Single(m => m.GetProperty("signInEmail").GetString() == MealPlannerApp.HomeEmail).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.Conflict, (await home.DeleteAsync($"/api/members/{self}", Ct)).StatusCode);

        Assert.Equal(["home"], await HouseholdsAsync(home));
    }

    [Fact]
    public async Task A_copy_of_the_database_opens_nothing()
    {
        using var demo = await app.SignInAsync();
        var (person, token) = await InviteNewPersonAsync(demo, "Backed Up");

        Assert.Equal(0, await app.ExecuteSqlAsync("""UPDATE "Invitations" SET "UpdatedAt" = now() WHERE "TokenHash" = $1""", token));
        await RemoveAsync(demo, person);
    }

    // ---- Helpers ----

    internal static async Task<Guid> AddPersonAsync(HttpClient member, string name)
    {
        var added = await member.PostAsJsonAsync("/api/members",
            new { name, likes = new[] { "Soup" }, dislikes = Array.Empty<string>(), dietaryRestrictions = Array.Empty<string>() }, Ct);
        added.EnsureSuccessStatusCode();
        return (await added.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    /// <summary>Adds a family member and makes their link. Remove the person when the test is done.</summary>
    internal static async Task<(Guid Person, string Token)> InviteNewPersonAsync(HttpClient member, string name)
    {
        var person = await AddPersonAsync(member, name);
        return (person, await InviteAsync(member, person));
    }

    /// <summary>Other tests leave accounts behind that were invited to the household.</summary>
    internal static async Task RemoveOthersWhoSignInAsync(HttpClient member, string email)
    {
        foreach (var other in (await MembersAsync(member)).Where(m => m.GetProperty("signInEmail").GetString() is { } theirs && theirs != email))
            await RemoveAsync(member, other.GetProperty("id").GetGuid());
    }

    private static async Task<string> InviteAsync(HttpClient member, Guid person)
    {
        var answer = await PostInvitationAsync(member, person);
        answer.EnsureSuccessStatusCode();
        return (await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("token").GetString()!;
    }

    private static Task<HttpResponseMessage> PostInvitationAsync(HttpClient client, Guid person) =>
        client.PostAsync($"/api/members/{person}/invitation", null, Ct);

    private static Task<HttpResponseMessage> OpenAsync(HttpClient client, string token) =>
        client.PostAsJsonAsync("/api/invitations/open", new { token }, Ct);

    private static Task<HttpResponseMessage> AcceptAsync(HttpClient client, string token) =>
        client.PostAsJsonAsync("/api/invitations/accept", new { token }, Ct);

    private static async Task RemoveAsync(HttpClient member, Guid person) =>
        (await member.DeleteAsync($"/api/members/{person}", Ct)).EnsureSuccessStatusCode();

    private static async Task<List<JsonElement>> MembersAsync(HttpClient client) =>
        [.. (await client.GetFromJsonAsync<JsonElement>("/api/members", Ct)).EnumerateArray()];

    private static async Task<JsonElement> PersonAsync(HttpClient client, Guid person) =>
        (await MembersAsync(client)).Single(m => m.GetProperty("id").GetGuid() == person);

    private static async Task<string?[]> HouseholdsAsync(HttpClient client) =>
        [.. (await client.GetFromJsonAsync<JsonElement>("/api/my-tenants", Ct)).EnumerateArray().Select(h => h.GetProperty("subdomain").GetString())];
}
