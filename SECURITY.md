# Security

## Report a problem

Please don't open a public issue. Use **Report a vulnerability** on this repo's **Security** tab, which only the maintainer
can read. Only the latest version on `main` gets fixes.

## What the app is made for

One household or a few, on a computer at home. `aspire run` starts it in development mode, and everyone on the home network can
open the sign-in page. Before you give it a public address, know that:

- Anyone who can open the app can create an account. It opens no household until a member
  [invites](docs/user-guide/household.md#let-someone-sign-in) that person.
- After five wrong passwords, an account can't sign in for five minutes. There is no other limit on sign-in attempts.
- A master admin can make a link to choose a new password for any account, and so can whoever opens the Aspire dashboard.
- The web app runs on Vite's development server.

The [dev tunnel](docs/remote-access.md#option-c--dev-tunnel-quickest-for-trying-it-out) is a way around this: only the account that
owns it can reach the app at all.

A [backup](docs/user-guide/backups.md) holds every household and every account. Only an administrator can make, download or restore one.
Keep the files private, and make the Backblaze bucket private.

A new database has one account, `admin@home.local`. Aspire makes up its password on your computer, and it is nowhere in this
repo.
