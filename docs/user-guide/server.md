# On a server

At home, `aspire run` starts everything on your own computer. That computer has to be on whenever somebody wants to see the plan.
A small server on the internet is always on, and has an `https` address that works from anywhere.

It runs the same app. Aspire writes a Docker Compose file from the [AppHost](aspire-tour.md) that `aspire run` starts, and builds
an image for each service. So there is no second description of the app that could be out of date.

## What you need

- **A server** with Docker, its compose plugin and about 2 GB of free memory. Its user must be able to run `sudo` without a password.
- **An address,** such as `dinner.example.com`, whose DNS record leads to the server. Pinned pages, calendars and Claude Desktop
  remember it, so choose one you can keep.
- **Caddy** on the server, in a Docker network called `edge`. It gets the `https` certificate and is the only way in.
  [deploy/server.caddy](../../deploy/server.caddy) is the part for this app.

## Put it there

On your own computer, with Docker running:

```bash
deploy/send.sh user@host https://dinner.example.com America/New_York
```

The time zone is the kitchen's. A server's clock usually runs on UTC, where a summer dinner in New York can already be on the next day.

The script builds the images, sends them over ssh, and starts them. The server makes its own passwords the first time and keeps them in
`/opt/apps/palm-and-pine/.env`, which only that user can read. The one for `admin@home.local` is `STARTER_PASSWORD` in that file.
Change it in the app after you sign in, under **Your Profile**.

For an update, the server is enough:

```bash
deploy/send.sh user@host
```

The version before stays on the server. If a new one doesn't start, the script shows its log and says how to go back. A new version
can change the tables of the database, and going back doesn't undo that. So [download a backup](backups.md#download-one) before an update.

## Sign in to Claude

Planning a week runs the `claude` command, on the server too. Sign in to it once, on the server:

```bash
sudo docker exec -it palm-and-pine-app claude
```

Follow what it says, then leave with `/exit`. The sign-in stays in a Docker volume and survives updates. The app never sees it, and it
is in no backup. Without it everything works except planning and drink suggestions.

Claude reads web pages while it plans, so it gets none of the app's settings, such as the database's password. A list in
[ClaudeCli.cs](../../src/MealPlanner.ApiService/Planning/ClaudeCli.cs) says what it does get.

## Bring your plans along

1. At home, [download a backup](backups.md#download-one).
2. On the server, sign in as `admin@home.local` and [restore it](backups.md#restore-one).
3. Sign in again, now with the email and password from home.
4. Turn off the app at home, so that nobody changes two different plans.

Pages pinned on a home display, calendars and Claude Desktop still have the old address. Set each of them up again.

## What is different there

- **An address in a link is always the server's.** Guests and people you invite can open theirs from anywhere.
- **There is no Aspire dashboard.** To see what a service says, run `sudo docker compose logs apiservice` in `/opt/apps/palm-and-pine`.
- **If you forget the master admin's password,** there is no **Reset a Password** command, and nobody else can
  [make a link](household.md#if-you-forgot-your-password) for you. So keep it in a password manager.
- **[Counting how people use the app](analytics.md) and the [dev tunnel](../remote-access.md) aren't part of it,** even if they are on at home.
- **A PDF prints an empty box** for an emoji or a Chinese, Japanese or Korean character. At home your computer's own fonts have those.

## How Aspire does it

`AddDockerComposeEnvironment` in [ServerExtensions.cs](../../src/MealPlanner.AppHost/ServerExtensions.cs) makes the model something that
can be published. `aspire publish` then writes the Compose file and the list of settings, and `aspire do build` makes the images. During
`aspire run` nothing of it is used. To look at the file without a server:

```bash
aspire publish --apphost src/MealPlanner.AppHost --output-path tmp/server
```

Four things are different from what `aspire run` starts:

- **The web app has no server of its own.** `PublishWithContainerFiles` builds the pages and puts them into the image of `apiservice`,
  which hands them out next to its API ([BuiltWebApp.cs](../../src/MealPlanner.ApiService/BuiltWebApp.cs)).
- **The `claude` command comes along.** `ClaudeCommand` is a resource that is only there to be copied from, in the same way
  ([ClaudeCommand.cs](../../src/MealPlanner.AppHost/ClaudeCommand.cs)). Its version is fixed there. The command isn't ours to pass on, so
  don't put the finished image in a public registry.
- **The API knows where a request really comes from.** Everything reaches it through Caddy, so everybody would seem to be at one
  address, and [ten wrong passwords](household.md#after-too-many-wrong-passwords) by one person would keep everyone out. Caddy says whom a
  request is for. For a .NET project that is published, Aspire sets `ASPNETCORE_FORWARDEDHEADERS_ENABLED`, and then the API believes it.
- **Each service gets a limit, a check and a restart** through `PublishAsDockerComposeService`. A server often runs other apps too, and
  one of them mustn't take all the memory. The volume of `postgres` has a fixed name there: at home the name depends on the folder of the
  checkout, and an update from another folder would have started with an empty database.
