# Troubleshooting

## Starting the app

| What you see | What to do |
| --- | --- |
| `postgres` and `cache` don't start | Start Docker, then run the app again |
| `web` stops with an error about Node or a missing binding | Vite needs Node 20.19 or newer. Check `node --version` in the same terminal |
| `web` says the port is in use | Another copy is running. Stop it, or start this one with `WEB_PORT=18116` |
| `web` finds "another Vite dev process" | A copy from the same folder is running. Stop it, or start the second one [from another checkout](aspire-tour.md#run-a-second-copy) |
| `apiservice` goes from **Running** to **Finished** | A database migration failed. Read its console log in the [dashboard](aspire-tour.md#the-dashboard) |
| `tunnel` failed to start | Install its tool and sign in: [dev tunnel](../remote-access.md#option-c--dev-tunnel-quickest-for-trying-it-out). At home the app works without it |
| `NETSDK1045`: the current .NET SDK does not support targeting .NET 11.0 | Install the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0), then run the app again |
| The dashboard says **Missing command** about `claude` | Everything but AI planning works. For that too, install it with the link next to the message, sign in to it once, and start the app again |
| `umami` says it has another password than `umami-password` | Somebody changed it in Umami. Give the parameter the same one, then restart `umami` |
| [Umami](analytics.md) shows nothing | At the top left, choose **Pretend visitors** or **Palm & Pine**, and at the top right a longer time than **Last 24 hours**. A browser that asks not to be followed is never counted |
| `aspire run` warns about the Docker version | It is a warning. Update Docker Desktop when convenient |

## Using the app

| What you see | What to do |
| --- | --- |
| "Invalid email or password" on a new copy | Sign in as `admin@home.local` with the [password from the dashboard](getting-started.md#sign-in). It works until you change the email or password in the app |
| "Too many wrong passwords from your network" | Wait five minutes. Until then the right one doesn't work there either. [Why](household.md#after-too-many-wrong-passwords), and what to do if you [forgot yours](household.md#if-you-forgot-your-password) |
| "Could not reach the server" when signing in | Check that `apiservice` is healthy in the dashboard, then reload the page |
| "Couldn't Load Your Account" | You are still signed in. The connection dropped, or the server was restarting. Tap **Try Again** |
| A page says "No Connection" | Nothing is lost: the app couldn't ask what there is. Tap **Try Again**. If it stays, check that the computer that runs the app is on, and that this phone can reach it |
| The sign-in page appears although you didn't sign out | Your sign-in could not be renewed, usually because you hadn't opened the app for two weeks. [Sign in again](getting-started.md#sign-in). Nothing is lost, and your household is still chosen |
| "You're Not in a Household" | That account isn't a member of any household, or was removed from it. Ask a member to [invite you](household.md#let-someone-sign-in), or tap **Sign Out** and use the account that is |
| "Out of Use" instead of your week | A master admin closed your household. Nothing is deleted. Ask them to [put it back in use](household.md#add-and-manage-households) |
| "Invalid email or password" for what worked until now | After five wrong passwords [nobody can sign in](household.md#after-too-many-wrong-passwords) for five minutes. Or a master admin [changed your email](household.md#change-somebodys-profile): ask them which one it is now |
| "No Longer Signed In" while you help somebody | [Signing in as somebody](household.md#sign-in-as-somebody) ends after an hour. What you saved is kept. Tap **Back to My Account**, and sign in as them again |
| "Only … can do this, not somebody who is signed in as them" | Some things are [theirs alone](household.md#sign-in-as-somebody), such as their password. Ask them to do it |
| "This invitation no longer works" | It was used, cancelled or replaced, or is more than 7 days old. Ask for [a new link](household.md#let-someone-sign-in) |
| An invitation or a guest's link doesn't open on the other person's phone | A link with `.local` in it only opens on your home Wi-Fi. [Tell the app its address away from home](../remote-access.md#tell-the-app-its-address), then make a new link |
| A link still starts with `.local` after you set `remote-address` | Restart the app. The address has to be `https`, and [only the copy on the usual port uses it](../remote-access.md#tell-the-app-its-address) |
| Planning ends without a plan | Run `claude` in a terminal on the computer running the app and check that it is signed in. On a server that is [one longer command](server.md#sign-in-to-claude). If it is, the [trace of the failed plan](aspire-tour.md#our-own-steps-in-a-trace) gives the reason |
| [Your own plan](planning.md#enter-your-own-plan) can't be read | The same check as for planning. What you wrote is still there, so tap **Read My Plan** again. The reason is in the trace, under [**claude reads the plan**](aspire-tour.md#our-own-steps-in-a-trace) |
| **Replace This Week** can't be tapped | The line above it names the meals that are still open. Tap **Choose** or **Change** on them, or remove them |
| "Claude couldn’t suggest drinks just now" | The same check as for planning: run `claude` in a terminal on that computer and see that it is signed in. Then tap **Try Again**. The request's trace has the reason, under [**claude pairs a drink**](aspire-tour.md#our-own-steps-in-a-trace) |
| [Pair a Drink](recipes.md#pair-a-drink) suggests no wine, beer or cocktails | Nobody at that table has **21+** ticked. Tick it for the adults under [**Family Members**](household.md#family-members), or on a [guest's](household.md#guests) card. Each person can tick their own in [**Your Profile**](household.md#your-profile) |
| A drink says you need something that you have | Add it to your [home bar](household.md#home-bar) under the name the drink uses. The app goes by that list only |
| A recipe site "didn't let Palm & Pine read that page" | The site refuses automated readers. Tap **Type It In**. The [link is kept](recipes.md#add-a-recipe) with the recipe |
| "This file could not be read as a photo" | This browser doesn't know that kind of file, such as an iPhone's HEIC file on a computer. [Add the photo](recipes.md#use-your-own-photo) on the iPhone itself, or save it as a JPEG first |
| A swapped meal's ingredients aren't on the grocery list | Look at the dates above the list: it may be another week's. The list of a week that is over only changes when you tap **Refresh** |
| An item you added by voice is not on the grocery list | It is on [one week's list](groceries.md#by-voice-or-camera) at a time. Look at the first week still to come |
| An ingredient isn't on the grocery list | Somebody may have removed it. Look under **Removed** at the end of the list, and tap [**Put Back**](groceries.md#take-something-off-the-list) |
| An item you added by voice comes back after you bought it | Check it off in **Groceries** or **Order** |
| Groceries has no **I'll get it** buttons | Only one person in the household can sign in. [Invite the other one](household.md#let-someone-sign-in) |
| Groceries says **No connection** | Go on shopping. What you check off is kept on the phone, and [sent](groceries.md#without-reception) when it can reach the app again |
| The app doesn't open in the store | At home it works over your Wi-Fi. Elsewhere it needs [remote access](../remote-access.md). Once you have opened it at that address, it also opens [without reception](groceries.md#without-reception) |
| There is no **Turn On Notifications** button | The page says what is missing, such as an [`https://` address](household.md#notifications) |
| Notifications stopped coming | Open **Your Profile** on that device. If it says they are off, turn them on again. If not, **Send a Test** gives the reason |
| A dinner reminder didn't come | The recipe needs a preparation or cooking time, notifications have to be on, and the computer that runs the app too. The time counts back from the household's [dinner time](household.md#reminders) |
| A reminder to plan the next week didn't come | That week has meals already, even if only one. Otherwise, the same as for a dinner reminder: notifications and the computer have to be on |
| Reminders come hours too early or too late | The app follows its computer's clock. If that is in another time zone, set `Kitchen:TimeZone`, such as `America/Chicago` |
| A dev tunnel's address doesn't let you in | Sign in there with the Microsoft or GitHub account that owns the tunnel. Your Palm & Pine sign-in comes after that |
| A voice or camera shortcut stopped adding items | It has to [sign in first](../apple-shortcut.md#first-in-both-shortcuts-sign-in), with your current password |
| The phone can't open `http://<computer-name>.local:18115` | Use the same Wi-Fi as the computer, and allow Node through its firewall |
| Claude says it can't send the photo you gave it | In a chat, Claude often can't pass a photo on to a tool. Add it in the [recipe's form](recipes.md#use-your-own-photo), or ask a [Claude with a command line](claude-desktop.md#a-photo-for-a-recipe) |
| Claude Desktop can't reach Palm & Pine | Check that the app is running. If it is, your key was replaced or turned off: [connect it again](claude-desktop.md#connect-it) |
| **Master Admin** has a red line under **Backblaze B2** | The last backup didn't arrive, and the line says why. After changing a [`b2-` value](backups.md#every-day-to-backblaze-b2), restart `apiservice` |
| "This backup was made by a newer version" | [Update](backups.md#restore-one) this copy of the app, then restore it |
| Nobody can sign in after a restore | Accounts are the ones [from the day of the backup](backups.md#restore-one). Use the email and password you had then |
| A pinned kitchen page or calendar stopped working | The kitchen link was replaced or turned off. [Get the new one](kitchen-display.md) |

## Running the tests

| What you see | What to do |
| --- | --- |
| "'web' did not become healthy" | Put Node 20.19 or newer first on `PATH`. If another test run was going in the same folder, let it finish and run again |
| Chrome can't be found | Install Google Chrome. The tests use it instead of downloading a browser |
| `dotnet test` doesn't accept the project | Name it with `--project tests/MealPlanner.Tests` |
| A merge is refused because of the user guide | Ask Claude to use the `user-guide` skill, then merge again |
