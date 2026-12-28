# Palm & Pine — working agreements

## Testing & screenshots (REQUIRED)
- Test with the `aspire-testing` skill: `dotnet test --project tests/MealPlanner.Tests` starts the real AppHost on a throwaway
  database. Add a test for each new behavior.
- Everybody can use every page: `Browser.SaveStepAsync` also checks it (axe, WCAG 2.2 AA, light and dark). Fix the page, never the check.
- After testing my own work, ALWAYS capture screenshots of each step/screen exercised and save them under `tmp/screenshots/` (gitignored).
- When responding after testing, ALWAYS provide references to those screenshots — link the `tmp/screenshots/` folder and call out the key files so they can be reviewed.

## Merging (REQUIRED)
- Every merge ships a complete, current user guide. Use the `user-guide` skill on the PR branch as the last step before merging.
  A hook refuses `gh pr merge` while `docs/user-guide` is out of date; never work around it.
- This repo is also a demo of Aspire. Prefer Aspire's own features over custom scripts, and explain them in the guide.

## Stack
- Backend: Aspire (not ".NET Aspire", its old name), C# only. Frontend: React + Tailwind (no Blazor).
- Planning shells out to the headless `claude` CLI (the sign-in it already has; never handle or store it), streaming progress.
- One AI is one `IMealWriter`, with everything only that AI needs. `WeekPlanner` is the same for all of them and never asks which one
  it has. Choose it in `Program.cs`, nowhere else.
- What is counted about how people use the app is one list, `Tracked.cs`, and never says who somebody is or what they eat. Off unless
  `ANALYTICS=true`. `Program.cs` chooses the `IAnalytics`.
- Recipes must be grounded in REAL web pages (WebSearch/WebFetch) — never hallucinated URLs; the real og:image is fetched server-side.

## Gotchas (learned the hard way)
- **EF array/non-null columns crash startup without a default.** A new `List<string>`/`List<DateOnly>`
  property → Postgres `text[]`/`date[]` column scaffolds `NOT NULL` with NO default and fails on existing
  rows, crashing the apiservice on boot ("apiservice Running -> Finished"). After `migrations add`, edit
  the migration: add `defaultValueSql: "'{}'"` on array `AddColumn` (and `defaultValue:` on new NOT NULL bools).
- Two DbContexts: `AppDbContext` (`Data/Migrations`) + `AppIdentityDbContext` (`Auth/Migrations`) — always
  pass `--context` and `--output-dir` when adding migrations.
- Leftovers are meal **entries** (`IsLeftover`, reuse the dinner's recipe), never separate "(Leftovers)" recipes.

## Run
- `aspire run --apphost src/MealPlanner.AppHost` (dashboard pinned to https://localhost:18110).
- The web app is pinned to http://localhost:18115 (HomeView pins and calendar subscriptions need a stable address; override with
  `WEB_PORT`). Other service ports are dynamic. A new database has one login, `admin@home.local`
  (master admin); its password is the `starter-password` parameter in the dashboard.
- The app is called Palm & Pine. Projects, the database and the `mealplanner` MCP server keep their first name: the saved data
  and people's Claude Desktop settings depend on it.
- This repo is public: never put a real household, name, address, email or password in code, tests, docs or pictures.
  Remove all metadata from a photo before adding it.
- After any backend change, rebuild + relaunch Aspire (migrations apply on startup via `DbInitializer`).
