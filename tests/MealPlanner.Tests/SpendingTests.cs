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
    public async Task A_budget_says_what_is_left_of_the_month()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var today = await TodayAsync(alex);
        await AddAsync(alex, "Walmart", 120.50m, today);
        await AddAsync(alex, "Walmart", 400, today.AddMonths(-1));   // of another month's budget
        Assert.Equal((null, null), await BudgetAsync());

        (await SaveAsync(600)).EnsureSuccessStatusCode();
        Assert.Equal((600m, 479.50m), await BudgetAsync());
        await AddAsync(alex, "Farmers Market", 500, today);
        Assert.Equal((600m, -20.50m), await BudgetAsync());
        foreach (var odd in new decimal[] { 0, -5, 100_000 }) Assert.Equal(HttpStatusCode.BadRequest, (await SaveAsync(odd)).StatusCode);

        // Saving the household's other settings leaves it as it is, and Claude Desktop knows it.
        var profile = await alex.GetFromJsonAsync<JsonElement>("/api/profile", Ct);
        (await alex.PutAsJsonAsync("/api/profile", profile, Ct)).EnsureSuccessStatusCode();
        await using (var claude = await McpTests.ConnectAsync(app, alex))
        {
            var known = await McpTests.CallAsync(claude, "get_spending", []);
            Assert.Equal((600m, -20.50m), (known.GetProperty("monthlyBudget").GetDecimal(), known.GetProperty("leftThisMonth").GetDecimal()));
        }
        (await SaveAsync(null)).EnsureSuccessStatusCode();
        Assert.Equal((null, null), await BudgetAsync());

        Task<HttpResponseMessage> SaveAsync(decimal? budget) => alex.PutAsJsonAsync("/api/spending/budget", new { budget }, Ct);
        async Task<(decimal?, decimal?)> BudgetAsync()
        {
            var spending = await alex.GetFromJsonAsync<JsonElement>("/api/spending", Ct);
            return (spending.GetProperty("budget").Deserialize<decimal?>(), spending.GetProperty("left").Deserialize<decimal?>());
        }
    }

    /// <summary>Claude reads the photo of the receipt. What it passes on counts on the day of the receipt, and only once.</summary>
    [Fact]
    public async Task A_receipt_shown_to_Claude_counts_on_its_own_day_and_only_once()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var today = await TodayAsync(alex);
        var day = new DateOnly(today.Year, today.Month, 1).AddDays(-3);
        await ApiTests.AddByShortcutAsync(alex, "Oat milk");   // asked for long after that trip
        await ApiTests.GroceriesAsync(alex, seeded.PlanId);
        await using var claude = await McpTests.ConnectAsync(app, alex);
        var items = new object[] { new { name = "Oat milk", category = "Refrigerated", price = 3.49m, amount = "2" }, new { name = "Bananas", category = "Produce" } };

        var recorded = await RecordAsync($"{day:yyyy-MM-dd}", 18.20m);
        Assert.Equal(("Walmart", $"{day:yyyy-MM-dd}", 0), (recorded.GetProperty("store").GetString(), recorded.GetProperty("date").GetString(), recorded.GetProperty("neededItemsBought").GetArrayLength()));
        Assert.Contains("There is a purchase at Walmart", await ErrorAsync($"{day:yyyy-MM-dd}", 18.20m));
        await AddAsync(alex, "Walmart", 7, day);
        Assert.Contains("already", await ErrorAsync($"{day:yyyy-MM-dd}", 7));   // somebody typed it in the app
        Assert.Contains("still to come", await ErrorAsync($"{today.AddDays(2):yyyy-MM-dd}", 5));
        Assert.Contains("yyyy-MM-dd", await ErrorAsync("last Tuesday", 5));
        Assert.Equal((25.20m, "Walmart 25.20"), await MonthAsync(alex, day));

        await RecordAsync($"{day:yyyy-MM-dd}", 18.20m, secondTime: true);
        Assert.Equal((43.40m, "Walmart 43.40"), await MonthAsync(alex, day));
        Assert.Contains((await ApiTests.GroceriesAsync(alex, seeded.PlanId)), g => g.Key == "Oat milk" && !g.Value.GetProperty("alreadyHave").GetBoolean());

        // The app shows what was in it, to this household only. Claude can look it up too.
        var receipt = recorded.GetProperty("orderId").GetGuid();
        Assert.Equal(["Bananas  ", "Oat milk 2 3.49"], (await alex.GetFromJsonAsync<JsonElement>($"/api/spending/{receipt}", Ct)).EnumerateArray()
            .Select(i => $"{i.GetProperty("name").GetString()} {i.GetProperty("amount").GetString()} {i.GetProperty("price")}"));
        using var home = await app.SignInAsync("home");
        Assert.Equal(HttpStatusCode.NotFound, (await home.GetAsync($"/api/spending/{receipt}", Ct)).StatusCode);
        var known = (await McpTests.CallAsync(claude, "get_spending", new() { ["months"] = 2 })).GetProperty("months").EnumerateArray().First();
        Assert.Equal(($"{day:yyyy-MM}", 43.40m, 3), (known.GetProperty("month").GetString(), known.GetProperty("total").GetDecimal(), known.GetProperty("purchases").GetArrayLength()));

        Task<JsonElement> RecordAsync(string date, decimal total, bool secondTime = false) =>
            McpTests.CallAsync(claude, "record_order", new() { ["store"] = "walmart", ["items"] = items, ["total"] = total, ["date"] = date, ["secondTime"] = secondTime });
        async Task<string?> ErrorAsync(string date, decimal total) => (await RecordAsync(date, total)).GetProperty("error").GetString();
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
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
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
