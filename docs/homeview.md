# Apple HomeView

HomeView's Safari has a built-in cooking view: ingredients, one step at a time, and timers you start by tapping a time.
It appears on pages that carry schema.org `Recipe` data. The app provides such pages, plus feeds for Calendar and Reminders.

## Set it up

1. In the app, open **Household settings → Apple HomeView** and choose **Turn on kitchen link**.
2. **Cooking:** open **Tonight's dinner** in Safari on an iPhone and hold the phone near HomeView. On HomeView, tap the
   address field, then **Pin**. The address stays the same, and the page always shows tonight's dinner and the next 7 days.
   For any other recipe, use **Cook on HomeView** at the bottom of cook mode.
3. **Calendar:** choose **Subscribe to meals** on the iPhone. HomeView shows calendars from the paired iPhone.
4. **Groceries:** make the Shortcut below, which adds the grocery list to Reminders.

HomeView must be on the same network as the computer running the app, unless you have set up
[remote access](remote-access.md).

### Shortcut: grocery list to Reminders

1. **Get Contents of URL:** the "Grocery list for Reminders" address from Household settings.
2. **Split Text** by **New Lines**.
3. **Repeat with Each** → **Add New Reminder** with *Repeat Item*, in your grocery list.

Running it twice adds the items twice.

## What the app does for HomeView

| HomeView feature | How the app supports it |
| --- | --- |
| Step-by-step recipe view | Kitchen pages have the recipe data in their HTML, with no sign-in or script needed. Cook mode has it too, but adds it with JavaScript. |
| Timers | Step text keeps its times. A step's stored timer is added to the text if the text doesn't mention a time. |
| Pinned pages, Handoff | One permanent "tonight" address, on a fixed port. |
| Calendar and its widget, Siri | `meals.ics`: an all-day event per meal, linked to its recipe, plus dining-out days. |
| Reminders | `groceries.txt`: what's left to buy, one item per line. |
| Voice control, reading aloud | Every control has its own spoken name, and kitchen pages use plain headings and lists. |
| 448×364 screen | On short screens the header shrinks, the tab bar stops covering content, and pop-ups scroll. Touch targets are larger on touch screens. |

These need a native iPhone app, so a web app can't offer them: widgets, Live Activities, and Siri actions (App Intents).

## The kitchen link

- It is off by default. Anyone with the link can see the household's recipes, meals and grocery list, but can't change them.
- **Replace link** and **Turn off** stop the old address immediately, including pinned pages and calendar subscriptions.
- The link is the only way to see the household's recipes, meals and groceries without signing in, apart from a member's own
  key for [Claude Desktop](claude-desktop.md#your-key). Everything under `/api` needs a sign-in, also in development mode
  (`aspire run`), with one exception: `/api/guest-link` answers whoever has a
  [dinner guest's link](user-guide/household.md#let-a-guest-say-what-they-eat), with that guest's own invitation and nothing else.
- "Tonight", which planned meals are over, and [dinner reminders](user-guide/household.md#dinner-reminders) follow the server's clock. If the server is in another time zone, set `Kitchen:TimeZone`, for example
  `America/Chicago`.
- The web port is 18115. To run a second checkout at the same time, set `WEB_PORT` for one of them.

Endpoints: `/kitchen/{token}`, `/kitchen/{token}/recipe/{id}`, `/kitchen/{token}/meals.ics`, `/kitchen/{token}/groceries.txt`.
The code is in `Endpoints/KitchenEndpoints.cs` and `Kitchen/` in the ApiService.

## Not yet confirmed on a real HomeView

This was tested in a desktop browser at HomeView's size, not on the device. Check these first:

- Safari offers the recipe view on a kitchen page served over plain `http` on the home network.
- Safari finds the recipe data in cook mode, where JavaScript adds it.
- The iPhone accepts the calendar subscription over `http`, and HomeView then shows it.

The recipe data includes the servings when they are known: for recipes that Claude planned, that were saved from a link, or that
have them filled in in the recipe form. Its amounts are as written, because the steps repeat them. The page itself says how many
times the recipe to cook for the planned meal.
Ingredients are grouped by kitchen area, so they are easy to gather.

## Sources

- [Safari on Apple HomeView](https://webkit.org/blog/18608/safari-on-apple-homeview/) (WebKit): recipe data, screen size, controls
- [Browse the web on HomeView](https://support.apple.com/guide/apple-homeview/browse-the-web-dev61571b33b/27/homeview/27) (Apple): recipe view, pinning, Handoff
- [Apple HomeView User Guide](https://support.apple.com/guide/apple-homeview/welcome/homeview) (Apple)
- [RecipeSage issue 2841](https://github.com/julianpoy/RecipeSage/issues/2841): recipe data must be in the page's HTML when it loads
