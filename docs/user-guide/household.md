# Your household

## Preferences

<img src="images/household.jpg" width="260" alt="Household settings: switches, appliances, dislikes and pantry staples">

**Household** (`/settings`) shapes every plan Claude makes:

| Setting | What it does |
| --- | --- |
| **Low-Carb** | Plans low-carb meals |
| **Carb Goal** | The most grams of carbs a day for one person. Claude aims for it, and [This Week](planning.md#carbs-and-calories) marks the days that are over it. Empty means no goal |
| **Plan Lunches (Leftovers)** | Adds lunches, using leftovers where it can |
| **Plan Breakfast** | Adds breakfasts. Off until you turn it on |
| **Store Brand by Default** | Puts store brands on the grocery list |
| **Dinner Time** | When you eat. [Reminders](#reminders) to start cooking count back from it |
| **Appliances We Have** | Claude plans recipes that work with these |
| **Dietary Restrictions & Dislikes** | Avoided for everyone |
| **Pantry Staples** | Marked **Have** on the grocery list |
| **Weekly Sales Ad Link** | Claude reads the ad and favors what's on sale |
| **Notes for the Planner** | Anything else, such as "kid-friendly Fridays". Claude Desktop reads them again when it [builds an order](claude-desktop.md#what-you-can-ask-for) |

Tap **Save Settings** when you're done. If they can't be saved, for example without a connection, the page says so under the
button and keeps what you typed. The same goes for [family members](#family-members) and their away days. Where you buy your groceries, and what you buy every week, have their own pages: see [your
stores](groceries.md#your-stores) and [regular items](groceries.md#regular-items). **What You Spend** next to them shows [your
spending](groceries.md#what-you-spend) by month and store.

## Busy evenings

<img src="images/busy-evenings.jpg" width="260" alt="Busy Evenings with a connected calendar, the busy evenings of the next 14 days, and fields for a name and a private link">

Connect a calendar, and Claude plans a quick dinner for each evening that has something in it between 5 and 8 PM. Under **Busy
Evenings**, type a name, paste the calendar's private link and tap **Add Calendar**. You can add up to 10, such as one for
each person.

Where to find the link:

| Calendar | Where |
| --- | --- |
| Google | On a computer, open the calendar's **Settings and sharing**. Under **Integrate calendar**, copy the **Secret address in iCal format** |
| Outlook | On the web, open **Settings**, **Calendar**, **Shared calendars**. Under **Publish a calendar**, publish it and copy the **ICS** link |
| Apple | On an iPhone, open **Calendar**, **Calendars**, and tap the info button next to an iCloud calendar. Turn on **Public Calendar** and tap **Share Link** |

A work or school account may not offer the link.

> **Keep the link to yourself.** Whoever has it can read the whole calendar. Palm & Pine doesn't show it again after you add it, but it
> is in your [backups](backups.md).

The app shows the busy evenings of the next 14 days, so you can check that it reads the calendar correctly. Only the days are used:
what the events are is never saved, shown or sent to Claude. All-day events, cancelled ones and ones marked as free don't count.

The calendar is read again each time you plan or change a week. A week that is already planned stays as it is when your calendar
changes. If a calendar can't be read, planning goes on without it, and the reason appears under its name.

## Family members

<img src="images/family-members.jpg" width="260" alt="A family member with likes, dislikes and dietary restrictions, 21+ ticked, drink notes and away days">

Give each person their likes, dislikes and dietary restrictions. They count only on days that person is home. The app also
[warns you about a meal](planning.md#when-somebody-cant-eat-a-meal) that somebody can't eat. Add an **Away
Day** for each date someone is gone. **Meals** then shows who is away, planning leaves out their preferences, and
the [grocery list](groceries.md#how-much-is-bought) buys less.

**21+** and **Drink Notes** are for [pairing a drink](recipes.md#pair-a-drink) with a recipe, not for planning meals. Wine,
beer and cocktails are suggested only for a table where somebody has **21+** ticked, and nobody has until you tick it. **Drink
Notes** are that person's taste, such as "Dry whites, no rum".

Someone who signs in has their own likes, dislikes, dietary restrictions, **21+** and **Drink Notes** in
[Your Profile](#your-profile) as well, so they don't need Household settings to say what they eat and drink.

Each person has their own save button. Under each name you see whether that person can sign in, and with which email.

## Let someone sign in

Adding a family member doesn't give them a sign-in. Any member who has one can invite the others:

<img src="images/invitation.jpg" width="260" alt="Robin's card with an invitation link, the buttons Share and Copy Link, and Cancel Invitation">

1. Add the person under **Family Members**, if they aren't there yet.
2. Tap **Invite to Sign In** on their card, then **Share** or **Copy Link**. Send the link to that person only: whoever opens
   it first can join.
3. They open it, which shows the page **You're Invited** (`/join`). There they create an account or sign in with the one they
   have, and tap **Join**.

This is also the only way to get an account. Nobody can create one without an invitation that still works. The first person in a new
household gets theirs from a [master admin](#add-and-manage-households).

<img src="images/invited.jpg" width="260" alt="The page behind the link, asking for an email and password for a new account"> <img src="images/join.jpg" width="260" alt="The question whether to join the household as Robin, with the buttons Join and Use Another Account">

They join as the family member you invited, so their likes, dislikes and away days stay as they are. They can see and change
everything in this household, and invite and remove people too. In **Groceries** you can now
[shop together](groceries.md#shop-together).

A link works once and expires after 7 days. The app shows it only right after you make it. If it got lost, tap **Make a New
Link**, which also stops the earlier one. **Cancel Invitation** stops it without a new one.

Whether the link opens for someone who isn't at your home depends on [where it starts](#where-a-link-starts).

**Remove** takes away someone's access at once, also with their [Claude Desktop key](claude-desktop.md#who-can-use-it). It
deletes their preferences and favorites, and cancels the invitations they made. The last person who can sign in can't be
removed, because then nobody could invite anyone. Only a [master admin](#add-and-manage-households) can remove them.

### Where a link starts

A link you send has to open where the other person is. That goes for an invitation to sign in, for a
[guest's link](#let-a-guest-say-what-they-eat) and for a link after a [forgotten password](#if-you-forgot-your-password).

| The app | The link starts with | It opens |
| --- | --- | --- |
| Was told its [address away from home](../remote-access.md#tell-the-app-its-address) | That address, wherever you make the link | Anywhere |
| Wasn't told, and you have it open at an address that starts with `https://` | The address you have open | Wherever that address does |
| Wasn't told, and you have it open at home | The address you have open, with this computer's name if that is `localhost` | Only on your home network |

In the last case the app says so above the link: "It opens only on your home network. The app doesn't know an address that works
away from home." Such a link is fine for someone who is at your home, on your Wi-Fi. For anyone else, whoever runs the app
tells it its address once, and then you tap **Make a New Link**.

The pictures in this chapter are of an app that was told `https://dinner.example.com`.

## Guests

**Guests** (`/guests`), at the bottom of **Household**, is for the people you have over for dinner. Type a name and tap **Add**.
Under **Coming for Dinner**, choose each evening they come and tap **Add Evening**.

<img src="images/guests.jpg" width="260" alt="Sam's card on the Guests page: Saturday under Coming for Dinner, fields for likes, dislikes, dietary restrictions and drinks, and a link to send">

On those evenings, dinner is for everyone at the table:

- Claude plans it for that many people, and to what your guests like, dislike and can't eat, as well as to your own
  household's preferences. [Claude Desktop](claude-desktop.md#the-tools-behind-it) knows about them too.
- When you choose the dinner yourself, each recipe [says who can't eat it](planning.md#when-somebody-cant-eat-a-meal).
- **This Week** names the guests on that day, and above **Plan This Week for Me** before the week is planned.
- The [grocery list](groceries.md#how-much-is-bought) buys for them, and the recipe [shows the same amounts](recipes.md#cook-it).
  Guests eat the dinner only: its leftovers are counted for the people who live there.
- When you [pair a drink](recipes.md#pair-a-drink) with that dinner, it is for them too: a guest's **21+** and **Drink Notes**
  count like a family member's.

A week that is already planned keeps its meals when you add or remove a guest. Only the amounts change, and a dinner that your
guest can't eat gets a warning. To have the dinner chosen for them, ask under **Tweak This Plan** or plan the week again.

### Let a guest say what they eat

You can type a guest's likes, dislikes, dietary restrictions and drinks yourself. Each guest has their own save button. Or let
them do it:

1. Tap **Invite with a Link** on their card, then **Share** or **Copy Link**, and send it to them.
2. They open it, which shows the page **You're Invited to Dinner** (`/guest`) with the evenings you expect them. They need no
   account and no app.
3. They fill in what they eat. Under **What You Drink** they can tick **21+** and say what they like to drink. Then they tap
   **Save**. It is on their card the next time you open **Guests**.

<img src="images/guest-invitation.jpg" width="260" alt="The page behind a guest's link: the evening they are invited, what they like, dislike and can't eat, and what they drink">

The link shows a guest their own invitation and nothing else: your household's name, their evenings, and what is saved about
what they eat. It works for 30 days, as often as they like. The app shows it only right after you make it. If it got lost, tap
**Make a New Link**, which also stops the earlier one. **Cancel Link** stops it without a new one.

A guest is rarely at your home when they open the link. Whether it opens where they are depends on
[where it starts](#where-a-link-starts).

### A guest who has Palm & Pine too

Someone who plans their own meals with Palm & Pine has already said what they eat, as a family member at home. On the page
behind their link they tap **I Have a Palm & Pine Account**, sign in, and tap **Use My Own Profile**. From then on:

- Dinner follows the likes, dislikes and dietary restrictions they keep at home, as they are on the day you plan. Drinks follow
  the **21+** and **Drink Notes** they keep there. What you typed in for them is kept, but doesn't count. As long as their account
  says nothing about what they eat, what you typed in still counts, also for drinks.
- Their card says **Brings their own profile** and shows these preferences. It doesn't say which account it is, and they see
  nothing more of your household than before.
- Only they can connect their account, and only they can undo it: with **Stop Using My Profile** behind their link, or at any time
  under **Dinner Guest At** in [their profile](#your-profile), also when the link no longer works. Someone who lives in your
  household can't be its guest.

**Remove** deletes a guest with their evenings, and stops their link.

## Home bar

<img src="images/home-bar.jpg" width="260" alt="Home Bar: a field for what you have, and below it a gin, Campari, a beer, tonic water and limes, each on its own shelf">

**Home Bar** (`/bar`), under **Drinks** at the bottom of **Household**, lists everything you have to pour or mix with: bottles,
mixers, fruit and garnishes. Type one thing or a whole list, with commas or on lines of their own, and tap **Add**. What is
there already isn't added twice.

The app puts each thing on a shelf by its name: **Spirits**, **Liqueurs & Vermouth**, **Wine**, **Beer & Cider**, **Mixers**,
**Fruit & Garnishes** or **Other**. If it chose the wrong one, tap the arrows next to the name and pick another. The **×** takes
something off the list, for when a bottle is empty.

When you [pair a drink](recipes.md#pair-a-drink) with a recipe, the suggestions start from this list. Be as exact as you like:
"Gin" is enough, and "London Dry Gin" lets Claude choose drinks that suit that one. The bar belongs to the household, so everyone
who can sign in sees and changes the same one. It holds up to 150 things.

## Your profile

<img src="images/profile.jpg" width="260" alt="Your profile with photo, name and email, What You Eat with likes, dislikes and dietary restrictions, and What You Drink with 21+ ticked and drink notes"> <img src="images/change-password.jpg" width="260" alt="The Change Password form with fields for the current password and twice the new one">

**Your Profile** (`/me`), in the account menu, has your name, photo and the email you sign in with. Tap the photo to choose another
one. **Remove Photo** takes it away, and your initials show instead. Of a photo, only the picture is
kept: not where and when it was taken, or with which phone. A JPEG photo from before the app did this is cleaned when the app
starts. Another kind keeps its data until you choose a photo again.

After changing the email you have to sign in again within an hour, with the new one. An email that another account signs in with
can't be yours too.

A master admin can [change all of this for you](#change-somebodys-profile), except your password.

**What You Eat** has your own **Likes**, **Dislikes** and **Dietary Restrictions**, with commas between them. **What You
Drink** has your own **21+** box and **Drink Notes**. **Save Profile** saves them with the rest.

They are the ones on your card under [Family Members](#family-members): a change in either place shows in both, and everyone
in the household sees it. The week is planned around what you eat on the days you are home, and a household where you
[come for dinner with your own profile](#a-guest-who-has-palm--pine-too) plans that dinner around it too. If you are in more
than one household, they are for the one you have open.

If other households use your profile because you [come there for dinner](#a-guest-who-has-palm--pine-too), **Dinner Guest At** lists
them. Tap **Stop** next to one, and it no longer sees what you like, dislike and can't eat, or what you drink.

To change your password, fill in your current one and the new one twice, and tap **Change Password**. A new one needs at least 8
characters, with a capital letter, a small letter, a number and a symbol. You stay signed in on this
device. Your other devices are signed out within an hour, and a [shortcut](../apple-shortcut.md) that signs in with the old
password needs the new one. A [Claude Desktop key](claude-desktop.md#who-can-use-it) keeps working until you turn it off.

### After too many wrong passwords

After five wrong passwords in a row, nobody can sign in to that account for five minutes. The page then says "Invalid email or
password", also for the right one. After ten from one network within five minutes, whichever accounts they were for, it says "Too many
wrong passwords from your network". Wait five minutes, then try again. Right passwords don't count, so any number of people can sign
in from the same Wi-Fi. A device that is signed in stays signed in.

### If you forgot your password

<img src="images/forgotten-password.jpg" width="260" alt="Forgotten Password in Master Admin, with a link for robin@example.com and buttons to share or copy it"> <img src="images/new-password.jpg" width="260" alt="The page behind the link, asking twice for a new password for robin@example.com">

The app sends no email, so a [master admin](#master-admin) helps:

1. The admin opens **Master Admin** (`/admin`), types your email under **Forgotten Password** and taps **Make Link**.
2. They send you the link. It works once, for a day, and a newer one replaces it.
3. You open it (`/new-password`), choose a new password and are signed in. Your other devices are signed out within an hour.

**Send the link only to the person it is for.** Whoever opens it can use their account. Whether it opens away from your home
depends on [where it starts](#where-a-link-starts).

**You are the master admin yourself?** On a [server](server.md#what-is-different-there), the app has no way to help you. At
home, on the computer that runs the app, open the [dashboard](aspire-tour.md#the-dashboard) and choose **Reset a Password** in the
**⋯** menu of `apiservice`. Type the email you sign in with, and open the link it gives you.

![The dialog in the Aspire dashboard, with admin@home.local as the email](images/dashboard-password-link.jpg)

### Usage statistics

Whoever runs the app can [count how it is used](analytics.md). Only then does **Your Profile** have **Usage Statistics**, with **Count Me
on This Device**. Turn it off, and nothing you do on this device is counted any more. Turn it on, and you are somebody new.

It counts which pages are opened, and whether a planned dinner gets shopped for, cooked and rated. It never knows
[who you are or what you eat](analytics.md#what-is-never-counted).

## Notifications

<img src="images/notifications.jpg" width="260" alt="Notifications in Your Profile: this device is on, with buttons to send a test and to turn it off">

Your phone can tell you something while the app is closed:

- A week you asked for is planned or changed, or couldn't be.
- The [plan you wrote yourself](planning.md#enter-your-own-plan) is ready to check, or couldn't be read.
- Someone sent a week to the household for review.
- It is time to start dinner, to take meat out of the freezer, or to plan the next week, if you ask for [reminders](#reminders).
- For master admins: the [daily backup](backups.md#what-happens-from-then-on) keeps failing.

Tapping it opens the right page. In **Your Profile** (`/me`), tap **Turn On Notifications** and allow them. That counts for this phone
or computer only, so do the same on the others. **Send a Test** shows whether it works. Signing out turns them off for that device.

**It needs an address that starts with `https://`.** Browsers allow notifications only there, and on the computer that runs the app.
The address you use at home, `http://<computer-name>.local:18115`, isn't enough. [Remote access](../remote-access.md) gives you one
that is.

**On an iPhone or iPad** the app has to be on the Home Screen. Open the `https://` address in Safari, tap **Share**, then **Add to Home
Screen**. Open Palm & Pine from there, sign in, and turn notifications on.

A notification travels through the maker of your browser: Apple, Google, Mozilla or Microsoft. It is encrypted on the way, so they
can see that there is one, but not what it says.

### Reminders

<img src="images/reminders.jpg" width="260" alt="Reminders in Your Profile: start cooking for slow dinners, 30 minutes before, take meat out of the freezer the evening before at 7 PM, and plan next week on Saturday at 10 AM">

Under **Your Profile**, each person chooses their own. Every change is saved right away:

| Setting | What your phone tells you |
| --- | --- |
| **Start Cooking** | When to start, such as "Start the crockpot by 11:45 AM". For **Slow Dinners**, which take 2 hours or more, or for **Every Dinner** |
| **Remind Me** | How long before that it tells you: when it's time, or 15, 30 or 60 minutes before |
| **Take Meat Out of the Freezer** | The evening before, what tomorrow's dinner needs, such as "Take out the chicken thighs tonight". You choose the time |
| **Plan Next Week** | On the day and at the time that you choose, that the next week has no meals yet. Tapping it opens that week |

They come to every device where your notifications are on. The time to start is the household's **Dinner Time**, 6 PM until you change it
under **Household**, less the recipe's preparation and cooking time. A recipe that has neither gets no reminder to start:
[fill in its times](recipes.md#find-a-recipe), or type them in.

- You hear about the next week only if nobody has planned it, and not when you're [away](#family-members) for all of it.
- The others follow the plan. A dinner that you [move](planning.md#adjust-it) takes its reminders along.
- Nothing comes for leftovers, for a day you eat out, or for a dinner on one of your [away days](#family-members).
- A reminder to start never comes between 10 PM and 7 AM. When something has to start that early, you hear about it at 9 PM the evening before.
- The app doesn't know whether the meat really is frozen. It reminds you of all meat and fish in the recipe, except cured and smoked.
- The computer that runs Palm & Pine has to be on. If it was off when a reminder was due, it comes late, as long as it is still of use.

## Master admin

<img src="images/master-admin.jpg" width="260" alt="Master Admin with the list of households, the people who can sign in, and the log">

Administrators also see **Master Admin** (`/admin`) in the account menu. It has:

- The [households](#add-and-manage-households) in this copy of the app, [everybody who can sign in](#change-somebodys-profile), and
  the [log](#the-log).
- The list of appliances every household can choose from.
- **Forgotten Password**, to help someone who [can't sign in](#if-you-forgot-your-password).
- [Backups](backups.md) of everything in the app.
- Clean-up for recipes without a picture. Recipes that someone added or edited in the app are kept. **Force Delete, Including Their
  Plans** also deletes the plans that use the removed recipes, and can't be undone.

The first account is the only master admin. The app has no way to make a second one.

### Add and manage households

<img src="images/add-household.jpg" width="260" alt="Add a Household, with a name for the household and for the first person in it"> <img src="images/manage-household.jpg" width="260" alt="Manage Household for The Example Family: its name, Robin with the email they sign in with, and the buttons Edit Robin's Profile and Sign In as Robin">

1. Under **Households**, tap **Add Household**. Type its name and the name of the first person in it.
2. Send the link to that person only. It works like any [invitation](#let-someone-sign-in): once, for 7 days, and it is shown only
   now.
3. When they have joined, they can invite the others themselves.

The household starts without recipes. It sees nothing of the others, and they see nothing of it.

Tap a household to open **Manage Household** (`/admin/households`). There you can:

- Change its name with **Rename**.
- Add a member, invite one to sign in, make a new link, or cancel an invitation.
- Remove a member. Unlike a member of the household, you can also remove the last person who can sign in. Then invite somebody else.
- Take it out of use.

**Take Out of Use** closes a household without deleting anything. From then on nobody can open it. Its kitchen link, calendars,
invitations and [Claude Desktop keys](claude-desktop.md#who-can-use-it) stop working, and it gets no reminders and no plans. Somebody
who is in no other household reads **Out of Use** when they open the app. With **Put Back in Use** everything works again as before.

There is no button that deletes a household for good.

### Change somebody's profile

<img src="images/people.jpg" width="260" alt="People in Master Admin: everybody who can sign in, with their photo or initials, their email and their household"> <img src="images/edit-profile.jpg" width="260" alt="Edit Profile for Robin Example: the photo with Remove Photo, the household, and the name and email they sign in with">

**People** lists everybody who can sign in, also those in no household and other master admins. Tap somebody to open **Edit Profile**
(`/admin/people`). In **Manage Household**, the link under their name, such as **Edit Robin’s Profile**, opens the same page.

It is the form they have under [Your Profile](#your-profile), and you can change what they can:

- **Their photo.** Tap it to choose one, or tap **Remove Photo**. Both are saved right away.
- **Their name and email.** They sign in with the email. If you change it, tell them, because the app doesn't. Their password stays
  the same, and within an hour they have to sign in again with the new email.
- **What they eat and drink, and their [reminders](#reminders).** These are kept in each household. For somebody who is in more than
  one, choose the **Household** first. Somebody in no household doesn't have them.

They see the change when they next open the app or come back to it.

Some things stay theirs alone: their password, notifications, and where they [come for dinner](#a-guest-who-has-palm--pine-too). For a
forgotten password, [make a link](#if-you-forgot-your-password).

### Sign in as somebody

<img src="images/sign-in-as.jpg" width="260" alt="Sign In as Robin? with what you can do as them, how long it lasts and what is logged"> <img src="images/signed-in-as.jpg" width="260" alt="Robin's week with a bar at the top: Signed In as Robin Example, until when, and the button Back to My Account">

When somebody needs help, you can use the app as they do. In **Manage Household**, tap **Sign In as** under their name, and confirm. You
don't need their password, and they aren't told.

- **You always see whose account it is.** The bar stays at the top of every page. **Back to My Account** takes you back.
- **It ends by itself after an hour.** Then the page shows nothing more of theirs. What you saved until then is kept.
- **It counts for this tab only.** Other tabs and your other devices stay in your own account.

You see and change what they can, except for what is theirs alone. The app refuses these, and logs that you tried:

- Changing their password, their email or another way to sign in.
- Making or turning off a Claude Desktop key, or seeing the kitchen link.
- Making links for guests or invitations, or joining a household. You can invite people from **Manage Household** instead.
- Their notifications, and where [their profile](#a-guest-who-has-palm--pine-too) is used.
- Placing an order.
- Everything in **Master Admin**, so also signing in as a third person.

Nobody can sign in as a master admin.

### The log

<img src="images/log.jpg" width="260" alt="The log: each entry says when, by whom, as whom, in which household and what was changed">

**Open the Log** (`/admin/log`) shows what master admins did, the newest first:

- When somebody signed in as another person, as whom, and when they went back.
- Everything they changed meanwhile, and what was refused. **By** is the real person, and **As** is the account they used.
- What they changed in **Master Admin**, such as households, members, profiles, links and backups. For a profile, **Account** is whose it
  is.
- Who joined a household with a master admin's link, and who chose a new password with one.

**Show What Changed** has the values before and after. Passwords, keys, links and photos are never in it: it says only that they
changed. Type a person, a household or a change in the search field to find it.

Nobody can change or delete the log in the app, and the database refuses it too. A [restore](backups.md#restore-one) keeps it. Whoever
runs the server has the database itself, and can get around that.

It isn't a record of everybody: what people do in their own household, in their own account, isn't logged. What a master admin only
looks at as somebody else isn't listed either, just that they were signed in as them.
