using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using MealPlanner.Domain.Meals;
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
    public async Task Who_wrote_down_their_own_week_hears_when_it_can_be_checked()
    {
        using var family = await FamilyAsync();
        await OwnPlanTests.ReadAsync(family.Kim, family.NextWeek, "Mon bean chili");
        var read = Assert.Single(await family.KimPhone.NoticesAsync(1));
        Assert.Equal($"Check your plan for the week of {family.NextWeek:MMMM d}", read.GetProperty("title").GetString());
        Assert.StartsWith($"/own-plan?week={family.NextWeek:yyyy-MM-dd}", read.GetProperty("page").GetString());

        await OwnPlanTests.ReadAsync(family.Kim, family.NextWeek, "Pretend to fail");
        Assert.Equal(["Nothing was changed. Open the app to try again."], (await family.KimPhone.NoticesAsync(2)).Skip(1).Select(n => n.GetProperty("body").GetString()));
    }

    /// <summary>
    /// Dinner is in half an hour and takes an hour, so it should have been started half an hour ago. The app looks as if it had
    /// been off since yesterday, and catches up.
    /// </summary>
    [Fact]
    public async Task Who_asked_for_it_hears_once_when_to_start_cooking()
    {
        using var family = await FamilyAsync();
        var dinner = DateTime.UtcNow.AddMinutes(30);
        var stew = await PlanDinnerAsync(family.Alex, DateOnly.FromDateTime(dinner), new("Crockpot Stew") { PrepMinutes = 10, CookMinutes = 50, Steps = [new("Cook it.")] });
        await DinnerIsAtAsync(family.Alex, $"{dinner:HH:mm}");
        await RemindAsync(family.Kim, new { start = "EveryDinner", minutesEarly = 0, takeOut = false, takeOutTime = "19:00" });

        await WasOffSinceYesterdayAsync(family);

        var notice = (await family.KimPhone.NoticesAsync(1))[0];
        var start = dinner.AddHours(-1);
        Assert.StartsWith($"Start the crockpot by {start.AddMinutes(-(start.Minute % 5)).ToString("h:mm tt", CultureInfo.InvariantCulture)}", notice.GetProperty("title").GetString());
        Assert.StartsWith($"Crockpot Stew takes 1h, and dinner is at {dinner.ToString("h:mm tt", CultureInfo.InvariantCulture)}", notice.GetProperty("body").GetString());
        Assert.Matches($"^/cook/{stew}\\?meal=[0-9a-f-]+&household=.", notice.GetProperty("page").GetString());
        await NothingElseComesAsync(family.Kim, family.KimPhone, notice.GetProperty("title").GetString()!);
        await NothingElseComesAsync(family.Alex, family.AlexPhone);   // who didn't ask for it
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Meat_for_tomorrow_comes_out_of_the_freezer_unless_they_eat_out_or_are_away(bool eatOut)
    {
        using var family = await FamilyAsync();
        var (now, tomorrow) = (DateTime.UtcNow, DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1));
        await PlanDinnerAsync(family.Alex, tomorrow, new("Lemon Chicken") { Ingredients = [new("Boneless chicken thighs", "2 lb", "MeatDeli")], Steps = [new("Cook it.")] }, eatOut);
        foreach (var person in new[] { family.Alex, family.Kim })
            await RemindAsync(person, new { start = "Off", minutesEarly = 30, takeOut = true, takeOutTime = $"{now:HH:mm}" });
        await CookingTests.AwayAsync(family.Alex, family.KimId, tomorrow);

        await WasOffSinceYesterdayAsync(family);

        if (!eatOut) Assert.Equal(["Take out the chicken thighs tonight"], await family.AlexPhone.TitlesAsync(1));
        await NothingElseComesAsync(family.Alex, family.AlexPhone, eatOut ? [] : ["Take out the chicken thighs tonight"]);
        await NothingElseComesAsync(family.Kim, family.KimPhone);   // who is away tomorrow
    }

    /// <summary>Kim's time to plan is now, and Alex's was two days ago.</summary>
    [Fact]
    public async Task Who_asked_for_it_hears_that_the_next_week_has_no_meals_until_it_has_some()
    {
        using var family = await FamilyAsync();
        var now = DateTime.UtcNow;
        var monday = KitchenClock.MondayOf(DateOnly.FromDateTime(now)).AddDays(7);
        await RemindToPlanAsync(family.Kim, now);
        await RemindToPlanAsync(family.Alex, now.AddDays(-2));

        await WasOffSinceYesterdayAsync(family);

        var notice = (await family.KimPhone.NoticesAsync(1))[0];
        var title = $"The week of {monday.ToString("MMMM d", CultureInfo.InvariantCulture)} has no meals yet";
        Assert.Equal(title, notice.GetProperty("title").GetString());
        Assert.StartsWith($"/?week={monday:yyyy-MM-dd}&household=", notice.GetProperty("page").GetString());
        await NothingElseComesAsync(family.Kim, family.KimPhone, title);
        await NothingElseComesAsync(family.Alex, family.AlexPhone);

        await PlanDinnerAsync(family.Alex, monday.AddDays(3), new("Lemon Chicken") { Steps = [new("Cook it.")] });
        await WasOffSinceYesterdayAsync(family);
        await NothingElseComesAsync(family.Kim, family.KimPhone, title, "Notifications work");
    }

    [Fact]
    public async Task Everybody_chooses_their_own_reminders()
    {
        using var family = await FamilyAsync();
        object kims = new { start = "SlowDinners", minutesEarly = 60, takeOut = true, takeOutTime = "20:15:00", planDay = "Saturday", planTime = "10:30:00" };
        await RemindAsync(family.Kim, kims);
        await DinnerIsAtAsync(family.Alex, "18:30");

        Assert.Equal("""{"start":"SlowDinners","minutesEarly":60,"takeOut":true,"takeOutTime":"20:15:00","planDay":"Saturday","planTime":"10:30:00","dinnerTime":"18:30:00"}""", await family.Kim.GetStringAsync("/api/reminders", Ct));
        Assert.Equal("""{"start":"Off","minutesEarly":30,"takeOut":false,"takeOutTime":"19:00:00","planDay":null,"planTime":"17:00:00","dinnerTime":"18:30:00"}""", await family.Alex.GetStringAsync("/api/reminders", Ct));
        foreach (var odd in new object[] { new { start = 7, minutesEarly = 0, takeOutTime = "19:00" }, new { start = "Off", minutesEarly = -1, takeOutTime = "19:00" }, new { start = "Off", minutesEarly = 0, takeOutTime = "25:00" }, new { start = "Off", minutesEarly = 0, takeOutTime = "19:00", planDay = 9, planTime = "10:00" } })
            Assert.Equal(HttpStatusCode.BadRequest, (await family.Kim.PutAsJsonAsync("/api/reminders", odd, Ct)).StatusCode);

        // An app that was open since before there was something new doesn't know about it, and leaves it as it is.
        await RemindAsync(family.Kim, new { start = "Off", minutesEarly = 60, takeOut = true, takeOutTime = "20:15:00" });
        Assert.Equal("Saturday", (await family.Kim.GetFromJsonAsync<JsonElement>("/api/reminders", Ct)).GetProperty("planDay").GetString());
        var profile = (await family.Alex.GetFromJsonAsync<JsonObject>("/api/profile", Ct))!;
        profile.Remove("dinnerTime");
        (await family.Alex.PutAsJsonAsync("/api/profile", profile, Ct)).EnsureSuccessStatusCode();
        Assert.Equal("18:30:00", (await family.Alex.GetFromJsonAsync<JsonElement>("/api/profile", Ct)).GetProperty("dinnerTime").GetString());
    }

    private static async Task<Guid> PlanDinnerAsync(HttpClient client, DateOnly day, RecipeEditingTests.RecipeInput recipe, bool eatOut = false)
    {
        var id = await RecipeEditingTests.AddAsync(client, recipe);
        var monday = day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
        var plan = await ApiTests.CreatePlanAsync(client, monday, (day.DayNumber - monday.DayNumber, id));
        if (eatOut) await PlanningTests.DineOutAsync(client, plan, day);
        return id;
    }

    private static async Task DinnerIsAtAsync(HttpClient client, string time)
    {
        var profile = (await client.GetFromJsonAsync<JsonObject>("/api/profile", Ct))!;
        profile["dinnerTime"] = time;
        (await client.PutAsJsonAsync("/api/profile", profile, Ct)).EnsureSuccessStatusCode();
    }

    private static async Task RemindAsync(HttpClient client, object wish) => (await client.PutAsJsonAsync("/api/reminders", wish, Ct)).EnsureSuccessStatusCode();

    private static Task RemindToPlanAsync(HttpClient client, DateTime at) =>
        RemindAsync(client, new { start = "Off", minutesEarly = 30, takeOut = false, takeOutTime = "19:00", planDay = $"{at.DayOfWeek}", planTime = $"{at:HH:mm}" });

    private async Task WasOffSinceYesterdayAsync(Family family) =>
        Assert.Equal(1, await app.ExecuteSqlAsync("""UPDATE "Households" SET "RemindedUntil" = now() - interval '1 day' WHERE "Name" = $1""", family.Household.Household));

    /// <summary>The app looks every second here. After a few looks, a test notice is the only new one.</summary>
    private static async Task NothingElseComesAsync(HttpClient client, PretendPhone phone, params string[] before)
    {
        await Task.Delay(TimeSpan.FromSeconds(3), Ct);
        (await phone.TestAsync(client)).EnsureSuccessStatusCode();
        Assert.Equal([.. before, "Notifications work"], await phone.TitlesAsync(before.Length + 1));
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
