# Testing, step by step

This walks you through every way we test Palm & Pine, from a function that takes a millisecond to the whole app in a browser. You
start with a unit test and end in a terminal, where you give a pretend household a pretend Claude and find out why its plan failed.

Two ideas make this possible:

- A **seed** puts a ready-made household in the database, so a test starts from the state it needs.
- A **stand-in** simulates what is outside the app, such as Claude, and answers the way you tell it to.

```mermaid
flowchart LR
    subgraph unit["Unit tests"]
        function["1. A function"]
        query["2. A database query"]
    end
    subgraph whole["The whole app, started by Aspire"]
        test["5. A test"]
        hand["6. You, with the Aspire CLI"]
    end
    seed["3. Seeds"] --> query
    seed --> test
    seed --> hand
    standin["4. Stand-ins"] --> test
    standin --> hand
```

| What you test | What runs | Time for one test | Where |
| --- | --- | --- | --- |
| [A function](#1-test-a-function) | Nothing else | Milliseconds | `tests/MealPlanner.UnitTests` |
| [A database query](#2-test-a-database-query) | Postgres | Under a second, after about 10 seconds to start | `tests/MealPlanner.UnitTests` |
| [The app](#5-test-the-whole-app) | Everything, with stand-ins | Seconds, after about 30 to start | `tests/MealPlanner.Tests` |

Choose the first row that can catch the mistake you worry about.

> The code on this page is quoted from the project, and [a test](../../tests/MealPlanner.UnitTests/WalkthroughTests.cs) fails when the
> two differ. The pictures of a terminal show what the commands really printed.

## Before you start

You need what [running the app](getting-started.md) needs: Docker, .NET, Node and the Aspire CLI. The browser tests also need Google
Chrome, and two of the commands below use [`jq`](https://jqlang.org). You don't need the `claude` command or a Claude subscription.

## 1. Test a function

Some rules are only a calculation: text goes in and an answer comes out. This one says how the ingredients of a week become one
line each on the grocery list:

```csharp
[Theory]
[InlineData("2 tbsp", "1/4 cup", "6 tbsp")]
[InlineData("8 oz", "1 lb", "1.5 lb")]
[InlineData("1 can", "2 cans", "3 cans")]
[InlineData("1 quart", "2 cups", "6 cups")]
[InlineData("1 qt", "1 quart", "2 quarts")]
public void Amounts_of_the_same_ingredient_are_added_up(string monday, string tuesday, string together)
{
    var line = Assert.Single(Consolidate([Item("Black beans", monday), Item("black beans", tuesday)], Stores, storeBrand: true));

    Assert.Equal(("Black beans", together), (line.Name, line.Amount));
}
```

`[Theory]` runs the test once for each `[InlineData]`, so another example is only another line. The name is a sentence that says
what somebody gets, and it is what you read when the test fails.

Reading a recipe's ingredients works the same way. The examples are the odd cases that real recipe pages contain:

```csharp
[Theory]
[InlineData("2 cups rice", "2 cups", "rice")]
[InlineData("1½ pounds chicken thighs, trimmed", "1 1/2 pounds", "chicken thighs, trimmed")]
[InlineData("1 (14-ounce) can beans", "1 (14-ounce) can", "beans")]
[InlineData("Salt and pepper, to taste", null, "Salt and pepper, to taste")]
[InlineData("1-inch piece ginger", null, "1-inch piece ginger")]   // a size, not an amount
public void A_line_is_split_into_its_amount_and_its_name(string line, string? amount, string name) =>
    Assert.Equal((amount, name), IngredientLine.Split(line));
```

Run one class. Docker doesn't have to be running for this:

```bash
dotnet test --project tests/MealPlanner.UnitTests --output Detailed --filter-class MealPlanner.UnitTests.GroceryListTests
```

![Eight tests pass in under two seconds, each with its name and its values](images/terminal-unit-tests.jpg)

### See it fail

A test that can't fail proves nothing. So break the code on purpose, once. In
[`ShoppingListConsolidator.cs`](../../src/MealPlanner.ApiService/ShoppingListConsolidator.cs), say that a tablespoon has four
teaspoons:

```diff
-        "tsp" => 1, "tbsp" => 3, "cup" => 48,
+        "tsp" => 1, "tbsp" => 4, "cup" => 48,
```

Run the same command again:

```text
failed MealPlanner.UnitTests.GroceryListTests.Amounts_of_the_same_ingredient_are_added_up(monday: "2 tbsp", tuesday: "1/4 cup", together: "6 tbsp") (1ms)
  Assert.Equal() Failure: Values differ
  Expected: Tuple ("Black beans", "6 tbsp")
  Actual:   Tuple ("Black beans", "6.75 tbsp")
```

It names the example, what was expected and what came out. Now put the code back.

## 2. Test a database query

Some rules live in a query: what somebody asks for belongs on the list of their own household only. A pretend database can't
prove that, so this test uses the real one:

```csharp
[Fact]
public async Task What_someone_needs_is_on_the_list_of_their_own_household_only()
{
    var (mine, other) = (await database.SeedAsync(Scenario.PlannedWeek), await database.SeedAsync(Scenario.PlannedWeek));

    await using var db = await database.OpenAsync(mine);
    db.NeededItems.Add(new NeededItem { Name = "Milk" });
    await db.SaveChangesAsync(Ct);

    Assert.Equal("Milk", Assert.Single(await db.NeededItemsForListAsync(mine.WeekStart)).Name);
    await using var theirs = await database.OpenAsync(other);
    Assert.Empty(await theirs.NeededItemsForListAsync(other.WeekStart));
}
```

The first line makes two households, each with a planned week. Then one of them needs milk, and the last two lines check that the
other one doesn't.

`database` is an [`EmptyDatabase`](../../tests/MealPlanner.UnitTests/EmptyDatabase.cs). It takes the real AppHost and removes
everything but Postgres:

```csharp
var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.MealPlanner_AppHost>(["DEV_TUNNEL="]);

// Only the database is left of the app, and nothing it could have saved: without its volume it starts empty.
foreach (var resource in builder.Resources.Where(r => r is not (PostgresServerResource or PostgresDatabaseResource)).ToList())
    builder.Resources.Remove(resource);
foreach (var resource in builder.Resources)
    foreach (var mount in resource.Annotations.OfType<ContainerMountAnnotation>().ToList())
        resource.Annotations.Remove(mount);
```

So the test runs on the same version of Postgres as the app. The second loop matters most: the volume is where a household's real
plans are. A test makes sure that it stays away:

```csharp
Assert.Equal(["mealplannerdb", "postgres"], database.Resources.Select(r => r.Name).Order());
Assert.DoesNotContain(database.Resources, r => r.Annotations.OfType<ContainerMountAnnotation>().Any());
```

Starting Postgres is the slow part, so all tests of a class share one. `IClassFixture` does that:

```csharp
public sealed class NeededItemTests(EmptyDatabase database) : IClassFixture<EmptyDatabase>
```

They don't get in each other's way, because each test seeds households of its own.

### Test a change to saved data

An update sometimes has to correct what is already saved. A migration does that, and Entity Framework runs it once per database, when
the API starts. An empty database can't show whether it works, so
[`SavedProteinTests`](../../tests/MealPlanner.UnitTests/SavedProteinTests.cs) first makes one as it was before that migration, and
saves a recipe with the old mistake in it:

```csharp
await using var db = await database.OpenAsItWasAsync("ShopTogether");
await SaveAsync(db, "Classic Hamburgers", "Pork", Planned, "Ground meat", "Buns");
```

Then it updates the database the way the app does, and looks at the result:

```csharp
await db.Database.MigrateAsync(Ct);
```

`OpenAsItWasAsync` takes the name of the last migration to run. Save the old rows with SQL, as `SaveAsync` does: our classes belong to
today's tables, and a later version may have columns that weren't there yet. Test what must stay the same too. Here that is a protein
somebody picked, before the update or after it.

### Test planning without an AI

[`WeekPlanner`](../../src/MealPlanner.ApiService/Planning/WeekPlanner.cs) plans a week: it reads what the household wants, has the
meals picked, and saves them with their recipes. Only the picking needs an AI, so that is behind an interface:

```csharp
public interface IMealWriter
{
…
    string Name { get; }
…
    Task<WrittenWeek> WriteAsync(PlanRequest request, Func<string, Task>? report, CancellationToken ct);
}
```

In the app, that is Claude. One line in [`Program.cs`](../../src/MealPlanner.ApiService/Program.cs) says so, and no other code asks:

```csharp
builder.Services.AddClaudeMealWriter(builder.Configuration);
```

A unit test brings one that answers whatever the test needs. In
[this one](../../tests/MealPlanner.UnitTests/WeekPlannerTests.cs), Tuesday's lunch is left over from Monday's dinner:

```csharp
var writer = new PretendWriter(_ => new(
[
    new(Day(monday, 1), "Lunch", "Pea Soup", LeftoverOf: "Pea Soup"),
    new(Day(monday, 0), "Dinner", "Pea Soup", PrepMinutes: 10, Ingredients: [new("peas", "1 lb", "Produce")], Steps: ["Boil 1 lb peas."]),
]));
```

Both meals have to use the same recipe, also when the lunch comes first in the answer:

```csharp
Assert.Single(meals.Select(m => m.RecipeId).Distinct());   // leftovers are the same recipe again
```

This tests what the app does with an answer. Whether it runs the `claude` command the right way is for the [stand-in](#claude).

### Run the unit tests

Run all unit tests with this. It takes about 25 seconds:

```bash
dotnet test --project tests/MealPlanner.UnitTests
```

## 3. What a seed is

Both households came from `Scenario.PlannedWeek`. A **scenario** is a name for a state, with what it makes and when to use it:

```csharp
[Seed(makes: "This week has two dinners and is open for review",
      useWhen: "you need any plan to work with: its meals, its groceries or its PDFs")]
PlannedWeek,
```

[`Scenarios.PlantAsync`](../../tests/MealPlanner.Seed/Scenarios.cs) turns that name into a household, a person who can sign in, a
week and its recipes. What differs between the scenarios is in one place:

```csharp
private static TimeSpan ReviewEndsIn(Scenario scenario) => scenario switch
{
    Scenario.PlannedWeek => TimeSpan.FromHours(24),
    Scenario.ReviewOver => TimeSpan.FromHours(-1),
};
```

The second one is a state that nobody can reach by clicking: its review ended an hour ago. This is why seeds are more than a way
to save time.

It answers with everything a test needs to continue:

```csharp
public sealed record Seeded(string Scenario, string Household, string Email, string Password, Guid PlanId, DateOnly WeekStart);
```

The same method serves the unit tests, the tests of the whole app, the dashboard and the terminal. [Ready-made
households](seeding.md) lists all scenarios, says which endpoints each one fits, and shows [how to add
one](seeding.md#add-a-scenario).

## 4. What is simulated

Everything inside the app is real in a test: Postgres, Redis, the API, the MCP server and the web app. Only what is outside gets
a stand-in, because it costs money, changes from day to day, or isn't ours to test:

| Outside the app | In a test | How you steer it |
| --- | --- | --- |
| Claude, which plans the week | [`claude-stand-in.sh`](../../tests/MealPlanner.Tests/claude-stand-in.sh) | By what you ask for, see below |
| Recipe pages on the web | [`RecipeSite`](../../tests/MealPlanner.Tests/RecipeSite.cs), a small website inside the test | By the page you ask for |
| Somebody's calendar | The same website, at a private link | By the day you ask it to be busy on |
| Placing an order | Switched off | Not at all. A test can't buy anything |
| Time | The real clock | A scenario saves a moment in the past |

### Claude

The app plans by running the `claude` command. Which command that is, is a setting, so a test points it to a script of ours:

```csharp
builder.CreateResourceBuilder<IResourceWithEnvironment>("apiservice")
    .WithEnvironment("ClaudeCli__ExecutablePath", Path.Combine(Browser.RepositoryRoot, "tests", "MealPlanner.Tests", "claude-stand-in.sh"))
```

The app can't tell the difference. The script gets the same prompt and answers in the same format, with a stew for the first day:

```sh
day=$(printf '%s\n' "$2" | sed -n 's/.*Week starts \([0-9-]*\).*/\1/p' | head -n 1)
…
dinner='"name":"Stand-In Stew"'
…
meals="{\"date\":\"$day\",\"slot\":\"Dinner\",$dinner}$leftovers"
…
printf '{"type":"result","structured_output":{"meals":[%s]}}\n' "$meals"
```

What you type as last-minute instructions is part of the prompt. That is how a test, or you, can ask for something else:

| Instructions | What the stand-in does |
| --- | --- |
| Anything else, or nothing | Plans **Stand-In Stew** for the first day |
| `Pretend to fail` | Fails the way `claude` does when nobody has signed in to it |
| `Take your time` | Thinks for five seconds first, so that something else can happen meanwhile |
| `Use http://… on Monday.` | Plans a dinner from that page, as if Claude had found it |
| `Leftovers on Tuesday` | Makes it a stew for two with ingredients, and what is left of it Tuesday's lunch |

It also plans **Stand-In Omelet** when the household wants breakfasts, and with cabbage under **Use Up First** the dinner is
**Stand-In Cabbage Stew**. In a household with favorites, it plans the first one it is told.

The stand-in pairs drinks as well. A prompt that begins with "Suggest drinks to go with a dish." gets the same six drinks every
time, and the stand-in claims that the bar has everything for all of them. That makes it a good test of the app, which has to
find out for itself [what the bar really has](recipes.md#pair-a-drink). Asked for others, it answers with one new drink and
repeats an old one, which the app has to leave out.

It also sorts [a plan that somebody wrote](planning.md#enter-your-own-plan), one line at a time. The first word is the day, and it knows a
few ways to go on:

| A line | What the stand-in makes of it |
| --- | --- |
| `Mon lemon chicken` | The saved recipe with that in its name. Without one, a meal that somebody has to choose |
| `Tue http://…` | The recipe behind that link |
| `Wed leftovers`, `Thu eating out` | Just that |
| `Fri Bean Stew recipe:` | A pasted recipe. Its ingredients follow on lines with `- `, and its steps on lines with `1. ` |
| `Answer: {…}` | A meal exactly as Claude would answer it, right or wrong. That is how the tests lie to the app |

Failing is one line of the script:

```sh
case "$2" in *"Pretend to fail"*) echo '{"type":"result","is_error":true,"result":"Not logged in · Please run /login"}'; exit 1 ;; esac
```

When you need another answer, add a line like it. This one gives you a minute to look at the progress window:

```diff
 case "$2" in *"Pretend to fail"*) echo '{"type":"result","is_error":true,"result":"Not logged in · Please run /login"}'; exit 1 ;; esac
+# "Take a minute" leaves the progress on screen for that long.
+case "$2" in *"Take a minute"*) sleep 60 ;; esac
```

### Recipe pages

`RecipeSite` has a page for each way in which real sites write a recipe, and some that aren't recipes at all:

```csharp
_site.MapGet("/lemon-chicken", () => Html(LemonChicken));
_site.MapGet("/old-blog", () => Html(OldBlog));
_site.MapGet("/wordpress-block", () => Html(WordPressBlock));
_site.MapGet("/times", (string? prep, string? cook, string? total) => Html(WithTimes(prep, cook, total)));
_site.MapGet("/no-robots", () => Results.StatusCode(StatusCodes.Status403Forbidden));
```

The app refuses addresses on your own network. The tests let it read this one site, and nothing else:

```csharp
.WithEnvironment("RecipePages__TestSite", RecipeSite.HostAndPort)   // the one private address it may read
```

### What a stand-in can't tell you

- **Whether Claude plans well.** The stand-in always gives the same answer. Only a real plan shows how good a prompt is.
- **Whether the prompt is right.** It looks for the first two days, the word "breakfasts" and your instructions, and ignores the rest.
- **Whether `claude` still answers in this format.** If a new version changes it, the tests still pass.

## 5. Test the whole app

[`MealPlannerApp`](../../tests/MealPlanner.Tests/MealPlannerApp.cs) starts the real AppHost, once for all tests, and [keeps it away
from your own data](aspire-testing.md#safe-by-design). A test that takes `MealPlannerApp app` in its constructor can use it.

This one uses everything so far. It seeds a household, asks for a plan while Claude is failing, and checks that whoever runs the
app can find out why:

```csharp
[Fact]
public async Task When_Claude_fails_the_trace_says_why()
{
    var (_, trace) = await PlanAsync(app, "plan a week", "Pretend to fail", until: "plan a week");

    Assert.Contains("Please run /login", Assert.Single(trace, s => s.Name == "claude picks the meals").Error);
    Assert.Contains("Please run /login", Assert.Single(trace, s => s.Name == "plan a week").Error);
}
```

`PlanAsync` does the work. The seed answers with an email address and a password, and the test signs in with those as a person would:

```csharp
var seeded = await app.SeedAsync(Scenario.PlannedWeek);
using var person = await app.SignInAsync(seeded.Email, seeded.Password);
```

Then it asks the API for a plan, and waits for the [trace](aspire-tour.md#our-own-steps-in-a-trace) that Aspire keeps of it:

```csharp
using var test = new Activity("test") { ActivityTraceFlags = ActivityTraceFlags.Recorded }.Start();
var answer = name == "plan a week"
    ? await person.PostAsJsonAsync("/api/plans/generate", new { weekStart = seeded.WeekStart.AddDays(7), instructions = wish }, Ct)
    : await person.PostAsJsonAsync($"/api/plans/{seeded.PlanId}/refine", new { feedback = wish }, Ct);
answer.EnsureSuccessStatusCode();
return (test.TraceId, await app.TraceAsync(test.TraceId, until));
```

`SeedAsync` doesn't call our code directly. It runs the command that Aspire offers in the dashboard and the terminal, so every test
that seeds also tests that command:

```csharp
var arguments = new InteractionInputCollection([new() { Name = "scenario", InputType = InputType.Choice, Value = scenario }]);
var result = await App.ResourceCommands.ExecuteCommandAsync("apiservice", "seed", arguments);
```

### In a browser

Here both stand-ins work together. Claude "finds" a page, the app reads the page, and Chrome shows the cooking times from it:

```csharp
await page.GotoAsync("/?week=2099-01-19");
await page.GetByLabel("Last-minute instructions").FillAsync($"Use {app.RecipeSite.Url("lemon-chicken")} on Monday.");
await page.GetByRole(AriaRole.Button, new() { Name = "Plan This Week for Me" }).ClickAsync();
await Assertions.Expect(Meal(page, "Stand-In Dinner From a Page")).ToBeVisibleAsync(new() { Timeout = 30_000 });
await Browser.SaveStepAsync(page, "planned-times-1-week");
await Meal(page, "Stand-In Dinner From a Page").ClickAsync();

await Assertions.Expect(page.GetByText("15 min prep · 30 min cook")).ToBeVisibleAsync();
```

`SaveStepAsync` keeps a picture of the step in `tmp/screenshots/tests/`, which helps when a test fails. It also checks
[whether everybody can use the page](aspire-testing.md#can-everybody-use-it).

### Run them

```bash
dotnet test --project tests/MealPlanner.Tests
```

That takes a few minutes. While you work on one thing, run only its class or its test:

```bash
dotnet test --project tests/MealPlanner.Tests --filter-class MealPlanner.Tests.TraceTests
```

```bash
dotnet test --project tests/MealPlanner.Tests --filter-method "*When_Claude_fails*"
```

## 6. Do it by hand with the Aspire CLI

What the tests do, you can do yourself, with the same seeds and the same stand-in. Use this to look at a screen, or to find out
what a new test should check.

> Run these commands from a [second checkout or a git worktree](aspire-tour.md#run-a-second-copy). The database belongs to the
> folder, and there is no command to remove a seeded household again.

### Start a copy with the stand-in

```bash
SEED_COMMAND=true WEB_PORT=18116 ClaudeCli__ExecutablePath="$PWD/tests/MealPlanner.Tests/claude-stand-in.sh" \
  aspire start --isolated --apphost src/MealPlanner.AppHost
```

The three settings turn on the seed command, move the web app away from your own copy, and put the stand-in in Claude's place. If
the dashboard says **Missing command** about `claude`, ignore it: the stand-in does the planning here. Then wait until the web app answers, and see what is running:

```bash
aspire wait web --apphost src/MealPlanner.AppHost
aspire describe --apphost src/MealPlanner.AppHost
```

![A table with every resource, all running and healthy, and their addresses](images/terminal-describe.jpg)

### Seed a household

Ask the command what it can make:

```bash
aspire resource apiservice seed --help --apphost src/MealPlanner.AppHost
```

![The help of the seed command, with what each scenario makes and when to use it](images/terminal-seed-help.jpg)

These texts come from the `[Seed(…)]` attribute in [step 3](#3-what-a-seed-is). Make one:

```bash
aspire resource apiservice seed --scenario planned-week --apphost src/MealPlanner.AppHost
```

![The answer of the seed command: a household, an email address, a password, a plan and a week](images/terminal-seed.jpg)

Your terminal shows the password too. It is left out of this picture. If you mistype the name, Aspire refuses it before our code runs:

```text
❌ Option '--scenario' only accepts the following values: planned-week, review-over.
```

The dashboard has the same command, in the **⋯** menu of `apiservice`:

![The dialog of the seed command in the dashboard](images/dashboard-seed.jpg)

### Make Claude fail

1. Open http://localhost:18116 and sign in with the address and password you got.
2. Choose **Next Week**, type `Pretend to fail`, and choose **Plan This Week for Me**.
3. The app says that planning didn't work, but not why. Choose **OK**. Your instructions are still there, to try again.
4. Remove them and choose **Plan This Week for Me** again. Now you get a stew.

<img src="images/stand-in-wish.jpg" width="260" alt="Next week without a plan, with the instructions Pretend to fail"> <img src="images/stand-in-failed.jpg" width="260" alt="The message Planning Didn’t Work, with the instructions still filled in"> <img src="images/stand-in-working.jpg" width="260" alt="The progress window while the week is planned"> <img src="images/stand-in-planned.jpg" width="260" alt="Next week with Stand-In Stew on Monday">

### Find out why

Aspire kept a trace of every request. Ask for those with an error:

```bash
aspire otel traces --has-error --apphost src/MealPlanner.AppHost
```

![One trace with an error: POST /api/plans/generate](images/terminal-failed-traces.jpg)

With `--format Json` you get everything it knows, which `jq` can search. This prints each step that failed and its reason:

```bash
aspire otel traces --has-error --format Json --apphost src/MealPlanner.AppHost |
  jq -r '.[].spans[] | select(.status == "Error") | "\(.name): \(.statusMessage)"'
```

![Two steps failed because claude is not logged in](images/terminal-failed-reason.jpg)

The dashboard shows the same trace as a picture, with a red mark on both steps. The code behind the trace's name in your terminal is
a link to it. If your terminal doesn't open links, choose **Traces** in the dashboard, whose address `aspire start` printed:

![The trace of the failed plan, with red marks at plan a week and claude picks the meals](images/dashboard-failed-plan.jpg)

This is what the test in [step 5](#5-test-the-whole-app) checks.

### Let time pass

A week becomes final once the time for its review is over. The API looks for such weeks when it starts and every 15 minutes, so
seed one that is over and restart the API:

```bash
aspire resource apiservice seed --scenario review-over --apphost src/MealPlanner.AppHost
aspire resource apiservice restart --apphost src/MealPlanner.AppHost
aspire wait apiservice --apphost src/MealPlanner.AppHost
```

Before and after the restart, under **Meals**:

<img src="images/review-over-before.jpg" width="260" alt="Meals before the restart: the week is In Review"> <img src="images/review-over-after.jpg" width="260" alt="Meals after the restart: the same week is Finalized">

[One rule, tested thoroughly](seeding.md#one-rule-tested-thoroughly) shows the test of this rule.

### Without a browser

The answer of the seed command goes to standard output and everything else to standard error, so a script can use it. This one signs
in to the API and reads the plan:

```bash
alex=$(aspire resource apiservice seed --scenario planned-week --apphost src/MealPlanner.AppHost 2>/dev/null)
api=$(aspire describe apiservice --format Json --apphost src/MealPlanner.AppHost 2>/dev/null |
  jq -r '.resources[0].urls[].url | select(startswith("https"))')
token=$(echo "$alex" | jq '{email, password}' | curl -sk "$api/auth/login" --json @- | jq -r .accessToken)
curl -sk "$api/api/plans/$(echo "$alex" | jq -r .planId)" -H "Authorization: Bearer $token" |
  jq -c '{status, meals: [.entries[].recipe.name]}'
```

```text
{"status":"InReview","meals":["Seeded Lemon Chicken","Seeded Bean Chili"]}
```

### Stop it

```bash
aspire stop --apphost src/MealPlanner.AppHost
```

Always name the AppHost, so you never stop the copy that somebody is using. The seeded households are still there when you start
this copy again.

## 7. On GitHub

[`tests.yml`](../../.github/workflows/tests.yml) runs all of this for every pull request:

```yaml
- name: Unit tests
  if: matrix.name == 'App and API'   # once is enough
  run: dotnet test --project tests/MealPlanner.UnitTests --output Detailed
```

The tests of the whole app follow, in three parts at the same time. The names of the classes decide which test is in which part:

```yaml
- name: App and API
  filter: --filter-not-class "*WebTests"
- name: In the browser, part 1
  filter: --filter-class $PART_1
- name: In the browser, part 2
  filter: --filter-class "*WebTests" --filter-not-class $PART_1
```

So a new test is always in exactly one of them. When one fails, GitHub keeps the pictures of its steps.

## Write your own

1. Choose the kind of test in [the table at the top](#testing-step-by-step).
2. Start from a scenario when it needs a household. Seed two when nobody else may be affected.
3. Say what the stand-in should do before you ask for a plan.
4. Name the test after what somebody gets.
5. Break the code once and see the test fail.

Next: [how the tests start the whole app safely](aspire-testing.md).
