# Calendar integration (meeting nights)

`get_meeting_nights` calls `ICalendarService` (DI'd in `MealPlanner.Mcp`). The current
`StubCalendarService` returns none. To go live, implement and register a real service that
reads a **work Google Calendar** + a **personal Outlook calendar** and returns the dates
that have evening events (those become easy crockpot/≤20-min nights).

## What to build
A `CompositeCalendarService : ICalendarService` that queries both providers for the week and
returns the union of dates with an evening event (e.g. after 5pm):

- **Google** — `Google.Apis.Calendar.v3` NuGet. OAuth: create a Google Cloud project + OAuth
  client, store the refresh token per tenant. `Events.List` with `timeMin/timeMax` for the week.
- **Outlook** — `Microsoft.Graph` NuGet. Register an app in Entra ID; `/me/calendarView`
  with `startDateTime/endDateTime`. Per-tenant token.

## Credentials (per tenant)
Store provider tokens per household (a `CalendarConnection` table keyed by `TenantId`, or a
secrets store). These require **your** Google Cloud + Entra app registrations — that's the only
remaining step; the seam (interface, DI, MCP tool) is already in place.
