using System.Diagnostics;
using MealPlanner.Domain.Seeding;

namespace MealPlanner.Tests;

/// <summary>Busy evenings from a calendar's private link, served by a small website inside the test.</summary>
public sealed class CalendarTests(MealPlannerApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_busy_evening_gets_an_easy_dinner()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var monday = seeded.WeekStart.AddDays(7);
        var plan = await ApiTests.PlanWithClaudeAsync(alex, monday);
        Assert.False(EasyMonday(plan));

        (await AddAsync(alex, Link(app, monday))).EnsureSuccessStatusCode();
        Assert.True(EasyMonday(await ApiTests.ChangeWithClaudeAsync(alex, monday, plan.GetProperty("id").GetGuid(), "Something else on Monday")));
        Assert.True(EasyMonday(await ApiTests.PlanWithClaudeAsync(alex, monday)));

        var calendar = Assert.Single((await CalendarsAsync(alex)).GetProperty("calendars").EnumerateArray());
        (await alex.DeleteAsync($"/api/calendars/{calendar.GetProperty("id").GetGuid()}", Ct)).EnsureSuccessStatusCode();
        Assert.False(EasyMonday(await ApiTests.PlanWithClaudeAsync(alex, monday)));

        static bool EasyMonday(JsonElement plan) => plan.GetProperty("entries").EnumerateArray()
            .Single(e => e.GetProperty("slot").GetString() == "Dinner").GetProperty("isEasyNight").GetBoolean();
    }

    [Fact]
    public async Task The_next_two_weeks_are_shown_only_to_the_own_household()
    {
        var (mine, theirs) = (await app.SeedAsync(Scenario.PlannedWeek), await app.SeedAsync(Scenario.PlannedWeek));
        using var me = await app.SignInAsync(mine.Email, mine.Password);
        using var them = await app.SignInAsync(theirs.Email, theirs.Password);
        var evening = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);
        var added = await (await AddAsync(me, Link(app, evening).Replace("http://", " http://"))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Ct);

        var evenings = (await CalendarsAsync(me)).GetProperty("evenings").EnumerateArray().Select(d => d.GetString());
        Assert.Equal([$"{evening:yyyy-MM-dd}", $"{evening.AddDays(7):yyyy-MM-dd}"], evenings);

        var other = await CalendarsAsync(them);
        Assert.Empty(other.GetProperty("calendars").EnumerateArray());
        Assert.Empty(other.GetProperty("evenings").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await them.DeleteAsync($"/api/calendars/{added.GetProperty("id").GetGuid()}", Ct)).StatusCode);
    }

    /// <summary>A calendar that worked once may stop. The others still count, and the page says which one it is.</summary>
    [Fact]
    public async Task A_calendar_that_stops_working_is_pointed_out()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var evening = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);
        (await AddAsync(alex, Link(app, evening), "Works")).EnsureSuccessStatusCode();
        (await AddAsync(alex, Link(app, evening), "Stops")).EnsureSuccessStatusCode();
        await app.ExecuteSqlAsync("""UPDATE "HouseholdCalendars" SET "Address" = $1 WHERE "Name" = 'Stops'""", app.RecipeSite.Url("gone"));

        var calendars = await CalendarsAsync(alex);

        Assert.Equal(["Stops"], calendars.GetProperty("calendars").EnumerateArray()
            .Where(c => c.GetProperty("problem").ValueKind != JsonValueKind.Null).Select(c => c.GetProperty("name").GetString()));
        Assert.Equal(2, calendars.GetProperty("evenings").GetArrayLength());
    }

    [Theory]
    [InlineData("/about-us", "doesn’t lead to a calendar")]
    [InlineData("/nothing-here", "has no page at that address")]
    [InlineData("http://localhost:1/calendar.ics", "can’t be used")]       // inside the home network
    [InlineData("webcal://192.168.1.1/calendar.ics", "can’t be used")]
    [InlineData("file:///etc/passwd", "doesn’t lead to a calendar")]
    [InlineData("", "doesn’t lead to a calendar")]
    public async Task A_link_that_is_no_calendar_is_refused(string link, string reason)
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);

        var answer = await AddAsync(alex, link.StartsWith('/') ? app.RecipeSite.Url(link[1..]) : link);

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.Contains(reason, (await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("detail").GetString());
        Assert.Empty((await CalendarsAsync(alex)).GetProperty("calendars").EnumerateArray());
    }

    /// <summary>Whoever has the link can read the whole calendar, so it must not turn up anywhere else.</summary>
    [Fact]
    public async Task The_link_is_in_no_answer_no_log_and_no_trace()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var secret = $"private-{Guid.NewGuid():N}";
        using var test = new Activity("test") { ActivityTraceFlags = ActivityTraceFlags.Recorded }.Start();

        await alex.PostAsJsonAsync("/api/recipes/import", new { url = app.RecipeSite.Url("lemon-chicken") }, Ct);   // an ordinary page is traced
        (await AddAsync(alex, Link(app, seeded.WeekStart, secret))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await AddAsync(alex, app.RecipeSite.Url($"calendar/{secret}/breaks-off"))).StatusCode);
        Assert.DoesNotContain(secret, (await CalendarsAsync(alex)).ToString());

        var logged = await app.EverythingLoggedAsync(test.TraceId, step: "GET /api/calendars/", line: "Could not read 127.0.0.1");
        Assert.Contains("lemon-chicken", logged);   // this looks in the right place
        Assert.DoesNotContain(secret, logged);
    }

    /// <summary>A private link to a calendar with something at 6:30 PM every week on the day of <paramref name="busy"/>.</summary>
    internal static string Link(MealPlannerApp app, DateOnly busy, string secret = "private-1234") =>
        app.RecipeSite.Url($"calendar/{secret}/basic.ics?busy={busy:yyyy-MM-dd}");

    internal static Task<HttpResponseMessage> AddAsync(HttpClient client, string address, string name = "Choir") =>
        client.PostAsJsonAsync("/api/calendars", new { name, address }, Ct);

    private static Task<JsonElement> CalendarsAsync(HttpClient client) => client.GetFromJsonAsync<JsonElement>("/api/calendars", Ct);
}
