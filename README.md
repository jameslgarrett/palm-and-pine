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
- **AI:** the planner runs the `claude` command on your computer, with the sign-in you gave it, and **streams progress**.
  The app never sees or stores that sign-in, and the use counts toward your own Claude plan. Recipes are grounded in real
  pages via the CLI's WebSearch/WebFetch. [Ollama can plan instead](#local-planning-with-ollama).
- **MCP server:** exposes tools/prompts (recipe capture, planning, ordering) to Claude Desktop.

## Architecture

The code still uses the first name, `MealPlanner`.

```
Aspire (C#)
├─ AppHost            orchestrates Postgres, Redis, apiservice, mcp, web
├─ ServiceDefaults    OTel + health + shared wiring
├─ Domain             EF Core entities + multi-tenant AppDbContext + Identity (AppIdentityDbContext)
├─ ApiService         REST for the PWA + planner (claude CLI or Ollama) + ordering (Playwright, gated)
├─ Mcp                MCP server (tools + prompts) for Claude Desktop
├─ Web                React + Tailwind PWA
├─ Postgres           Aspire-managed container (data volume)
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
command, or [a model that Ollama runs on your computer](#local-planning-with-ollama). Everything else works without them.

- **Dashboard:** https://localhost:18110 — ports are pinned in `AppHost/Properties/launchSettings.json`
  to the `1811x` block so this can run **alongside a second Aspire app** (give the other app a different
  block, e.g. `1822x`). The dashboard / OTLP / resource-service ports, the web app's port and the MCP server's (5073, which
  Claude Desktop keeps in its settings) are fixed; container ports are randomized and never collide.
- **App URL:** http://localhost:18115, or `http://<computer-name>.local:18115` from other devices at home. The port is
  fixed so pinned pages and calendar subscriptions keep working. Set `WEB_PORT` to run a second checkout alongside.
- **First sign-in:** `admin@home.local`. Aspire makes up the password on the first start. Read it in the dashboard, at the
  `starter-password` parameter. It opens a sample household and an empty one of your own.

## Local planning with Ollama

Install [Ollama](https://ollama.com/) and start it on the computer that runs the app. Then, in a macOS or Linux shell:

```bash
ollama pull qwen3:14b
PLANNER=ollama aspire run --apphost src/MealPlanner.AppHost
```

This plans and changes weeks with Ollama, for every household in this copy of the app. Without `PLANNER`, Claude plans. To use
another model, set `OLLAMA_MODEL` to its name. It has to support structured output.

- **It stays on this computer.** What the household wants goes to Ollama at `127.0.0.1:11434`, and never to Claude, also when
  Ollama fails.
- **The model makes the recipes up.** It doesn't search the web, read sales ads or fetch photos. Check ingredients, allergens and
  cooking instructions before you use them. Each of these recipes says so in its notes.
- **It takes several minutes,** and stops after 9. If a week takes longer, plan dinners only. When it fails, the week stays as it was.

Claude Desktop and the MCP server work as before.

## Test it

```bash
dotnet test --project tests/MealPlanner.Tests
```

Starts the real AppHost with `Aspire.Hosting.Testing` on an empty throwaway database and a free port, so it can run beside
your own copy. AI planning and ordering are switched off. Needs Google Chrome as well. See
[Testing the whole app](docs/user-guide/aspire-testing.md).

```bash
dotnet test --project tests/MealPlanner.UnitTests
```

Checks calculations and database queries in about 25 seconds.

**[Testing, step by step](docs/user-guide/testing-walkthrough.md)** walks through both, and through trying things by hand with the Aspire
CLI and a stand-in for Claude, with code and pictures.

Tests can start from a ready-made household: a planned week, or one whose review time is over. The same scenarios work in the
Aspire dashboard and in a terminal. **[Ready-made households for tests](docs/user-guide/seeding.md)** shows how, with pictures.

## Features

- **Plan a week** — AI-generated from household + per-member preferences, or **hand-pick** meals
  (`/pick`) filtered by protein, cook time, title, and who favorited them.
- **Repeat a week** — plan an empty week like an earlier one, without AI. The amounts follow who is home this time.
- **Use up what's left** — list what is in the fridge or freezer. The next plan starts with it, and the grocery list says how
  much is at home.
- **Real recipes + images** — every meal is taken from a real recipe page; its source URL and
  `og:image` are saved. Recipes Claude finds but doesn't use are saved too (crawl time isn't wasted).
- **Your own recipes** — save one from its link (the page's schema.org data fills in a form to check first), type one in, edit
  or delete it, and give it a photo of your own, in its form or through Claude. The server only opens public web addresses,
  also after redirects.
- **Leftovers** are plan *entries* that reuse a dinner's recipe (tagged "leftovers"), never separate recipes.
- **The right amount** — each dinner is cooked and bought for the people who are home that day and for its leftovers. The
  grocery list and the cooking screen use the same number.
- **Busy evenings** — connect a Google, Outlook or Apple calendar by its private link, and evenings with something on around
  dinner get a quick meal. Only the days are used, never what the events are.
- **What you cooked** — planned meals count as cooked once their day is over, and anyone can correct that on the recipe. The
  library sorts and filters by it.
- **Dining out** — mark any day dining out/away (independent of member profiles); it's dropped from the
  plan and grocery list.
- **Live streaming progress** — generation/tweak shows what Claude is doing (searching → reviewing →
  composing), survives refresh/navigation, dismissible popup; one job per household (server-enforced lock).
- **Tweak** the plan with plain text ("replace Tuesday dinner with salmon"); only that meal changes.
- **Review** meals (per-day, who's away) and the **grocery list** (store → zone) as separate screens. The list follows every
  change of the plan by itself, and keeps what was checked off.
- **Shop together** — tag what you'll get, tick off what you got, and see on every phone at once what the others do
  (server-sent events, passed on by Redis). Ticks made without reception are sent later. What nobody wants this week can be
  **removed**, and put back.
- **Smart shopping list** — duplicate ingredients across the week are **consolidated into one
  line with summed quantities** (unit-aware: tsp/tbsp/cup convert and add up; lb/oz too).
  Items are **re-categorized into real store zones** (Produce, Meat, Dairy, Spices, Pantry…),
  **pantry staples** you already own (salt, pepper, oils, common spices) are auto-marked "✓ have",
  and **bulk proteins (≥3 lb) route to Sam's** while fresh items stay at Walmart. One-click
  **copy as text** to paste into Walmart/Notes.
- **Ready to order** — check off what's on hand, then start the audited order run (logs store + brand + why).
- **Apple HomeView** — an optional private kitchen link with tonight's recipe for Safari's step-by-step cooking view,
  a meal calendar feed, and a grocery list for Reminders. See `docs/homeview.md`.
- **Backups** — download everything as one file, restore it on this or another computer, and have one a day sent to your own
  Backblaze B2 storage. See [Backups](docs/user-guide/backups.md).
- **Multi-tenant** — households, members with their own prefs/away-days, tenant switcher, master-admin section.
- **Invitations** — a member makes a link for one family member, which works once and expires after 7 days.
- **Favorites** per member; **profiles** with first/last name, editable email, password change, drag-and-drop avatar.

## Ordering automation

Live Walmart/Sam's checkout via Playwright is **disabled by default** (`Ordering:Enabled`). Until a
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

- **It is made for a home network,** not for the open internet. [SECURITY.md](SECURITY.md) says why, and how to report a problem.
- **Groceries are split between Walmart and Sam's Club.** Other stores aren't supported yet.
- **Claude is Anthropic's product, with [its own terms](https://code.claude.com/docs/en/legal-and-compliance).** Everyone who runs
  this app uses their own Claude account. This project isn't affiliated with Anthropic, Apple, Walmart or Sam's Club.

## Docs

- `docs/user-guide/` — the user guide and Aspire tour. Built by the `user-guide` skill before each merge
- `docs/claude-desktop.md` — wire Claude Desktop to the MCP server
- `docs/apple-shortcut.md` — voice + camera inventory intake
- `docs/homeview.md` — cooking, calendar and groceries on Apple HomeView
- `docs/calendars.md` — how busy evenings are read from a calendar's private link
- `docs/remote-access.md` + `deploy/` — a dev tunnel started by Aspire, Cloudflare Tunnel, or UniFi+Caddy

## Contributing and license

[CONTRIBUTING.md](CONTRIBUTING.md) explains how to help. The code is under the [MIT license](LICENSE). It uses packages with their
own licenses. One to check is [QuestPDF](https://www.questpdf.com/license/), which makes the PDFs: its free Community license is
for individuals and smaller organizations.
