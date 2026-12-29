---
name: aspire-testing
description: Test this app the Aspire way - run the integration tests that start the whole AppHost (Postgres, Redis, API, MCP server, web app), add new ones, or start an isolated copy to try a change by hand and read its logs and traces. Use this whenever you change or finish anything under src/, are asked to test, verify, reproduce or debug something, see a resource stuck or unhealthy, or touch AppHost.cs, even if nobody says "Aspire" or "integration test".
---

# Testing with Aspire

The tests start the same AppHost that `aspire run` starts, so they cover what unit tests can't: migrations, service
discovery, health checks, sign-in, and the web app talking to the API. This repo is also a demo of Aspire, so prefer
Aspire's own way of doing something over a custom script.

## Run the tests

```bash
dotnet test --project tests/MealPlanner.Tests
```

Needs Docker running, Node 20.19 or newer first on `PATH`, Google Chrome, and the Aspire CLI (since Aspire 17 the
orchestrator comes with it). A run takes about a minute once the images are downloaded. Useful variations:

| Goal | Add |
| --- | --- |
| One class | `--filter-class MealPlanner.Tests.KitchenLinkTests` |
| One test | `--filter-method "*Calendar_feed*"` |
| Names and full errors | `--output Detailed` |

`dotnet test --project tests/MealPlanner.UnitTests` checks calculations and database queries without starting the app, in about 25
seconds. Run it too, and first: it is the quickest way to find a mistake.

Start one run per checkout at a time. With two at once the web app of one doesn't start: Vite refuses to
start twice with the same cache, and all test runs of a checkout share one. A copy that somebody uses has another one, so it can stay on.

If a resource never gets healthy, the failure message includes the last lines of its own log. Read those first.

## What keeps the tests away from real data

`tests/MealPlanner.Tests/MealPlannerApp.cs` changes the app model before starting it. Keep all of this when you edit it:

- **No volumes.** Every container mount is removed, so Postgres starts empty and disappears afterwards. A test checks this.
- **A free web port.** The real app keeps 18115, so tests can run while someone is using it.
- **A password of its own.** The fixture sets `starter-password`, so a test never saves one among this computer's secrets. The
  first account of a new database is in both households; the fixture hands the second one to somebody else, because most tests
  are about people who are in only one.
- **No tunnel.** The owner may have saved a `DEV_TUNNEL`, which opens the app to the internet. The fixture sets it to nothing.
- **No Claude and no orders.** AI planning would spend the owner's subscription and ordering could spend money. Planning
  runs `claude-stand-in.sh` instead of `claude`: it answers with a fixed plan, so what the app does with a plan can be
  tested. Extend it when a test needs another kind of answer.
- **No real backup storage.** The owner may have saved the keys of a Backblaze bucket. The fixture sets all four `b2-` parameters
  itself, and they lead to a container that plays Backblaze. A test checks this.
- **No web pages from the internet.** `RecipeSite.cs` serves a few recipe pages from the test process. The app refuses
  addresses on this computer, so the fixture lets that one host and port through (`RecipePages__TestSite`). Add a page
  there when a real site writes its recipes in a way we don't read yet.

Never point a test at a running copy, at port 18115, or at a `mealplanner.apphost-*` volume. Those hold a household's
real plans.

## Add a test

If the rule is a calculation or a single query, put the test in `tests/MealPlanner.UnitTests`. `EmptyDatabase` there starts
Postgres alone, without the volume that holds a household's plans: keep it that way. Everything else needs the whole app:

1. Put it in the class for its area: `AppHostTests` (resources and wiring), `ApiTests`, `RecipeEditingTests`, `NutritionTests`, `RecipePhotoTests`,
   `KitchenLinkTests`, `PlanningTests`, `OwnPlanTests`, `CookingTests`, `CalendarTests`, `NotificationTests`, `McpTests`, `InvitationTests`, `HouseholdAdminTests`, `ProfileAdminTests`, `SignedInAsTests`, `GuestTests`, `DrinkTests`, `PasswordTests`, `ShoppingTests`, `StoreListTests`, `RegularItemTests`, `FoodWarningTests`, `OpinionTests`, `SpendingTests`, `AisleTests`, `BackupTests`, or `WebTests`,
   `AccountWebTests`, `MasterAdminWebTests`, `GuestWebTests`, `DrinkWebTests`, `ShoppingWebTests`, `StoreWebTests`, `RegularItemWebTests`, `FoodWarningWebTests`, `OpinionWebTests`, `SpendingWebTests`, `AisleWebTests`, `NutritionWebTests`, `CookingWebTests`, `PlanningWebTests`, `OwnPlanWebTests`, `LateAnswerWebTests`, `AccessibilityWebTests` and `BackupWebTests` (a real browser). Take `MealPlannerApp app` in the constructor; one running copy serves every test.
   A new class that uses a browser ends in `WebTests`: GitHub decides by the name in which of its three parts a class runs.
2. Get clients from the fixture, never from a fixed address:
   ```csharp
   using var client = await app.SignInAsync("demo");                    // signed in, in one household
   using var visitor = app.CreateApiClient();                            // not signed in
   var email = await app.RegisterMemberAsync("demo", "home");            // a new account, invited to both households
   var endpoint = app.App.GetEndpoint("mcp", "http");                    // any other resource
   ```
3. Tests share one database and run one at a time, so make your own data and don't count on totals. Use a week far in the
   future for plans, and delete a plan you create for the current week.
4. Name the test as a sentence about what the person gets: `A_dining_out_day_has_no_meals`.
5. Open pages with `Browser.NewPageAsync` or `Browser.SignInAsync`. They keep the service worker (`sw.js`) from running, because Playwright
   misses some requests at the moment when it takes over a page, and then what `RouteAsync` blocks gets through now and then. Only
   a test about notifications or about opening the app without reception passes `withServiceWorker: true`.
6. `Browser.SaveStepAsync` also checks that everybody can use the page (axe, WCAG 2.2 AA, light and dark), so save a picture of each new
   state. Fix what it finds in the page, never in the check. A new page in `main.tsx` also goes into the list in `AccessibilityWebTests`.
7. Break the code on purpose once and see the test fail. A test that can't fail proves nothing.

Services run as separate processes. You can't replace a class inside one; change it from outside with
`WithEnvironment(...)` in the fixture, the way planning gets its stand-in.

**New resource in AppHost.cs?** Give it a health check (`WithHttpHealthCheck` for HTTP services), add it to
`Every_resource_becomes_healthy`, and make sure the fixture still leaves no volume behind. Without a health check,
"running" only means the process started, and `WaitFor` lets dependents start too early.

## Try a change by hand

Start a second copy beside the one in use, from your own checkout:

```bash
SEED_COMMAND=true WEB_PORT=18116 ClaudeCli__ExecutablePath="$PWD/tests/MealPlanner.Tests/claude-stand-in.sh" \
  aspire start --isolated --non-interactive --apphost src/MealPlanner.AppHost
aspire wait web --apphost src/MealPlanner.AppHost --timeout 120
```

Open http://localhost:18116 and sign in as `admin@home.local`. Its password is the
`starter-password` parameter in this copy's dashboard. Planning uses the stand-in for Claude, and `seed` makes
[ready-made households](../../../docs/user-guide/testing-walkthrough.md#6-do-it-by-hand-with-the-aspire-cli). This copy keeps its data in a volume that
belongs to your checkout's folder. If you are working in the main checkout, that is the household's real data: use the
tests or a git worktree instead.

| Question | Command (each takes `--apphost src/MealPlanner.AppHost`) |
| --- | --- |
| What is running, and where? | `aspire describe` |
| What did a service print? | `aspire logs apiservice --tail 50` |
| Which requests or plans were slow or failed, and why? | `aspire otel traces`, with `--has-error` for the failed ones |
| Structured logs, with fields | `aspire otel logs apiservice` |

Stop it with `aspire stop --apphost src/MealPlanner.AppHost`. Always pass `--apphost`; without it you could stop the
copy somebody is using.

## Finish

Report what ran and what failed, with the output. CLAUDE.md asks for screenshots of each screen you tested: `WebTests`
saves its own to `tmp/screenshots/tests/`, and `Browser.SaveStepAsync` adds more. Link that folder in your reply.

When Aspire's behaviour is in doubt, check `aspire docs search "<topic>"` rather than memory; it changes between versions.
