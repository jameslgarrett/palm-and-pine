using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MealPlanner.Domain.Seeding;

namespace MealPlanner.Tests;

/// <summary>What was spent on groceries: what Claude Desktop recorded, and what somebody added.</summary>
public sealed class SpendingTests(MealPlannerApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task What_Claude_ordered_and_what_somebody_paid_in_a_store_are_added_up()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var today = await TodayAsync(alex);
        await using (var claude = await McpTests.ConnectAsync(app, alex))
            await McpTests.CallAsync(claude, "record_order", new() { ["store"] = "walmart", ["items"] = new[] { new { name = "Milk", category = "Refrigerated", price = 3m } }, ["total"] = 41.20m });

        await AddAsync(alex, "Farmers Market", 12.345m, today);
        await AddAsync(alex, "Walmart", 60, today.AddMonths(-1));

        Assert.Equal((53.55m, "Walmart 41.20, Farmers Market 12.35"), await MonthAsync(alex, today));   // Claude wrote "walmart"
        Assert.Equal((60m, "Walmart 60.00"), await MonthAsync(alex, today.AddMonths(-1)));

        // Another household sees none of it, and can't take it away.
        using var home = await app.SignInAsync("home");
        Assert.DoesNotContain("Farmers Market", await home.GetStringAsync("/api/spending", Ct));
        var market = (await PurchasesAsync(alex, today)).Single(p => p.GetProperty("store").GetString() == "Farmers Market").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await home.DeleteAsync($"/api/spending/{market}", Ct)).StatusCode);

        (await alex.DeleteAsync($"/api/spending/{market}", Ct)).EnsureSuccessStatusCode();
        Assert.Equal((41.20m, "Walmart 41.20"), await MonthAsync(alex, today));
    }

    [Fact]
    public async Task What_makes_no_sense_is_refused()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var today = await TodayAsync(alex);

        foreach (var (store, total, date) in new[] { ("", 5m, today), (new string('x', 61), 5m, today), ("Walmart", 0m, today), ("Walmart", -5m, today), ("Walmart", 100_000m, today), ("Walmart", 5m, today.AddDays(1)), ("Walmart", 5m, today.AddMonths(-13)) })
            Assert.Equal(HttpStatusCode.BadRequest, (await alex.PostAsJsonAsync("/api/spending", new { store, total, date }, Ct)).StatusCode);

        Assert.Empty(await PurchasesAsync(alex, today));
    }

    internal static async Task AddAsync(HttpClient person, string store, decimal total, DateOnly date) =>
        (await person.PostAsJsonAsync("/api/spending", new { store, total, date }, Ct)).EnsureSuccessStatusCode();

    /// <summary>On the server's clock, which decides what is still to come.</summary>
    internal static async Task<DateOnly> TodayAsync(HttpClient person)
    {
        var month = (await person.GetFromJsonAsync<JsonElement>("/api/spending", Ct)).GetProperty("months").EnumerateArray().Last().GetProperty("month").Deserialize<DateOnly>();
        var today = DateOnly.FromDateTime(DateTime.Now);
        return today.Month == month.Month ? today : month;
    }

    private static async Task<JsonElement> InAsync(HttpClient person, DateOnly day) =>
        (await person.GetFromJsonAsync<JsonElement>("/api/spending", Ct)).GetProperty("months").EnumerateArray().Single(m => m.GetProperty("month").Deserialize<DateOnly>() == new DateOnly(day.Year, day.Month, 1));

    private static async Task<List<JsonElement>> PurchasesAsync(HttpClient person, DateOnly month) => [.. (await InAsync(person, month)).GetProperty("purchases").EnumerateArray()];

    private static async Task<(decimal, string)> MonthAsync(HttpClient person, DateOnly day)
    {
        var month = await InAsync(person, day);
        return (month.GetProperty("total").GetDecimal(), string.Join(", ", month.GetProperty("byStore").EnumerateArray().Select(s => FormattableString.Invariant($"{s.GetProperty("store").GetString()} {s.GetProperty("total").GetDecimal():0.00}"))));
    }
}
