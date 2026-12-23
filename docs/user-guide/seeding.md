# Ready-made households for tests

Many tests need a household in a certain state first: a week that is planned, or one whose review has just ended. Clicking
your way there takes time, and some states can't be reached by clicking at all, because an hour has to pass.

A **scenario** makes that state in one step. It adds a new household with a person who can sign in, a week of dinners and the
recipes for them. The same scenarios work in the dashboard, in a terminal and in tests.

```mermaid
flowchart LR
    dashboard["Aspire dashboard"] --> command
    terminal["Terminal: aspire resource"] --> command
    tests["Tests of the whole app"] --> command
    command["The seed command<br/>SeedCommand.cs"] --> plant
    small["Small tests with only a database"] --> plant
    plant["Scenarios.PlantAsync"] --> database[("Postgres")]
```

[`Scenario.cs`](../../src/MealPlanner.Domain/Seeding/Scenario.cs) is the list of scenarios, and
[`Scenarios.cs`](../../tests/MealPlanner.Seed/Scenarios.cs) makes them.
[`SeedCommand.cs`](../../src/MealPlanner.AppHost/SeedCommand.cs) offers them through Aspire, and
[a tour of the AppHost](aspire-tour.md#a-command-of-our-own) explains that file.

## The scenarios

| Scenario | What it makes | Use it when | Endpoints it is tried with |
| --- | --- | --- | --- |
| `planned-week` | This week has two dinners and is open for review | you need any plan to work with: its meals, its groceries or its PDFs | `GET /api/plans/current`<br>`GET /api/plans/{id}`<br>`GET /api/plans/{id}/pdf`<br>`GET /api/plans/{id}/menu-pdf`<br>`POST /api/plans/{id}/finalize`<br>`GET /api/plans/{id}/shopping-list/pdf`<br>`GET /api/plans/{id}/shopping-list` |
| `review-over` | This week's review time ended an hour ago, and nothing has noticed yet | you test what happens once the time for the review is over | `GET /api/plans/{id}` |

A test compares this list with the code, so it can't fall behind. The dashboard and the terminal show the same texts.

This is what the person from `planned-week` sees after signing in:

<img src="images/seeded-week.jpg" width="260" alt="This Week with the two dinners of the scenario, Seeded Lemon Chicken and Seeded Bean Chili"> <img src="images/seeded-groceries.jpg" width="260" alt="The grocery list of the same week, with chicken thighs, black beans, lemons and an onion">

Every scenario keeps to the same rules, so tests can't get in each other's way:

- **It only adds.** Each run makes a new household and a new person, both with a random part in their name. Nothing that was
  there changes, so you can run the same scenario as often as you like.
- **All or nothing.** Everything is saved in one transaction. A run that fails halfway leaves nothing behind.
- **Nobody real.** The address ends in `example.com`, and the password is made up on the spot. The database keeps only its
  hash, so the answer is the one place to read it.
- **Not in the app itself.** The API and the MCP server know the names of the scenarios, but don't contain the code that makes
  them.

## Try one by hand

Use a [second copy](aspire-tour.md#run-a-second-copy), not the one your family uses: there is no command to remove a household
again. The command exists only when you ask for it with `SEED_COMMAND=true`:

```bash
SEED_COMMAND=true WEB_PORT=18116 aspire start --isolated --apphost src/MealPlanner.AppHost
```

### In the dashboard

1. Open the **⋯** menu of `apiservice` and choose **Seed a Scenario**. It stays grey until the API is healthy.

   ![The menu of apiservice in the dashboard, with Seed a Scenario between Stop and Restart](images/dashboard-seed-menu.jpg)

2. Choose a scenario, then **Seed a Scenario**. The list below the choice says what each one makes and when to use it.

   ![The dialog of the seed command, with what each scenario makes and when to use it](images/dashboard-seed.jpg)

3. Choose **View response** in the message that appears. It has the email address and password to sign in with. In this picture
   the password is left out.

   ![The answer of the seed command as JSON: scenario, household, email, password, plan and week](images/dashboard-seed-response.jpg)

### In a terminal

```bash
aspire resource apiservice seed --scenario planned-week --apphost src/MealPlanner.AppHost
```

With `--help` instead of `--scenario planned-week` you get the list of scenarios. The answer is the same JSON. It is all that goes to standard output, so a
script can use it:

```bash
aspire resource apiservice seed --scenario planned-week --apphost src/MealPlanner.AppHost 2>/dev/null | jq -r .email
```

## Which kind of test?

| What you test | What has to run | Start from |
| --- | --- | --- |
| A calculation, such as `ProteinClassifier.Infer` | Nothing | Plain values. It needs no household |
| A rule that lives in a database query, such as what belongs on a grocery list | Postgres | [`Scenarios.PlantAsync`](#small-tests-with-only-a-database) |
| Sign-in, the API, background work | The whole app | [`app.SeedAsync`](#tests-of-the-whole-app) |
| What somebody sees and taps | The whole app and Chrome | [`app.SeedAsync`, then the browser](#tests-in-the-browser) |

This project has only the last two kinds today, and no separate unit tests. [Testing the whole app](aspire-testing.md) says
why its tests start everything. The first two kinds are for when you want many quick checks of one rule.

## Tests of the whole app

The tests start the real AppHost with `SEED_COMMAND=true`. `SeedAsync` in
[`MealPlannerApp.cs`](../../tests/MealPlanner.Tests/MealPlannerApp.cs) then runs the command through Aspire, the way the
dashboard does:

```csharp
var arguments = new InteractionInputCollection([new() { Name = "scenario", InputType = InputType.Choice, Value = scenario }]);
var result = await App.ResourceCommands.ExecuteCommandAsync("apiservice", "seed", arguments);
```

So a test that seeds also proves that the command works. In a test it takes one line, and a second one signs in:

```csharp
var seeded = await app.SeedAsync(Scenario.PlannedWeek);
using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
```

`alex` is an ordinary `HttpClient`, signed in as a person who belongs to that one household.

### One rule, tested thoroughly

A plan is open for review for a while, and then becomes final. The API looks for such plans when it starts and every 15 minutes.
Without a scenario, a test would have to wait for the review to end. With one, it begins an hour after:

```csharp
var (over, open) = (await app.SeedAsync(Scenario.ReviewOver), await app.SeedAsync(Scenario.PlannedWeek));
Assert.Equal("InReview", await StatusAsync(over));

await app.RestartApiAsync();

for (var tries = 0; tries < 40 && await StatusAsync(over) != "Finalized"; tries++) await Task.Delay(250, Ct);
Assert.Equal("Finalized", await StatusAsync(over));
Assert.Equal("InReview", await StatusAsync(open));
```

The same thing in the app, before and after the restart. Look at the line under **Meals**:

<img src="images/review-over-before.jpg" width="260" alt="Meals before the restart: the week is In Review"> <img src="images/review-over-after.jpg" width="260" alt="Meals after the restart: the same week is Finalized">

Four habits make this test worth having. They fit any rule:

1. **Check the state before.** If the week were already final, the rest would prove nothing.
2. **Do the real thing.** The test restarts the API, as a restarted computer would. It doesn't call the code directly.
3. **Seed one that must not change.** The open week catches a rule that is too eager.
4. **Break the code once.** Change `<=` to `>=` in
   [`PlanningScheduler.cs`](../../src/MealPlanner.ApiService/Scheduling/PlanningScheduler.cs), and this test fails. A test that
   can't fail proves nothing.

For a rule about privacy, seed two of the same scenario. One person must get "not found" for the other's plan:

```csharp
Assert.Equal(HttpStatusCode.NotFound, (await alex.GetAsync($"/api/plans/{other.PlanId}", Ct)).StatusCode);
```

[`SeedTests.cs`](../../tests/MealPlanner.Tests/SeedTests.cs) has both tests in full. To run only those:

```bash
dotnet test --project tests/MealPlanner.Tests --filter-class MealPlanner.Tests.SeedTests
```

## Which scenario fits an endpoint?

An endpoint says so itself, in [`ApiEndpoints.cs`](../../src/MealPlanner.ApiService/Endpoints/ApiEndpoints.cs):

```csharp
api.MapPost("/plans/{id:guid}/finalize", [SeedWith(Scenario.PlannedWeek)] async (AppDbContext db, Guid id) =>
```

Go to the definition of `PlannedWeek` in your editor, and you see what it makes and when to use it. The link can't quietly go
out of date:

| What changes | What happens |
| --- | --- |
| A scenario gets another name | Every endpoint and test that uses the old one stops compiling, until it is renamed too |
| A scenario is added, but nothing makes it or checks it | `MealPlanner.Seed` or `MealPlanner.Tests` doesn't compile |
| An endpoint stops working with its scenario | `Every_endpoint_works_with_the_scenarios_it_names` fails. It reads the links from the API's own description, `/openapi/v1.json`, then seeds and calls each one |
| A scenario no longer makes what it says | `Every_scenario_is_what_it_says` fails |
| The list on this page differs from the code | `The_guide_lists_every_scenario_with_its_endpoints` fails and prints the right one |

Why an attribute and not a comment? Our endpoints are lambdas, and C# ignores documentation comments on those. A comment is also
gone once the app runs, so no test could follow it.

Three things stay up to you. Nothing notices an endpoint without the attribute that should have one, or a sentence whose words
no longer fit. And the test sends no body, so test an endpoint that needs one yourself, and leave the attribute off.

## Tests in the browser

`Browser.SignInAsync` takes the same address and password, and gives you a page of an iPhone's size:

```csharp
var seeded = await app.SeedAsync(Scenario.PlannedWeek);
var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
await page.GetByText("Seeded Bean Chili").First.WaitForAsync();
```

The phone pictures on this page were taken this way, in
[`GuideScreenshots.cs`](../../tests/MealPlanner.Tests/GuideScreenshots.cs).

## Small tests with only a database

`Scenarios.PlantAsync` needs no app, only the address of a database with our tables. So a small test can start Postgres alone and
use the classes in `MealPlanner.Domain` directly. This one takes about 10 seconds, most of it for starting Postgres. Making a
household takes a fraction of a second:

```csharp
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Seeding;
using MealPlanner.Domain.Tenancy;
using MealPlanner.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

public sealed class GroceryRuleTests
{
    [Fact]
    public async Task What_someone_needs_is_on_the_list_of_their_own_household_only()
    {
        var builder = DistributedApplicationTestingBuilder.Create();
        builder.AddPostgres("postgres").AddDatabase("db");   // no volume, so it is empty and disappears afterwards
        await using var app = await builder.BuildAsync();
        await app.StartAsync();
        await app.ResourceNotifications.WaitForResourceHealthyAsync("db").WaitAsync(TimeSpan.FromMinutes(5));
        var address = (await app.GetConnectionStringAsync("db"))!;
        await MakeTablesAsync(address);

        var mine = await Scenarios.PlantAsync(Scenario.PlannedWeek, address);
        var other = await Scenarios.PlantAsync(Scenario.PlannedWeek, address);

        await using var db = await OpenAsync(address, mine);
        db.NeededItems.Add(new NeededItem { Name = "Milk" });
        await db.SaveChangesAsync();

        Assert.Equal("Milk", Assert.Single(await db.NeededItemsForListAsync(mine.WeekStart)).Name);
        await using var theirs = await OpenAsync(address, other);
        Assert.Empty(await theirs.NeededItemsForListAsync(other.WeekStart));
    }

    private static async Task MakeTablesAsync(string address)
    {
        await using var accounts = new AppIdentityDbContext(new DbContextOptionsBuilder<AppIdentityDbContext>()
            .UseNpgsql(address, o => o.MigrationsHistoryTable("__EFMigrationsHistory_Identity")).Options);
        await accounts.Database.MigrateAsync();
        await using var db = Open(address, new TenantContext());
        await db.Database.MigrateAsync();
    }

    /// <summary>The database as this household sees it.</summary>
    private static async Task<AppDbContext> OpenAsync(string address, Seeded seeded)
    {
        var tenant = new TenantContext();
        await using (var all = Open(address, tenant))
            tenant.SetTenant(await all.Households.Where(h => h.Name == seeded.Household).Select(h => h.Id).SingleAsync());
        return Open(address, tenant);
    }

    private static AppDbContext Open(string address, TenantContext tenant) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(address).Options, tenant);
}
```

This is an example to start from, not a file in this project. Put such tests in a project of their own, because every test in
`MealPlanner.Tests` starts the whole app first. The project file needs:

- a reference to `MealPlanner.Seed`, with `IsAspireProjectResource="false"` because Aspire shouldn't start it
- the packages `Aspire.Hosting.AppHost`, `Aspire.Hosting.PostgreSQL`, `Aspire.Hosting.Testing` and `xunit.v3`
- `<IsAspireHost>true</IsAspireHost>` and `<OutputType>Exe</OutputType>`

When you have many of these, start Postgres once for all of them, the way
[`MealPlannerApp.cs`](../../tests/MealPlanner.Tests/MealPlannerApp.cs) does for the app. Each test still gets a household of its
own.

## Add a scenario

Add one when several tests need the same state, or when nobody could reach it by using the app. If a single test needs
something small, let that test do it through the API, as a person would.

1. Add it to the list in [`Scenario.cs`](../../src/MealPlanner.Domain/Seeding/Scenario.cs), with what it makes and when to use it.
   The second text continues "Use it when":

   ```csharp
   [Seed(makes: "This week's groceries were ordered yesterday",
         useWhen: "you test what can still change after the order")]
   OrderedWeek,
   ```

2. In [`Scenarios.cs`](../../tests/MealPlanner.Seed/Scenarios.cs), make what is different about it. Until you add it to
   `ReviewEndsIn` there, the project doesn't compile:

   ```csharp
   Scenario.OrderedWeek => TimeSpan.FromHours(-24),
   ```

   ```csharp
   Status = scenario == Scenario.OrderedWeek ? PlanStatus.Ordered : PlanStatus.InReview,
   OrderedAt = scenario == Scenario.OrderedWeek ? DateTimeOffset.UtcNow.AddDays(-1) : null,
   ```

3. In [`SeedTests.cs`](../../tests/MealPlanner.Tests/SeedTests.cs), check its promise in `Every_scenario_is_what_it_says`. This
   doesn't compile without it either.
4. Put `[SeedWith(Scenario.OrderedWeek)]` on the endpoints it is meant for.
5. Run `SeedTests`. One test fails and prints the new list for [the top of this page](#the-scenarios).

The dashboard, the terminal and the tests use the same list, so the new name works in all of them at once. In a terminal it is
`ordered-week`, made from the name in the code. Renaming it changes that too, and the old name is refused with the names that
exist.

## Good to know

- **Times are relative.** A scenario is about this week, counted in UTC, and "an hour ago" means an hour before you ran it.
- **It skips the app's own checks,** because it saves straight into the database. Save only what the app itself could have
  saved, or a test proves something about a state that never happens.
- **The API doesn't know yet.** Work it does only when it starts, or every 15 minutes, happens later. `RestartApiAsync` in the
  tests, or **Restart** in the dashboard, makes it happen now.
- **The tests' households disappear** with their database. Those you make by hand stay in that copy.

Back to [testing the whole app](aspire-testing.md).
