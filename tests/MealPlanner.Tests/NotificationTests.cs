using System.Diagnostics;
using MealPlanner.Domain.Seeding;

namespace MealPlanner.Tests;

/// <summary>Who is told what on their phone. A small website inside the test plays Apple's and Google's part.</summary>
public sealed class NotificationTests(MealPlannerApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Family(MealPlannerApp.SeededHousehold Household, HttpClient Alex, HttpClient Kim, PretendPhone AlexPhone, PretendPhone KimPhone, Guid KimId) : IDisposable
    {
        public DateOnly NextWeek => Household.WeekStart.AddDays(7);
        public void Dispose() { Alex.Dispose(); Kim.Dispose(); AlexPhone.Dispose(); KimPhone.Dispose(); }
    }

    /// <summary>A household with two people who both turned notifications on.</summary>
    private async Task<Family> FamilyAsync(string kimsPhone = "kim")
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var kim = await app.SignInWithoutHouseholdAsync();
        var (person, token) = await InvitationTests.InviteNewPersonAsync(alex, "Kim");
        (await kim.PostAsJsonAsync("/api/invitations/accept", new { token }, Ct)).EnsureSuccessStatusCode();
        return new(seeded, alex, kim, await new PretendPhone(app.RecipeSite, "alex").TurnOnAsync(alex), await new PretendPhone(app.RecipeSite, kimsPhone).TurnOnAsync(kim), person);
    }

    private static Task<HttpResponseMessage> SendForReviewAsync(HttpClient who, Guid plan) => who.PostAsync($"/api/plans/{plan}/submit-review", null, Ct);

    [Fact]
    public async Task Who_asked_for_a_week_hears_when_it_is_planned_and_the_others_when_it_is_up_for_review()
    {
        using var family = await FamilyAsync();
        var plan = (await ApiTests.PlanWithClaudeAsync(family.Alex, family.NextWeek)).GetProperty("id").GetGuid();
        var planned = Assert.Single(await family.AlexPhone.NoticesAsync(1));
        Assert.Equal($"The week of {family.NextWeek:MMMM d} is planned", planned.GetProperty("title").GetString());
        Assert.StartsWith("/review?household=", planned.GetProperty("page").GetString());

        (await SendForReviewAsync(family.Alex, plan)).EnsureSuccessStatusCode();
        Assert.Equal([$"Review the week of {family.NextWeek:MMMM d}"], await family.KimPhone.TitlesAsync(1));

        (await family.AlexPhone.TestAsync(family.Alex)).EnsureSuccessStatusCode();
        Assert.Equal([planned.GetProperty("title").GetString(), "Notifications work"], await family.AlexPhone.TitlesAsync(2));   // and not about the review
    }

    [Fact]
    public async Task They_also_hear_about_changes_and_about_a_week_that_could_not_be_planned()
    {
        using var family = await FamilyAsync();
        (await family.Kim.PostAsJsonAsync($"/api/plans/{family.Household.PlanId}/refine", new { feedback = "More soup" }, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(["Your changes are ready"], await family.KimPhone.TitlesAsync(1));

        (await family.Kim.PostAsJsonAsync("/api/plans/generate", new { weekStart = $"{family.NextWeek:yyyy-MM-dd}", instructions = "Pretend to fail" }, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(["Your changes are ready", $"The week of {family.NextWeek:MMMM d} could not be planned"], await family.KimPhone.TitlesAsync(2));
    }

    [Fact]
    public async Task Somebody_who_left_the_household_hears_nothing_more()
    {
        using var family = await FamilyAsync();
        using var another = await new PretendPhone(app.RecipeSite, "another").TurnOnAsync(family.Alex);
        (await family.Alex.DeleteAsync($"/api/members/{family.KimId}", Ct)).EnsureSuccessStatusCode();

        // Kim is out, so the one who sends it is the only one left. A second relative proves that it was sent at all.
        using var sam = await app.SignInWithoutHouseholdAsync();
        var (_, token) = await InvitationTests.InviteNewPersonAsync(family.Alex, "Sam");
        (await sam.PostAsJsonAsync("/api/invitations/accept", new { token }, Ct)).EnsureSuccessStatusCode();
        (await SendForReviewAsync(sam, family.Household.PlanId)).EnsureSuccessStatusCode();

        Assert.Single(await family.AlexPhone.TitlesAsync(1));
        Assert.Single(await another.TitlesAsync(1));   // on each of Alex's devices
        (await family.KimPhone.TestAsync(family.Kim)).EnsureSuccessStatusCode();
        Assert.Equal(["Notifications work"], await family.KimPhone.TitlesAsync(1));
    }

    [Fact]
    public async Task A_phone_that_is_gone_is_forgotten_and_one_with_a_problem_is_kept()
    {
        using var family = await FamilyAsync(kimsPhone: "gone");
        using var refuses = await new PretendPhone(app.RecipeSite, "refuses").TurnOnAsync(family.Kim);
        Assert.Contains("no longer takes notifications", await ProblemAsync(await family.KimPhone.TestAsync(family.Kim)));
        Assert.Contains("127.0.0.1 refused the notification (error 403)", await ProblemAsync(await refuses.TestAsync(family.Kim)));

        (await SendForReviewAsync(family.Alex, family.Household.PlanId)).EnsureSuccessStatusCode();

        for (var tries = 0; tries < 50 && await IsKnownAsync(family.KimPhone); tries++) await Task.Delay(200, Ct);
        Assert.False(await IsKnownAsync(family.KimPhone));
        Assert.True(await IsKnownAsync(refuses));

        async Task<bool> IsKnownAsync(PretendPhone phone) => (await family.Kim.GetAsync($"/api/notifications/devices/{phone.Id}", Ct)).IsSuccessStatusCode;
    }

    /// <summary>The address comes from whoever adds a device. The app must not be talked into sending things around the home network.</summary>
    [Fact]
    public async Task Nothing_is_sent_into_the_home_network()
    {
        using var alex = await app.SignInWithoutHouseholdAsync();
        using var phone = new PretendPhone(app.RecipeSite, "home");
        var sneaky = JsonSerializer.SerializeToNode(phone.Answer)!;
        sneaky["address"] = phone.Address.Replace("127.0.0.1", "localhost");   // the same website, but only its number is let through
        var added = await (await alex.PostAsJsonAsync("/api/notifications/devices", sneaky, Ct)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Ct);

        var answer = await alex.PostAsync($"/api/notifications/devices/{added.GetProperty("id").GetGuid()}/test", null, Ct);

        Assert.Contains("can’t be reached", await ProblemAsync(answer));
        Assert.Empty(app.RecipeSite.Pushed(phone.Name));
    }

    [Theory]
    [InlineData("address", "not an address")]
    [InlineData("address", "ftp://example.com/1")]
    [InlineData("publicKey", "BAAA")]
    [InlineData("publicKey", "BAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAE")]   // the right length, but no key
    [InlineData("secret", "?")]
    [InlineData("secret", "AAAA")]
    public async Task An_answer_no_browser_gives_is_refused(string field, string value)
    {
        using var alex = await app.SignInWithoutHouseholdAsync();
        using var phone = new PretendPhone(app.RecipeSite, "odd");
        var answer = JsonSerializer.SerializeToNode(phone.Answer)!;
        answer[field] = value;
        Assert.Equal(HttpStatusCode.BadRequest, (await alex.PostAsJsonAsync("/api/notifications/devices", answer, Ct)).StatusCode);
    }

    [Fact]
    public async Task A_device_belongs_to_whoever_turned_it_on_last()
    {
        using var alex = await app.SignInWithoutHouseholdAsync();
        using var kim = await app.SignInWithoutHouseholdAsync();
        using var shared = await new PretendPhone(app.RecipeSite, "shared").TurnOnAsync(alex);
        var alexs = $"/api/notifications/devices/{shared.Id}";

        Assert.Equal(HttpStatusCode.NotFound, (await kim.GetAsync(alexs, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await shared.TestAsync(kim)).StatusCode);
        await kim.DeleteAsync(alexs, Ct);
        Assert.Equal(HttpStatusCode.OK, (await alex.GetAsync(alexs, Ct)).StatusCode);

        await shared.TurnOnAsync(kim);
        Assert.Equal(HttpStatusCode.NotFound, (await alex.GetAsync(alexs, Ct)).StatusCode);
        (await shared.TestAsync(kim)).EnsureSuccessStatusCode();
        Assert.Single(await shared.TitlesAsync(1));
    }

    [Fact]
    public async Task Everybody_gets_the_same_key_also_at_the_same_moment()
    {
        await app.ExecuteSqlAsync("""DELETE FROM "NotificationKeys" """);
        using var alex = await app.SignInWithoutHouseholdAsync();
        var keys = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
            (await alex.GetFromJsonAsync<JsonElement>("/api/notifications/key", Ct)).GetProperty("publicKey").GetString()));
        Assert.Single(keys.Distinct());
    }

    /// <summary>Anybody who has the address can't read or forge a message, but could still find out whose phone it is.</summary>
    [Fact]
    public async Task Sending_shows_up_in_the_trace_of_who_did_it_but_not_the_phones_address()
    {
        using var family = await FamilyAsync(kimsPhone: "refuses");
        using var test = new Activity("test").SetIdFormat(ActivityIdFormat.W3C).Start();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/plans/{family.Household.PlanId}/submit-review");
        request.Headers.Add("traceparent", test.Id);
        (await family.Alex.SendAsync(request, Ct)).EnsureSuccessStatusCode();

        var logged = await app.EverythingLoggedAsync(test.TraceId, step: "send notifications", line: "127.0.0.1 refused a notification (403)");

        Assert.Contains("No device took it.", logged);
        Assert.DoesNotContain(family.KimPhone.Name, logged);
    }

    private static async Task<string> ProblemAsync(HttpResponseMessage answer)
    {
        Assert.Equal(HttpStatusCode.BadGateway, answer.StatusCode);
        return (await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("detail").GetString()!;
    }
}
