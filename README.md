<img src="src/MealPlanner.Web/public/favicon.svg" width="112" alt="The Palm &amp; Pine icon: a plate like a setting sun, with a palm tree for a fork and a pine tree for a knife">

# Palm & Pine

A meal planner and grocery helper for the whole household, built with [Aspire](https://aspire.dev). It plans a week of
**real, web-sourced recipes** (grounded in actual recipe sites, not invented), builds a store-split
shopping list, and can drive an audited checkout. The household uses a **React PWA** for planning,
cook-mode, review, and ordering.

**[Read the user guide](docs/user-guide/README.md)**, with pictures of every screen. It is also a tour of
[how the app uses Aspire](docs/user-guide/aspire-tour.md), and is rebuilt before every merge.

## Stack

- **Backend:** Aspire (C# only), ASP.NET Core Minimal APIs, EF Core + PostgreSQL, Redis.
- **Frontend:** React + Vite + TypeScript + Tailwind (PWA). No Blazor.
- **AI:** the planner runs the `claude` command on your computer, with the sign-in you gave it and only its web tools, and **streams progress**.
  The app never sees or stores that sign-in, and the use counts toward your own Claude plan. Recipes are grounded in real
  pages via the CLI's WebSearch/WebFetch.
- **MCP server:** exposes tools/prompts (recipe capture, planning, ordering) to Claude Desktop.

## Architecture

The code still uses the first name, `MealPlanner`.

```
Aspire (C#)
├─ AppHost            orchestrates Postgres, Redis, apiservice, mcp, web
├─ ServiceDefaults    OTel + health + shared wiring
├─ Domain             EF Core entities + multi-tenant AppDbContext + Identity (AppIdentityDbContext)
├─ ApiService         REST for the PWA + planner (claude CLI) + ordering (Playwright, gated)
├─ Mcp                MCP server (tools + prompts) for Claude Desktop
├─ Web                React + Tailwind PWA
├─ Postgres           Aspire-managed container (data volume)
├─ Umami, flagd       optional: how people use the app (funnels, campaigns, A/B tests)
└─ Redis              generation lock + live progress + live grocery list

Multi-tenant: signed-in user → their Household (tenant); every domain entity is
tenant-isolated by EF global query filters. A new database has two: demo (sample data) and home (empty).
```

## Run it

```bash
aspire run --apphost src/MealPlanner.AppHost
```

Brings up Postgres (auto-migrated + seeded), Redis, the API, the MCP server, the React app, and the
Aspire dashboard. Requires Docker, the .NET 11 SDK, the Aspire CLI and Node 20.19 or newer. AI planning also needs the `claude`
command; everything else works without it.

- **Dashboard:** https://localhost:18110 — ports are pinned in `AppHost/Properties/launchSettings.json`
  to the `1811x` block so this can run **alongside a second Aspire app** (give the other app a different
  block, e.g. `1822x`). The dashboard / OTLP / resource-service ports, the web app's port and the MCP server's (5073, which
  Claude Desktop keeps in its settings) are fixed; container ports are randomized and never collide.
- **App URL:** http://localhost:18115, or `http://<computer-name>.local:18115` from other devices at home. The port is
  fixed so pinned pages and calendar subscriptions keep working. Set `WEB_PORT` to run a second checkout alongside.
- **First sign-in:** `admin@home.local`. Aspire makes up the password on the first start. Read it in the dashboard, at the
  `starter-password` parameter. It opens a sample household and an empty one of your own.

## Test it

```bash
dotnet test --project tests/MealPlanner.Tests
```

Starts the real AppHost with `Aspire.Hosting.Testing` on an empty throwaway database and a free port, so it can run beside
your own copy. AI planning and ordering are switched off. Needs Google Chrome as well. Every page is also checked for
[whether everybody can use it](docs/user-guide/aspire-testing.md#can-everybody-use-it), with a screen reader or without a mouse. See
[Testing the whole app](docs/user-guide/aspire-testing.md).

```bash
dotnet test --project tests/MealPlanner.UnitTests
```

Checks calculations and database queries in about 25 seconds.

**[Testing, step by step](docs/user-guide/testing-walkthrough.md)** walks through both, and through trying things by hand with the Aspire
CLI and a stand-in for Claude, with code and pictures.

Tests can start from a ready-made household: a planned week, or one whose review time is over. The same scenarios work in the
Aspire dashboard and in a terminal. **[Ready-made households for tests](docs/user-guide/seeding.md)** shows how, with pictures.

## See how people use it

```bash
ANALYTICS=true aspire run --apphost src/MealPlanner.AppHost
```

Also starts [Umami](https://umami.is), which is open source and keeps the numbers on your computer: funnels, goals and campaign links for
marketing, with pretend visitors to learn on. [flagd](https://flagd.dev) adds A/B tests, for trying two versions of a page. Without this setting nothing is counted.
**[Counting how people use the app](docs/user-guide/analytics.md)** explains it for beginners, with code and pictures.

## Features

- **Plan a week** — AI-generated from household + per-member preferences, or **hand-pick** meals
  (`/pick`) filtered by protein, cook time, title, and who favorited them.
- **Repeat a week** — plan an empty week like an earlier one, without AI. The amounts follow who is home this time.
- **Use up what's left** — list what is in the fridge or freezer. The next plan starts with it, in time for its
  use-by date, and the grocery list says how much is at home.
- **Find recipes by ingredient** — search names and ingredients at once, see what uses up the food you have left, or filter by
  your own tags.
- **Real recipes + images** — every meal is taken from a real recipe page; its source URL and
  `og:image` are saved. Recipes Claude finds but doesn't use are saved too (crawl time isn't wasted).
- **Your own recipes** — save one from its link (the page's schema.org data fills in a form to check first), type one in, edit
  or delete it, and give it a photo of your own, in its form or through Claude. The server only opens public web addresses,
  also after redirects.
- **Nutrition per serving** — calories, carbs, fiber, protein and fat, when the recipe's page says them (schema.org) or somebody
  types them in. Never estimated. **This Week** adds them up per day, next to the household's carb goal.
- **Leftovers** are plan *entries* that reuse a dinner's recipe (tagged "leftovers"), never separate recipes.
- **The right amount** — each dinner is cooked and bought for the people who are home that day and for its leftovers. The
  grocery list and the cooking screen use the same number.
- **Busy evenings** — connect a Google, Outlook or Apple calendar by its private link, and evenings with something on around
  dinner get a quick meal. Only the days are used, never what the events are.
- **Timers** — a cooking step has a timer for each time its text names. Several run at once, and they ring while a recipe is open.
- **What you cooked** — planned meals count as cooked once their day is over, and anyone can correct that on the recipe. The
  library sorts and filters by it.
- **Dining out** — mark any day dining out/away (independent of member profiles); it's dropped from the
  plan and grocery list.
- **Live streaming progress** — generation/tweak shows what Claude is doing (searching → reviewing →
  composing), survives refresh/navigation, dismissible popup; one job per household (server-enforced lock).
- **Tweak** the plan with plain text ("replace Tuesday dinner with salmon"); only that meal changes.
- **Not for Sam: shrimp** — every recipe you can choose, and every planned meal, says who at that table can't eat it: family
  who are home that day and that evening's guests. "Vegetarian" finds chicken broth, "shellfish" finds prawns.
- **Regular items** — milk every week, coffee every other one: each week's grocery list has what is due. The app offers
  to add what you keep putting on the list by hand.
- **Review** meals (per-day, who's away) and the **grocery list** as separate screens. The list is split by store, with the
  departments in the order you walk past them, and you can change that order for each store. The list follows every
  change of the plan by itself, and keeps what was checked off. In the store it can be sorted **by aisle**: look an item up at
  Walmart, Sam's Club or Kroger once, and every later list knows its aisle. Or show Claude
  Desktop a photo of the aisle signs, and it fills in many at once.
- **Shop together** — tag what you'll get, tick off what you got, and see on every phone at once what the others do
  (server-sent events, passed on by Redis). What nobody wants this week can be **removed**, and put back. The app and the list
  also open **without reception**, and ticks are sent later.
- **Smart shopping list** — duplicate ingredients across the week are **consolidated into one
  line with summed quantities** (unit-aware: tsp/tbsp/cup convert and add up; lb/oz too).
  Items are **re-categorized into real store zones** (Produce, Meat, Dairy, Spices, Pantry…),
  **pantry staples** you already own (salt, pepper, oils, common spices) are auto-marked "✓ have",
  and everything is **split by your own stores**: you say what you buy where, also only in bulk (≥3 lb). An item in the
  wrong place is **moved once**, and stays there on every list. One-click **copy as text** to paste into Notes.
- **What you spend** — add what you paid in a store, or show Claude Desktop the receipt: a chart by month and store,
  and what is left of your monthly budget.
- **Ready to order** — check off what's on hand, then start the audited order run (logs store + brand + why).
- **Apple HomeView** — an optional private kitchen link with tonight's recipe for Safari's step-by-step cooking view,
  a meal calendar feed, and a grocery list for Reminders. See `docs/homeview.md`.
- **Backups** — download everything as one file, restore it on this or another computer, and have one a day sent to your own
  Backblaze B2 storage. See [Backups](docs/user-guide/backups.md).
- **Multi-tenant** — households, members with their own prefs/away-days, tenant switcher, master-admin section.
- **Many households** — a master admin adds, renames and closes them, manages their members, changes anybody's profile and photo,
  and can sign in as somebody to help them for an hour. A log that only grows says who it really was and what changed, written by
  Postgres itself.
- **Invitations** — a member makes a link for one family member, which works once and expires after 7 days.
- **Favorites** per member. Each new week gets one or two, first the ones the family hasn't had for the longest.
- **How was it?** — one tap after dinner: again, fine or not again. The planner brings back the hits and leaves out the misses.
- **Forgotten passwords** — a master admin makes a link that works once. For their own, there is a command in the Aspire dashboard.
- **Profiles** with first/last name, editable email, password change, and a photo without the data a phone adds to it.

## Ordering automation

Live checkout at your stores via Playwright is **disabled by default** (`Ordering:Enabled`). Until a
logged-in browser session is provided it logs the full **audit trail** (which store, store-brand vs
name-brand, and why) and writes an order manifest without touching a cart.

## Authentication

ASP.NET Core Identity with bearer tokens. `AppUser` carries `HouseholdId`, `IsAdmin`, name, and avatar;
a separate `AppIdentityDbContext` (own migrations-history table, same Postgres db) keeps Identity tables
apart from the tenant-filtered domain model. Endpoints under `/auth` (`MapIdentityApi`). The **tenant is
derived from the signed-in user's memberships** (`HouseholdMember.IdentityUserId`); `X-Active-Tenant` lets a
multi-household user switch between them. Everything under `/api` needs a sign-in, in development mode too, and an account
without a household gets a 403 from everything but `/api/me`, `/api/my-tenants`, `/api/invitations` and `/api/notifications`. An account becomes a
member only by accepting an invitation (`InvitationEndpoints.cs`). Two things work without that sign-in, each with a secret of
its own: the [kitchen link](docs/homeview.md), which can only read, and the MCP server, which needs the
[key a member made](docs/claude-desktop.md#your-key) for Claude Desktop. With that key Claude can get a link that takes one
photo for one recipe and is good for 15 minutes. Nothing goes by a household's name alone.
The access token lasts an hour and the web app renews it with the refresh token, which lasts 14 days (the framework's
defaults). `signIn.ts` does that for every request and every tab.

## Notifications

`Notifier.cs` sends web push messages, encrypted for the device and signed with a key that each copy of the app makes for itself
(`NotificationKeys`). `public/sw.js` shows them. Devices belong to an account and are in `AppIdentityDbContext`.

`Reminders.cs` looks every minute for what came due since the last look (`Households.RemindedUntil`). What is due when is worked out
in `DinnerReminder.cs` and `PlanReminder.cs` from the plan, the household's `DinnerTime` and what each member chose, and is saved nowhere,
so it can't go stale. Set `Reminders:LookEverySeconds` to look more often.

## Key conventions / gotchas

- **EF array & non-null columns need a default.** A new `List<string>`/`List<DateOnly>` property maps to a
  Postgres `text[]`/`date[]` column that EF scaffolds `NOT NULL` with **no default** — this fails on
  existing rows and **crashes the apiservice on startup**. After `migrations add`, **edit the migration**
  to add `defaultValueSql: "'{}'"` on the array `AddColumn` (and `defaultValue:` on new NOT NULL bools).
- **Two DbContexts, two histories:** `AppDbContext` (domain → `Data/Migrations`) and
  `AppIdentityDbContext` (auth → `Auth/Migrations`). Always pass `--context` + `--output-dir`.
- **Recipes must be real** — the plan schema requires a real `sourceUrl`; the prompt forbids invented URLs.
  Server-side enrichment fetches the page's `og:image`.
- **Tenancy** is enforced by EF global query filters on `TenantEntity`. Use `IgnoreQueryFilters()` only in
  background/seed/planner code that sets `TenantId` explicitly.
- **Colors:** use the names in `index.css`. They can be read on every background here, and the tests check that on each page.
- **Testing:** after testing UI work, save step screenshots to `tmp/screenshots/` (gitignored) and link
  them in the summary (see `CLAUDE.md`).

## Database migrations

```bash
# Domain (AppDbContext)
dotnet ef migrations add <Name> --project src/MealPlanner.Domain \
  --startup-project src/MealPlanner.ApiService --context AppDbContext --output-dir Data/Migrations

# Identity (AppIdentityDbContext)
dotnet ef migrations add <Name> --project src/MealPlanner.Domain \
  --startup-project src/MealPlanner.ApiService --context AppIdentityDbContext --output-dir Auth/Migrations
```

Migrations apply automatically on startup via `DbInitializer`, which also seeds tenants, users, and demo data.

## Good to know before you use it

- **`aspire run` is made for a home network,** not for the open internet. [SECURITY.md](SECURITY.md) says why, and how to report a
  problem. To have the app always on, with an address of its own, put it [on a server](docs/user-guide/server.md).
- **Claude is Anthropic's product, with [its own terms](https://code.claude.com/docs/en/legal-and-compliance).** Everyone who runs
  this app uses their own Claude account. This project isn't affiliated with Anthropic, Apple, Walmart or Sam's Club.

## Docs

- `docs/user-guide/` — the user guide and Aspire tour. Built by the `user-guide` skill before each merge
- `docs/claude-desktop.md` — wire Claude Desktop to the MCP server
- `docs/apple-shortcut.md` — voice + camera inventory intake
- `docs/homeview.md` — cooking, calendar and groceries on Apple HomeView
- `docs/calendars.md` — how busy evenings are read from a calendar's private link
- `docs/remote-access.md` + `deploy/` — a dev tunnel started by Aspire, Cloudflare Tunnel, or UniFi+Caddy
- `docs/user-guide/server.md` + `deploy/send.sh` — the app on a server, with the Docker Compose file that Aspire writes

## Contributing and license

[CONTRIBUTING.md](CONTRIBUTING.md) explains how to help. The code is under the [MIT license](LICENSE). It uses packages with their
own licenses. One to check is [QuestPDF](https://www.questpdf.com/license/), which makes the PDFs: its free Community license is
for individuals and smaller organizations.
