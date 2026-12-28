# Getting started

## Start the app

You need [Docker](https://www.docker.com/products/docker-desktop/) running, the .NET 11 SDK, Node 20.19 or newer, and the
[Aspire CLI](https://aspire.dev/get-started/install-cli/). For AI planning, also install the `claude` command and sign in
to it once with your own Claude account. Everything else works without it.

```bash
aspire run --apphost src/MealPlanner.AppHost
```

The first start takes longer, because it downloads the database and cache images and the web packages. When every line in
the [dashboard](aspire-tour.md#the-dashboard) says **Running** or **Finished**, open:

- **On this computer:** http://localhost:18115
- **On your phone at home:** `http://<computer-name>.local:18115`

The address stays the same after every restart, so you can bookmark it or add it to your Home Screen. To reach it away
from home, see [remote access](../remote-access.md).

Anyone on your home network can open that address, but they need to sign in to see or change anything. Two things work
without signing in, and only once you make them: a [kitchen link](kitchen-display.md), and the link you send a
[dinner guest](household.md#let-a-guest-say-what-they-eat), which shows them their own invitation.

## Sign in

<img src="images/sign-in.jpg" width="260" alt="The sign-in screen with email and password">

A new database comes with one account, `admin@home.local`. Aspire makes up its password on the first start. To read it:

1. In the [dashboard](aspire-tour.md#the-dashboard), select `starter-password`, under **Parameters**.
2. Under **Value**, tap the eye (**Show value**).

The account opens two households. **Demo Household** has three recipes and a plan for the current week, to try things in.
**My Household** is empty and yours to fill: choose it under **Switch Household** in the account menu.

Once you are in, put in your own email and [a password you'll remember](household.md#your-profile). The dashboard keeps
showing the first one. Before you put a lot in, set up [backups](backups.md). Google and Microsoft sign-in appear here once they are [set up](../sso.md).

Did you [forget your password](household.md#if-you-forgot-your-password)? You can choose a new one with a link.

You stay signed in on that device for as long as you open the app at least once every two weeks. **Sign Out** in the
account menu signs out every tab of that browser.

## Find your way around

The six tabs follow a week: **This Week** to plan it, **Recipes** to browse, **Meals** to review with the family,
**Groceries** and **Order** to shop, and **Household** for everyone's preferences. On a wide screen the tabs are at the
top. The app follows your device's light or dark setting.

<img src="images/account-menu.jpg" width="260" alt="The account menu with profile, household settings, admin and the list of households"> <img src="images/this-week-dark.jpg" width="260" alt="This Week in dark mode">

Tap your initials for the account menu. If you belong to more than one household, **Switch Household** changes which one
you see. Each household has its own recipes, plans and lists, and none of them can see another's. A [master
admin](household.md#sign-in-as-somebody) can help in any of them, and what they do there is logged.

<img src="images/no-household.jpg" width="260" alt="A new account that is told it is not in a household, with the buttons Check Again and Sign Out">

An account that isn't in any household sees this instead of the tabs, and no household's data. A member of the household can
[invite that person](household.md#let-someone-sign-in).

Next: [plan your first week](planning.md).
