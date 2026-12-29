# Palm & Pine: user guide

Plan a week of dinners, lunches and breakfasts, cook them step by step, and walk out with one combined grocery list. Claude can plan
the whole week from your family's preferences, using real recipes from the web, or you can pick the meals yourself.

This guide has two halves. The first is for the people using the app. The second is for developers: the app is also a
working example of [Aspire](https://aspire.dev), which starts and connects its database, cache, services and web app
with one command.

<img src="images/this-week.jpg" width="260" alt="This Week: a card for each day with its dinner, cooking time and a dining-out button"> <img src="images/recipe.jpg" width="260" alt="A recipe with buttons for its ingredients and for step-by-step cooking"> <img src="images/groceries.jpg" width="260" alt="The grocery list, grouped by store and by department">

## Using the app

1. [Getting started](getting-started.md): start it, sign in, find your way around
2. [Planning a week](planning.md): let Claude plan, pick meals yourself or write down your own plan, then adjust
3. [Recipes and cooking](recipes.md): find, add, change, scale, cook, pair a drink and print
4. [Groceries and ordering](groceries.md): the combined list, shopping together, what you already have, the order trail
5. [Your household](household.md): preferences, family members, away days, guests, the home bar, accounts, notifications, and managing
   several households
6. [Backups](backups.md): download one, restore one, and one a day in Backblaze B2
7. [Kitchen display, calendar and Reminders](kitchen-display.md): Apple HomeView and iPhone
8. [Claude Desktop](claude-desktop.md): plan and order by talking to Claude
9. [On a server](server.md): put the app on the internet, always on, with Docker Compose from Aspire

## How it uses Aspire

10. [A tour of the AppHost and dashboard](aspire-tour.md): what each line gives us, with pictures from this app
11. [Testing, step by step](testing-walkthrough.md): from a unit test to a pretend Claude in your terminal, with code and pictures
12. [Testing the whole app](aspire-testing.md): how the tests start the real thing, safely
13. [Ready-made households for tests](seeding.md): start a test, or a try by hand, from the state you need
14. [Counting how people use the app](analytics.md): funnels, goals, campaigns and A/B tests for beginners, with Umami and flagd

[Troubleshooting](troubleshooting.md) covers both halves.

---

Every picture here was taken automatically from the running app with its built-in sample household, by the same Aspire
fixture that runs the tests. The guide is rebuilt before each merge, so it matches the code next to it.
