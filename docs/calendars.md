# Calendars: busy evenings

People connect a calendar in **Household** with its private link. [The user guide](user-guide/household.md#busy-evenings) says how.
This page is about how it works.

## Why a link and not a sign-in

Google, Outlook and Apple all offer a link to a calendar in the iCalendar format (`.ics`). Reading one needs no app registration
with Google or Microsoft, no approval and no tokens to renew, so it works for anyone who runs their own copy. The price is that
the link is a secret, and that the calendar's owner has to make it.

## What happens with it

1. `POST /api/calendars` reads the link once, and refuses it when there is no calendar behind it.
2. When a week is planned or changed, `HouseholdCalendars` reads every calendar of the household again. Planning gets a list of
   dates and nothing else, and so does `get_meeting_nights` in Claude Desktop.
3. A calendar that can't be read doesn't stop the planning. **Household** then shows what is wrong with it.

`CalendarFile` decides which evenings are busy: those with an event at any time between 5 and 8 PM on the kitchen's clock
(`Kitchen:TimeZone`, or else the server's). All-day events, cancelled ones and ones marked as free don't count.
[Ical.Net](https://github.com/ical-org/ical.net) works out repeating events. It gets the events one at a time, so a broken one can't
hide the others. A time zone that nobody knows counts as the kitchen's.

## Keeping the link secret

- The app never shows it again, only the name of its website.
- It is in no log and no trace. `PublicWebReader.ReadSecretAsync` reads it without tracing, because a trace has the whole address in
  it. [A test](../tests/MealPlanner.Tests/CalendarTests.cs) looks through both.
- It is saved in the database as it is, so it is also in a [backup](user-guide/backups.md).
- Like every address that people type, it can't lead into the home network.
