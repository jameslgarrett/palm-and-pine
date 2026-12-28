# Counting how people use the app

How many people who plan a week also cook it? Where do new people give up? Did the newsletter bring anybody who stayed? Such
questions have a name, *product analytics*, and tools such as Amplitude and Google Analytics answer them. This chapter does it with
[Umami](https://umami.is), which is open source, and which Aspire starts next to the app. You need no experience, and no real visitors.

Umami runs on your own computer and is free, however much you count. The numbers go nowhere else. If PostgreSQL gets too slow for them
one day, Umami can also use [ClickHouse](https://clickhouse.com), a database made for this, which is open source too.

**It is off unless you ask for it.** Most families don't want to be counted, so without `ANALYTICS=true` there is no Umami, and the app
sends nothing.

## The words

| Word | Means | Here |
| --- | --- | --- |
| Visitor | One browser. A person with a phone and a laptop is two | A number that the browser makes up |
| Page view | Somebody opened a page | `/groceries` |
| Event | Somebody did something | **week planned** |
| Property | One more word about an event | **how**: claude, by hand or repeated |
| Funnel | Steps in order, and how many visitors got to each | [From plan to plate](#read-a-funnel) |
| Goal | The event that everything is about | **dinner cooked** |
| Campaign | Where a link was shared | [A newsletter, a poster](#where-people-come-from) |
| Experiment, or A/B test | Two versions of something, to see which works better | [The words on an empty week](#two-versions) |

## Try it

```bash
ANALYTICS=true aspire run --apphost src/MealPlanner.AppHost
```

The first time, Aspire downloads Umami, which takes 1.4 GB of disk space. Your plans and recipes stay as they are.

An empty chart teaches nothing, so invite some people who don't exist. Choose **Send Pretend Visitors** in the **⋯** menu of `umami`:

![The menu of umami in the dashboard, with Send Pretend Visitors and Make a Campaign Link](images/dashboard-umami.jpg)

Or type it:

![The pretend-visitors command in a terminal, and how many visits it sent](images/terminal-pretend-visitors.jpg)

They get an invitation, make an account, plan, shop, cook and say how dinner was, spread over the last four weeks. Some give up at
each step, as people do. Umami keeps them apart from everybody real, as a website of their own.

1. Click the address of `umami` in the dashboard.
2. Sign in as `admin`. The password is the `umami-password` parameter in the dashboard.
3. Choose **Pretend visitors**, then **Funnels**, and **Last 30 days** at the top right.

The other website, **Palm & Pine**, has the real numbers. It fills up while you use the app.

## Read a funnel

![Umami's Funnels page: 300 visitors opened the invitation, and fewer got to each step after it](images/umami-funnels.jpg)

**From invitation to first plan** asks where new people give up. Each step has three numbers:

- **The large percentage** compares the step with the first one. In the last step, it is the answer to the whole question.
- **The bar** compares it with the step just before. The shortest bar is where most people are lost, so look there first.
- **The red number** is how many gave up in between.

A funnel says *where*, never *why*. That is for you to find out: open the page yourself, or watch somebody use it. Then change one thing,
and see whether the bar gets longer.

The second funnel, **From plan to plate**, asks whether people cook what they planned:

![Five steps, from week planned to dinner rated, with fewer visitors in each](images/umami-plan-to-plate.jpg)

Be careful with this one. In a family, the one who plans often isn't the one who shops, and each is a visitor of their own. So more
dinners reach the table than this funnel shows. Always ask what a number leaves out.

A visitor may take seven days from one step to the next. Whoever takes longer counts as gone.

### Goals and properties

**Goals** shows how many of all visitors did what the app is for, whichever way they took:

![Two goals, dinner cooked and week planned, each with the share of visitors who got there](images/umami-goals.jpg)

Under **Events**, **Properties** splits an event by its one extra word. Choose **week planned** and **how**, and you see whether people let
Claude plan or pick the meals themselves:

![The event week planned for each day, split into claude, by hand and repeated](images/umami-properties.jpg)

## Where people come from

You put a link in a newsletter and on a poster at the school fair. Which one was worth it? A link can say where it was shared, with
three words at its end that every analytics tool knows, called *UTM parameters*:

| Word | Says | Such as |
| --- | --- | --- |
| `utm_source` | Who sends people | `newsletter`, `instagram`, `poster` |
| `utm_medium` | What kind of link it is | `email`, `social`, `print` |
| `utm_campaign` | What it is for, the same everywhere you share it | `fall-dinners` |

**Make a Campaign Link** in the menu of `umami` writes them for you:

![The campaign-link command, and the link it made](images/terminal-campaign-link.jpg)

The link opens the same page as before. When somebody comes with it, the web app passes the three words on, once. **UTM** in Umami adds
them up:

![Umami's UTM page: views by campaign and by medium](images/umami-campaigns.jpg)

But a view isn't a success yet. Go back to **Funnels**, choose **Filter**, then **Source** under **UTM**, and compare. These came with the
newsletter:

![The invitation funnel for the newsletter, where most visitors get to a plan](images/umami-newsletter.jpg)

And these with the poster:

![The invitation funnel for the poster, where most visitors give up](images/umami-poster.jpg)

By its views, the poster looks about half as good as the newsletter. The funnel shows that it is much worse: hardly anybody who came with it
planned a week. So before you print more posters, find out what they promise that the app doesn't keep.

The filter looks at the first step of a funnel, and a link's words belong to the page it opened. So **From plan to plate**, which starts with an
event, shows nobody while you filter by a campaign.

The command refuses capitals, spaces and the @ sign. Umami would count `Newsletter` and `newsletter` apart, and an email address has no
business in a link that you share.

## Two versions

A funnel shows where people give up, and you have an idea why. Is it right? Try it: half the visitors get the page as it was, **version A**, and
half get it with your idea, **version B**. Then see which half gets further. This is an *A/B test*, or an *experiment*.

There is one in the app. Of the pretend visitors, many see an empty week and leave. The idea: they are afraid to be stuck with what
Claude picks. So version B says that they aren't:

<img src="images/empty-week-a.jpg" width="260" alt="Version A of an empty week: Let Claude plan the week, or choose the meals yourself"> <img src="images/empty-week-b.jpg" width="260" alt="Version B of an empty week: Claude plans it in a few minutes, and you can change every meal afterwards">

Only one sentence differs. If the button had another color too, you would never know which of the two did it.

### Who sees which

[flagd](https://flagd.dev) decides. It is open source as well, and Aspire starts it next to Umami. It reads one file,
[`flagd.json`](../../src/MealPlanner.AppHost/flags/flagd.json):

```json
"empty-week": {
  "state": "ENABLED",
  "variants": { "A": "A", "B": "B" },
  "defaultVariant": "A",
  "targeting": { "fractional": [["A", 50], ["B", 50]] }
}
```

This is called a *feature flag*: a switch outside the code. The two numbers are the shares. Change them to `10` and `90` while the app runs,
save the file, and reload the page. No restart is needed.

flagd calculates the version from the visitor's made-up number, so the same visitor always gets the same one. Who isn't counted isn't
part of the experiment, and sees version A.

### Read the result

Each version has a funnel in Umami, **The empty week, version A** and **version B**. Which one is better? That is harder to see than it
looks. Toss two coins ten times each, and one of them "wins", although they are the same. So there is a command that calculates whether
luck would explain it. Send a thousand pretend visitors first, because 300 are too few:

```bash
aspire resource umami pretend-visitors --visitors 1000 --apphost src/MealPlanner.AppHost
```

![The compare-versions command, which says that version B is better, and that luck alone makes such a difference less than once in 20 times](images/terminal-compare-versions.jpg)

For your real visitors, leave out `--visitors pretend`. In the dashboard, it is **Compare the Versions** in the menu of `umami`.

Three mistakes are easy to make:

- **Stopping when you like the result.** Whoever looks every day and stops at the first "better" is fooled by luck far more often than once in
  20 times. Decide before you start how many visitors you wait for.
- **Too few visitors.** With 40 of 100 in one version and 44 of 100 in the other, you need thousands of visitors to be sure. A family is far too
  small for an experiment. This one is here to learn on.
- **Never finishing.** Once it is decided, delete the version that lost, its flag, and its line in `Tracked.cs`. Otherwise, somebody has to
  think about both of them with every change.

### In the code

The page asks which version to show, and says that somebody saw it
([`EmptyWeek.tsx`](../../src/MealPlanner.Web/src/EmptyWeek.tsx)):

```ts
const version = useVersion('empty-week', (seen) => did('empty week seen', seen))
```

The API asks flagd ([`Versions.cs`](../../src/MealPlanner.ApiService/Analytics/Versions.cs)). It uses [OpenFeature](https://openfeature.dev), a
common way to ask for a flag, so another program than flagd can answer too:

```csharp
var answer = await flags.GetStringDetailsAsync(flag, "", who, cancellationToken: ct);
```

If flagd is off, everybody sees version A after a second at most, and nobody is counted for either one. The question of the experiment, its event and
its goal are in `Tracked.cs`:

```csharp
new("The empty week", "empty-week", "Do more people plan a week when they know that they can change every meal?", "empty week seen", "week planned", TimeSpan.FromDays(1)),
```

## How it works

```mermaid
flowchart LR
    page["A page<br/>did('dinner cooked')"] -->|POST /api/events| check["The API<br/>is it on the list?"]
    check --> queue["A queue"]
    queue --> umami["umami"]
    umami --> db[("umamidb")]
    check -.->|app.events| dashboard["Aspire's dashboard"]
```

**One list says what may be counted.** It is [`Tracked.cs`](../../src/MealPlanner.Domain/Analytics/Tracked.cs), and it reads like a table:

```csharp
new("week planned", "a week got its dinners", "how", "claude", "by hand", "repeated"),
new("shopping done", "somebody checked off the last item of a grocery list"),
new("dinner cooked", "somebody finished the steps of a recipe, or said that they cooked it"),
```

**A page says what happened** with one line, and TypeScript knows which words go with it
([`analytics.ts`](../../src/MealPlanner.Web/src/analytics.ts)):

```ts
did('week planned', 'by hand')
```

**Nobody waits for it.** The page doesn't wait for the API. The API only checks the event and puts it in a queue
([`AnalyticsEndpoints.cs`](../../src/MealPlanner.ApiService/Endpoints/AnalyticsEndpoints.cs)):

```csharp
if (visit.Problem() is { } problem) return Results.Problem(problem, statusCode: StatusCodes.Status400BadRequest);
queue.Add(visit);
return Results.Accepted();
```

Something else empties the queue in the background. If Umami is off, those visits aren't counted, and the app works as always. The same goes
for what somebody checks off [without reception](groceries.md#without-reception). A dinner matters more than a number about it.

**Only one class knows Umami.** The rest of the app knows [`IAnalytics`](../../src/MealPlanner.ApiService/Analytics/IAnalytics.cs):

```csharp
public interface IAnalytics
{
    Task SendAsync(IReadOnlyList<Visit> visits, CancellationToken ct);
}
```

To send the same events somewhere else, write one more class and choose it in `Program.cs`. No page changes. The funnels are the
one thing that you would have to build again in the other tool.

## Add your own

Say you want to know who saves recipes. Put the event on the list in `Tracked.cs`:

```diff
     new("dinner rated", "somebody said how a dinner was", "verdict", "Again", "Fine", "NotAgain"),
+    new("recipe saved", "somebody saved a recipe of their own"),
```

Add it to the type in `analytics.ts`:

```diff
   'dinner rated': [verdict: 'Again' | 'Fine' | 'NotAgain']
+  'recipe saved': []
```

And say it where it happens, after the server has answered:

```diff
+  did('recipe saved')
```

Forget one of the three, and `AnalyticsTests` in the unit tests tells you. A funnel is one more line in `Tracked.cs`:

```diff
+    new("From recipe to dinner", "Does anybody cook what they save?", TimeSpan.FromDays(7), "recipe saved", "dinner cooked"),
```

On the next start it is in Umami, for everybody who works on the app. You can also click one together in Umami. That one stays yours.

Choose events by the question, not the button. "Somebody clicked the blue button" is no use once the button is green, but "somebody
planned a week" stays true.

## What is never counted

- **Who somebody is.** A visitor is a number that their browser made up. The API doesn't look at who is signed in, and after
  signing out the browser makes up a new number.
- **What they eat.** The page of a recipe is `/cook/:id` for every recipe. An event can only have the words on the list.
- **Where they are.** Umami gets the same internet address for everybody. It does hear which kind of browser and device it is.
- **Anybody who doesn't want it.** **Usage Statistics** in [Your Profile](household.md#usage-statistics) turns it off for one device. A
  browser that asks every site not to follow its owner is never counted.

<img src="images/analytics-count-me.jpg" width="260" alt="Usage Statistics in Your Profile: Count Me on This Device is checked, with what is counted and what isn't">

The numbers are in a database of their own on your computer, and aren't part of the app's [backups](backups.md).

Do you run the app for people outside your family? Then ask what the law wants of you. In many countries, you need people's
consent first, and this app doesn't ask for it.

## What Aspire does here

All of it is one block in [`AppHost.cs`](../../src/MealPlanner.AppHost/AppHost.cs):

```csharp
var umami = builder.AddUmami("umami")
    .WithImageTag("3.5")                               // the first version that understands SALT_ROTATION=never
    .WithPostgreSQL(postgres.AddDatabase("umamidb"))   // the same server, but a database of its own
    .WithEnvironment("DISABLE_TELEMETRY", "1")         // Umami would report to its makers that somebody uses it
    .WithEnvironment("DISABLE_UPDATES", "1")
    .WithEnvironment("SALT_ROTATION", "never")         // or everybody would be somebody new each month, in the middle of a funnel
    .WithFunnels(umamiPassword)
    .WithPretendVisitorsCommand(umamiPassword)
    .WithCompareVersionsCommand(umamiPassword)
    .WithCampaignLinkCommand($"http://localhost:{webPort}/");
```

- **`AddUmami`** comes from the [Aspire Community Toolkit](https://github.com/CommunityToolkit/Aspire), where people share integrations for
  tools that Aspire itself doesn't cover. It knows the image, the port and the health check.
- **`AddDatabase`** puts `umamidb` on the PostgreSQL server that the app has anyway. Aspire makes it on the first start, also when the
  server already has your plans.
- **`WithFunnels`** is ours, in [`UmamiExtensions.cs`](../../src/MealPlanner.AppHost/UmamiExtensions.cs). It uses Aspire's **`OnResourceReady`**: once
  Umami is healthy, it makes the websites, funnels and goals, and replaces the password that every new Umami has with
  `umami-password`.
- **The three commands** use `WithCommand`, like [the others](aspire-tour.md#commands-of-our-own).
- **There is no `WaitFor`.** The API gets Umami's address with `WithReference`, and starts without it.
- **`AddFlagd`** comes from the Community Toolkit too. `WithBindFileSync` shows flagd the folder with [the flags](#who-sees-which), and not a copy of
  it, so it notices every change:

```csharp
var flagd = builder.AddFlagd("flagd").WithBindFileSync("flags");
```

### Umami or Aspire's dashboard?

The API counts each event for the dashboard too, as the metric `app.events`:

![The metric app.events in the dashboard, over the last minute](images/dashboard-events.jpg)

They answer different questions:

| | The dashboard's metrics | Umami |
| --- | --- | --- |
| Question | Does it work right now? | What do people do? |
| Knows | How often something happened | Who did it after what, without knowing who that is |
| Remembers | Until the dashboard stops | For as long as you keep it |
| Example | No **week planned** for an hour, and plans fail | Half of those who plan never open the list |

## Test it

An event that stops being counted breaks nothing that you can see. The chart only gets lower, and somebody draws the wrong conclusion. So
the counting has tests, with the real Umami:

```bash
dotnet test --project tests/MealPlanner.Tests --filter-class MealPlanner.Tests.AnalyticsTests
```

They run on a copy of the app that differs from [the usual one](aspire-testing.md#one-line-starts-everything) in a setting
([`AnalyticsApp.cs`](../../tests/MealPlanner.Tests/AnalyticsApp.cs)):

```csharp
protected override string[] MoreSettings => ["ANALYTICS=true", $"Parameters:umami-password={UmamiPassword}"];
```

One test goes the whole way in Chrome: it opens an invitation from a newsletter, makes an account, plans, shops, cooks and says how dinner was. Then
it asks Umami, and each step of both funnels has one visitor more
([`AnalyticsTests.cs`](../../tests/MealPlanner.Tests/AnalyticsTests.cs)):

```csharp
await ExpectAsync(InvitationToPlan, [.. invited.Select(n => n + 1)]);
await ExpectAsync(PlanToPlate, [.. plated.Select(n => n + 1)]);
```

It also reads everything that the browser sent, and fails if a name, an email address or a recipe is in it.

Another one shows why it is worth the trouble. The pretend visitors were 300, and Umami counted 303. Three of them had started in one
month and gone on in the next, and Umami takes everybody for somebody new when a month begins. The setting against that was there, but
the version of Umami that the integration starts by itself didn't know it yet. Hence the `WithImageTag` above, and this test:

```csharp
public async Task Somebody_is_still_the_same_visitor_in_the_next_month()
```

Next: [troubleshooting](troubleshooting.md).
