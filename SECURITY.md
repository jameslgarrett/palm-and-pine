# Security

## Report a problem

Please don't open a public issue. Use **Report a vulnerability** on this repo's **Security** tab, which only the maintainer
can read. Only the latest version on `main` gets fixes.

## What the app is made for

One household or a few, on a computer at home. `aspire run` starts it in development mode, and everyone on the home network can
open the sign-in page. Before you give it a public address, know that:

- Only someone with an [invitation](docs/user-guide/household.md#let-someone-sign-in) that still works can create an account.
- After five wrong passwords, an account can't sign in for five minutes. After ten from one address (or one home's IPv6 block), nobody
  can sign in from there until five minutes after the first of them. Right passwords don't count. Someone who knows an email address
  can keep that account from signing in this way, but not end a sign-in it already has.
- A new password needs at least 8 characters. One that was chosen before that rule keeps working. There is no second step.
- Claude reads web pages and what guests typed while it plans. It can only search and read the web, and it gets none of the app's
  settings, such as the database's password. It does run as the same user as the API.
- A master admin can make a link to choose a new password for any account, and so can whoever opens the Aspire dashboard.
- A master admin can [change anybody's profile](docs/user-guide/household.md#change-somebodys-profile), also the email they sign in with.
- A master admin can also [use the app as somebody else](docs/user-guide/household.md#sign-in-as-somebody), except another master admin, for
  up to an hour. A log says who it really was and what they changed. The app can't change or delete that log, but whoever can get into the
  database can.
- `aspire run` starts the web app on Vite's development server. The images that `aspire do build` makes for a server don't have
  it: the API hands out the built pages, and only its own web server (Caddy, for example) can reach the app.

The [dev tunnel](docs/remote-access.md#option-c--dev-tunnel-quickest-for-trying-it-out) is a way around this: only the account that
owns it can reach the app at all.

A [backup](docs/user-guide/backups.md) holds every household and every account. Only an administrator can make, download or restore one.
Keep the files private, and make the Backblaze bucket private.

A new database has one account, `admin@home.local`. Aspire makes up its password on your computer, and it is nowhere in this
repo.
