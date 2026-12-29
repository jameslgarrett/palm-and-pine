# Testing the whole app

The bugs that hurt an app like this live between its parts: a migration that fails on real data, a proxy that drops a
header, one household seeing another's recipes. So the tests start the real AppHost and use the app from the outside.

```bash
dotnet test --project tests/MealPlanner.Tests
```

You need what [running the app](getting-started.md) needs, plus Google Chrome. It takes a few minutes, and you can
leave your own copy running. Start one run per folder at a time.

## One line starts everything

`Aspire.Hosting.Testing` runs the AppHost inside the test process:

```csharp
var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.MealPlanner_AppHost>(
    [$"WEB_PORT={webPort}", "DEV_TUNNEL=", "SEED_COMMAND=true", $"Parameters:starter-password={DemoPassword}"], …);
```

There is no second description of the app to maintain for tests. What changes is made to the same model, before it starts.

## Safe by design

[`MealPlannerApp.cs`](../../tests/MealPlanner.Tests/MealPlannerApp.cs) makes twelve changes:

| Change | Why |
| --- | --- |
| Removes every container volume | The tests get an empty database that disappears afterwards. Your plans are never touched. Only `flagd` keeps [its file](analytics.md#who-sees-which), which is part of the code |
| Uses a free web port | Your own copy keeps running on 18115 |
| Gives the web app [a cache of its own](../../src/MealPlanner.Web/vite.config.ts) | Vite refuses to start twice with the same one, and your own copy has the usual one |
| Turns off ordering, and gives planning a stand-in for `claude` | A test can't buy groceries or use up a subscription |
| Drops the [check for `claude`](aspire-tour.md#a-program-the-app-needs) | Thanks to the stand-in, you can run the tests without it |
| Serves a few recipe pages itself | Saving a recipe from its link is tested without the internet |
| Looks for [reminders](household.md#reminders) every second instead of every minute | Nobody wants to wait a minute for a test |
| Turns the [tunnel](aspire-tour.md#a-way-in-from-outside) off | A test never opens the app to the internet, whatever this computer has saved |
| Sets the [first account's password](aspire-tour.md#a-password-nobody-has-to-think-of) | The tests know it, and none is saved on this computer |
| Sends [backups](backups.md) to a container that plays Backblaze | A test never reads or fills your real storage, whatever this computer has saved |
| Gives the app an example [address away from home](aspire-tour.md#settings-that-may-stay-empty), `https://dinner.example.com` | A link in a test never starts with an address this computer has saved, and a picture of a link doesn't show this computer's name |
| Turns the [seed command](aspire-tour.md#commands-of-our-own) on | A test can start from a [ready-made household](seeding.md), made the way you would make one |

The container that plays Backblaze is a resource that only the tests add. It is another program that understands the same requests and
checks the key, [Versity S3 Gateway](https://github.com/versity/versitygw):

```csharp
var backblaze = builder.AddContainer("backblaze-stand-in", "versity/versitygw", "v1.12.0")
    .WithHttpEndpoint(port: backblazePort, targetPort: 7070, isProxied: false)
    .WithHttpHealthCheck("/health");
builder.CreateResourceBuilder<IResourceWithWaitSupport>("apiservice").WaitFor(backblaze);
```

Resources are data, so the first change is only a loop:

```csharp
foreach (var resource in builder.Resources.Where(r => r is not FlagdResource))
    foreach (var mount in resource.Annotations.OfType<ContainerMountAnnotation>().ToList())
        resource.Annotations.Remove(mount);
```

The third is a setting. [`claude-stand-in.sh`](../../tests/MealPlanner.Tests/claude-stand-in.sh) answers the way `claude`
does, with a fixed plan, so the tests can check what the app does with the answer:

```csharp
builder.CreateResourceBuilder<IResourceWithEnvironment>("apiservice")
    .WithEnvironment("ClaudeCli__ExecutablePath", …)
```

[Testing, step by step](testing-walkthrough.md#4-what-is-simulated) shows how to make it answer something else.

Then it waits for the same health checks the dashboard shows:

```csharp
await App.ResourceNotifications.WaitForResourceHealthyAsync(name, WaitBehavior.StopOnResourceUnavailable, timeout.Token);
```

If a resource can't start, the test fails with the last lines of that resource's own log.

## Traces can be tested too

What happens in the background doesn't show in an answer from the API. It does show in a trace, and the dashboard has an API to
read those. `aspire otel traces` uses it, and so do the tests:

```csharp
using var test = new Activity("test") { ActivityTraceFlags = ActivityTraceFlags.Recorded }.Start();
await person.PostAsJsonAsync("/api/plans/generate", …);
var steps = await app.TraceAsync(test.TraceId, until: "plan a week");
```

.NET sends the test's own trace along with every request, so everything the request sets off is in that trace.
[`TraceTests.cs`](../../tests/MealPlanner.Tests/TraceTests.cs) uses this to check that
[planning is one trace](aspire-tour.md#our-own-steps-in-a-trace) from the request to the saved meals.

## Losing the signal

Chrome can be told to go offline, but it leaves connections that are open alone, and a phone in a store often has a bit of signal
that isn't enough. [`PhoneSignal`](../../tests/MealPlanner.Tests/PhoneSignal.cs) is an address of its own in front of the web app.
It passes everything on until a test says otherwise:

```csharp
await using var signal = new PhoneSignal(app.WebUrl);
var phone = await SignInAtAsync(browser, signal.Url, trip.RobinsEmail);
signal.Becomes(PhoneSignal.Reception.Weak);   // what is asked for goes out, and nothing ever comes back
```

Aspire goes on running all of the app meanwhile, so the other person in the test still has a connection.

A [service worker](../../src/MealPlanner.Web/public/sw.js) opens the app without a signal. At the moment when it takes over a page,
Playwright misses some of that page's requests, so an answer that a test holds back or blocks could arrive after all. Tests run
without it, except those that are about it:

```csharp
var page = await Browser.SignInAsync(browser, app, email, password, withServiceWorker: true);
```

## What is covered

These are the tests of the whole app, in `tests/MealPlanner.Tests`. Calculations and database queries have quicker ones in
`tests/MealPlanner.UnitTests`. [Testing, step by step](testing-walkthrough.md) shows both.

| Tests | Prove that |
| --- | --- |
| `AppHostTests` | Every resource becomes healthy, no test database is ever a saved one, the first account's password is made up, the seed command is off unless asked for, a second copy has no access to the backup storage, and Aspire checks for the `claude` command. The address away from home is an optional setting that a second copy doesn't get, and the tests use an example for it. [Umami](analytics.md) is off unless asked for, its password is made up, and nothing waits for it |
| `ApiTests` | Sign-in works, households stay apart, only the picture of a profile photo is kept, Your Profile keeps what a person eats on their own card and leaves alone what it wasn't sent, amounts are added up, last-minute and shortcut items reach the right list and leave it once bought, planned breakfasts are breakfasts, a deleted week is empty, PDFs are PDFs, also with emoji and other scripts in a recipe, an order run buys nothing |
| `HouseholdAccessTests` | Every address of the API needs a sign-in, and a new account can't read, change or delete a household's data, whatever household it asks for. Starting the app again adds no accounts, members or households, and corrects what older versions saved |
| `InvitationTests` | Only a member can invite, and a link lets one person in, once, until it expires, is cancelled or its maker is removed. Nobody can make an account without such a link. To let a week pass, the test changes the date in its own throwaway database |
| `GuestTests` | A guest's link opens their own invitation and nothing else, without an account, until it is cancelled, replaced or 30 days old. A guest with an account brings what they keep at home. Only they can connect it, and they can stop it without the link too. An account that says nothing hides nothing that was typed in. Their dinner is planned, cooked and bought for them too, and no other household sees them. A guest's link, an invitation to sign in and a link for a forgotten password come with the app's address away from home |
| `DrinkTests` | A pasted list lands on the right shelves of the home bar, once. Suggested drinks are sorted by what the bar really lists, whatever Claude claims, and a repeated one is left out. A table without anyone of 21 gets no alcohol, and a guest counts only at the dinner they come to. Your Profile keeps a person's 21+ and drink notes on their own card, in the household that is open. What a drink still takes goes on the list of its dinner's week, or waits for the next list when there is no such week, once, among the drinks, and says that it is for a drink. Kept drinks are on the kitchen display and in the PDFs of the recipe, the week and the menu, as text whatever their names contain. A kept drink goes when its recipe does, a failure of Claude's is in the trace, and no household sees another's bar or drinks |
| `PasswordTests` | A changed password works, the old one doesn't, and other devices can't stay signed in with it. A link for a forgotten one works once and for one person, only a master admin or Aspire makes it, and it expires |
| `HouseholdAdminTests` | A master admin adds a household, and its first person opens it with their link. They rename it and manage its members, each only in their own household. Out of use, it opens for nobody, with a sign-in, a link or a key, and everything is there again when it is put back |
| `ProfileAdminTests` | A master admin changes the photo, name and email of anybody, also of somebody in no household and of another master admin, and what they eat and drink only in the household that was chosen. With a new email, the old one no longer signs them in. An email that somebody else has is refused, and so is everybody who isn't a master admin. The log says whose profile it was and never has the photo |
| `SignedInAsTests` | A master admin signed in as somebody sees and changes what that person can, and the log says who it really was, also for what Claude plans meanwhile. It ends after an hour, at once when they go back, and never works for anybody else. What only the owner can do is refused and logged. Nobody signs in as a master admin. The log can't be changed or deleted, not in the database either, and has nothing about what people do themselves |
| `SeedTests` | Every ready-made household is what [the list](seeding.md#the-scenarios) says, works with the endpoints that name it, and has a week and groceries that nobody else sees. A week becomes final once the time for its review is over |
| `BackupTests` | What was changed after a backup is undone by restoring it, from a file and from Backblaze. The first backup is made without asking, and no second one on the same day. Only the master admin can use backups. The log of master admins keeps what was done since the backup, and says that there was a restore. Without a connection the app says so, and a file can still be restored |
| `TraceTests` | Planning or changing a week is one trace, from the request to the saved meals, and it gives the reason when Claude fails |
| `RecipeEditingTests` | Recipe pages are read correctly, missing times are filled in from them, addresses inside your network are refused, also after a redirect, and nobody can change another household's recipe |
| `NutritionTests` | What a serving has comes from the recipe's page or from a person, for a saved link, a planned dinner, an older recipe and one from Claude Desktop. Without it nothing is shown, and what somebody cleared doesn't come back. A planned week adds it up for each day, in the app and for Claude Desktop, and says what nobody knows |
| `RecipePhotoTests` | An own photo takes the place of the page's picture until it is removed, a replaced one can't be opened any more, only real photos are kept, and kitchen screens get them too. Claude adds and removes one through a real MCP client, only in its own household. A file goes to a link that is good for one photo and that nobody can make up, and what the camera saved with it is left out |
| `PlanningTests` | An earlier week can be repeated with its leftovers and easy nights, only as it was last planned, and never over another plan. Food to use up goes into one plan, shows on every grocery list, and is gone after its meal. With a use-by date, it is planned first, and no later meal counts as using it. A new week gets the favorite nobody had for the longest. A dinner that moves takes its leftovers along, the grocery list follows, and leftovers can't come before their dinner. A search finds recipes by what goes into them and says why, for people and for Claude Desktop. A tag finds its recipes however it is written. What is asked while Claude plans is refused, and not forgotten |
| `CookingTests` | The grocery list buys for who is home and for leftovers, and the recipe and the kitchen display say to cook the same amount. Past meals count as cooked, and only their own household sees or corrects that |
| `CalendarTests` | A busy evening gets an easy dinner. A calendar is seen only by its own household, a link that leads anywhere else is refused, and the link is in no answer, log or trace |
| `NotificationTests` | Who asked for a week hears when it is planned or couldn't be, and the others when it is up for review, on each of their devices. Someone who left the household hears nothing. A pretend phone checks the signature and decrypts the message itself. Nothing is sent into the home network, and a phone's address is in no log or trace. A [reminder](household.md#reminders) comes once to whoever asked for it, also when the app was off when it was due. One for a dinner doesn't come to someone who is away, and one to plan the next week only while that week has no meals |
| `KitchenLinkTests` | The sign-in-free link opens only its own household, and stops working when turned off |
| `McpTests` | Claude Desktop's tools work through a real MCP client, but only with a member's key and only for the household it was made in. Claude knows whose favorite a recipe is, what is in the home bar, who is at the table on an evening and who of them is 21, and which drinks are kept with a recipe. The grocery list brings the household's own notes, and recording an order takes what was bought off it. It is sorted like the one in the app |
| `ShoppingTests` | Each item is in its part of the store. Of two people who want the same item only the first one gets it, a change reaches the other phone at once, the list follows a swapped meal, a day of dining out, a tweak and an edited recipe without losing what people got, and someone who was removed from the household sees nothing more |
| `StoreListTests` | The list is split by the household's own stores, in their order. The departments of each store are in the order the household walks past them, in the app, for Claude Desktop and in Reminders. A moved item is there on every later list, under whatever name, and goes along when its store is renamed. What is in the cart keeps its store, and another household has its own |
| `RegularItemTests` | What a household buys regularly is on the list of every week when it is due, once, together with what the recipes need of it. Removed, it is back on the next list. What somebody added by hand three weeks in a row is offered as a regular item, until they answer. Another household neither sees nor changes any of it |
| `FoodWarningTests` | A meal says who at that table can't eat it or doesn't like it, and why, also when the guest is invited after the week was planned, and only for the dinner they come to. Claude Desktop hears the same when it saves a week. Another household's people and recipes stay out of it |
| `OpinionTests` | Everybody can say how a dinner was, for themselves and for a child, change it and take it back. Dinners that are still to come aren't asked about. A new plan gets a dinner that somebody would have again, and none that somebody wouldn't, not even a favorite. Claude Desktop is told the same |
| `SpendingTests` | What Claude Desktop ordered and what somebody paid in a store are added up by month and store, for their own household only. A receipt counts on its own day, and only once. A purchase can be removed, and an amount or a day that makes no sense is refused. With a budget, the app and Claude Desktop say what is left of this month's |
| `AisleTests` | An aisle is there on every later list, under whatever name, until somebody clears it. Each store has its own aisles and takes them along when it is renamed, also when two stores swap their names. Claude Desktop saves many at once, and is told what is wrong when it can't. Another household changes nothing, and the PDF can be asked for by aisle |
| `AnalyticsTests` | With the real [Umami](analytics.md), on a copy of the app that has it: it has our funnels and goals after every start, once, and no longer the password everybody knows. In Chrome, somebody comes with a campaign link and gets through both funnels, without a name, an email or a recipe in what is sent. Whoever gives up is missing from the next step, and nobody turns into somebody new when a month begins. The API takes only what is on the list. People and browsers can ask not to be counted. Pretend visitors never mix with real ones, and while Umami is off the app works as always. Of two versions of a page, a visitor always sees the same one, each has a funnel, and without `flagd` everybody sees the page as it was |
| `NoAnalyticsTests` | Without Umami, nothing is sent and nobody is asked |
| `WebTests` | In Chrome, a person can save, type in, change, delete and cook a recipe, pick a breakfast, see the cooking times of a meal that Claude planned, hear that planning failed and try again, add to the grocery list, check off what they bought, and connect Claude Desktop with what Household settings shows. Late answers never put another week's plan, list or order on screen, so a change only ever reaches the week you are looking at, and they never replace the results of the recipe search you typed last. A check mark in Order that could not be saved goes back and says so. An expired sign-in is renewed once, also with two tabs open, or leads to the sign-in page, and a slow or failing server signs nobody out |
| `AccountWebTests` | In Chrome, a person can choose a profile photo and remove it, say what they eat in Your Profile and see the same on their own card, change their password, choose a new one after forgetting it, invite a family member, join from the link with a new account, turn notifications on and off, and choose their dinner reminders. Chrome shows a notification and opens its page. The app shows the same name everywhere, and its icon has the size and corners that a Home Screen and a browser tab need. An invitation and a link for a forgotten password start with the app's address away from home. Settings, family members and away days that could not be saved say so and stay in their boxes |
| `GuestWebTests` | In Chrome, a host invites a guest for an evening, the guest says what they eat on a phone without signing in, and the week is planned and cooked for both. A cancelled link shows nothing more. A guest with an account uses their own profile and stops again, also from their own profile page, and someone who lives in the household can't be its guest. The link starts with the app's address away from home. Where the app has none, the page says that the link only opens on the home network |
| `DrinkWebTests` | In Chrome, a person fills the home bar and moves a bottle to another shelf, ticks 21+, pairs a drink with a dinner, keeps one with the recipe and asks for others. Your Profile and a person's own card show the same 21+ and drink notes, whichever was changed. A guest says what they drink and is at the table of their dinner. One tap puts what a drink still takes on the grocery list, which says what it is for. Kept drinks are on the printed recipe, the printed week and the kitchen display. The page says when Claude can't answer, and tries again. Claude is asked once each time, and no longer when the sheet is closed |
| `MasterAdminWebTests` | In Chrome, a master admin adds a household and manages it, signs in as somebody and goes back with one tap. A bar says whose account it is on every page, also on a tablet and a kitchen screen, and nothing of the two accounts is mixed up in the browser. When the hour is over, nothing of theirs stays on the screen. Somebody whose household is out of use reads why. A master admin changes somebody's photo, name and email, and the app that this person has open shows it |
| `BackupWebTests` | In Chrome, the master admin downloads a backup, sees what is in it, restores it and signs in again. The page says what is missing when Backblaze isn't set up |
| `PlanningWebTests` | In Chrome, an empty week is planned like an earlier one, and whoever is too late sees the plan somebody else made. Food to use up is added, planned and removed, and says when its meal comes after its use-by date. The meals of a day are moved, added, swapped and removed by hand, and the page says before what happens to leftovers. Recipes are found by an ingredient, by the food to use up and by a tag, also when a meal is swapped or a week is picked. A swap that fails says so, and so does every other change on This Week and in Pick Your Week. What was typed stays, also when Claude is busy with another plan. Meals never claims that there is no plan when the server didn't answer |
| `CookingWebTests` | In Chrome, a planned meal opens with the amounts that the grocery list buys, timers count down and ring while a recipe is open, a person corrects the days a recipe was cooked, connects a calendar, and gives a recipe a photo, which arrives upright and without the camera's data. So does a photo that Claude sent as a file |
| `ShoppingWebTests` | In two Chrome windows, two people split the store and see each other's progress. What one of them checks off without reception is sent later, and never as somebody else. The app opens without a connection and with one so weak that nothing arrives, also after it was closed, and never shows an old version while the server can be reached |
| `NutritionWebTests` | In Chrome, a person saves a recipe from its link with its nutrition, corrects it, sees it on the recipe and sorts by carbs. One tap fills it in for a recipe that was saved before. With a carb goal, the week marks the day that is over it |
| `StoreWebTests` | In Chrome, a person chooses two stores and sees the list split by them, puts the departments in the order of their store, then moves an item, which the other phone shows at once |
| `RegularItemWebTests` | In Chrome, a person lists what they buy every week, and the other phone's open list has it at once. They change how often, how much and where, and a name that is taken keeps what they typed. One tap makes what they keep adding a regular item |
| `FoodWarningWebTests` | In Chrome, a person sees who can't eat a recipe while they pick or swap a meal, on the planned week and on the recipe itself. When the check gets no answer, the pages say so |
| `OpinionWebTests` | In Chrome, one tap under last week's dinner says how it was. The recipe has a row for everybody, and whoever chooses meals sees who wouldn't have it again. A tap that couldn't be saved says so |
| `SpendingWebTests` | In Chrome, a person adds what they paid, also last month and in a store that is new, sees each month by store and removes a purchase. They set a budget, and see what is left, also where they order |
| `AisleWebTests` | In Chrome, a person looks up where things are, types the aisles once, and gets the list in the order of the store, on paper and as text too. The other phone shows the aisles at once. Without a connection the list is still by aisle, and an aisle that couldn't be saved stays in its field |
| `AccessibilityWebTests` | In Chrome, every page in the app can be used by everybody, with light and dark colors, and has a title of its own. A sheet keeps the keyboard and gives it back. See [below](#can-everybody-use-it) |
| `LateAnswerWebTests` | In Chrome, an answer that the server gave before a change, and that arrives after it, doesn't undo the change on screen. Ten pages are checked, among them the one that shows a Claude Desktop key only once |
| `NoAnswerWebTests` | In Chrome, a page that gets no answer says that there is no connection, and shows everything after **Try Again**. It never says that there are no recipes, that a recipe was deleted, that everyone is home or that somebody has no access. A favorite never loses its heart, a planned meal never shows other amounts than the list bought, and a printed week is never missing a recipe |

## Can everybody use it?

Some people hear a page instead of seeing it, some use no mouse, and many can't read pale gray text. Whether a page works for
them is easy to forget and easy to check, so the tests check it. Whenever a browser test saves a picture of a step, it also asks
[axe-core](https://github.com/dequelabs/axe-core), the open source checker, about that page:

```csharp
await Browser.SaveStepAsync(page, "edit-1-changing");   // the picture, and the check
```

[`Accessibility.cs`](../../tests/MealPlanner.Tests/Accessibility.cs) has the check: the rules of WCAG 2.2 at level AA, which most
laws ask for, and the page's text in its light and its dark colors. If something is wrong, the test fails and says what, where and
why:

```text
Not everybody can use /recipes/edit/… at "edit-1-changing":

Elements must meet minimum color contrast ratio thresholds (color-contrast, dark colors) https://dequeuniversity.com/rules/…
  <a class="active" href="/recipes" aria-current="page">
    Element has insufficient color contrast of 4.42 … Expected contrast ratio of 4.5:1
```

[`AccessibilityWebTests`](../../tests/MealPlanner.Tests/AccessibilityWebTests.cs) covers what that could miss. It opens every page
that [`main.tsx`](../../src/MealPlanner.Web/src/main.tsx) lists, and fails when a new page isn't in its own list. It also opens a sheet
with the keyboard alone, and checks that Tab stays in it and that Escape leads back to where one was.

A program finds only part of the problems. It knows that a button has a name, but not whether the name makes sense. So when you
add a page, also use it once with the Tab key, and once with a screen reader: on a Mac, Command-F5 turns VoiceOver on and off.

## The guide is a test too

The pictures in this guide come from
[`GuideScreenshots.cs`](../../tests/MealPlanner.Tests/GuideScreenshots.cs). It uses the same fixture, walks through every screen, then photographs the logs and traces that walk left behind, and what the Aspire CLI prints about them. If a screen breaks, the
guide can't be built.

Every merge needs a fresh guide:

1. The `user-guide` skill takes the pictures and updates the text.
2. It records a fingerprint of the project the guide was built for.
3. Before Claude Code merges a pull request, a hook compares that fingerprint with what `main` would contain, and refuses if
   they differ. A GitHub check does the same comparison on every pull request.

## On GitHub

[`tests.yml`](../../.github/workflows/tests.yml) runs these tests for every pull request. They need a computer with
Docker, .NET, Node, Chrome and the Aspire CLI, and no database or cache set up beforehand: Aspire starts those too.

They run in three parts at the same time, each with its own copy of the app: two with browser tests, and one with all others. The
unit tests run just before those others. A new test needs no setting. End the name of its class in `WebTests` if it uses a browser, and it
joins the second browser part. When one part gets much longer than the others, move a class from one browser part to the other in `tests.yml`.

The `aspire-testing` skill teaches coding agents to run and extend these tests. Both skills are in
[`.claude/skills`](../../.claude/skills).

Next: [how a test starts from a ready-made household](seeding.md).
