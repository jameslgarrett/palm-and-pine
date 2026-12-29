# A tour of the AppHost and dashboard

This app needs a database, a cache, two .NET services and a React web app. Without Aspire that is a README full of
commands, connection strings and ports. With Aspire it is one short C# file,
[`AppHost.cs`](../../src/MealPlanner.AppHost/AppHost.cs), and one command.

```bash
aspire run --apphost src/MealPlanner.AppHost
```

| Resource | What it is |
| --- | --- |
| `postgres`, `mealplannerdb` | PostgreSQL in a container, and the app's database inside it |
| `cache` | Redis in a container. Holds the "Claude is planning" lock and its progress, so a page reload doesn't lose it, and passes on [changes to the grocery list](#one-cache-two-jobs) |
| `starter-password` | A parameter, listed under **Parameters**: the [first account's password](#a-password-nobody-has-to-think-of) |
| `b2-endpoint`, `b2-bucket`, `b2-key-id`, `b2-application-key` | Optional parameters for a [backup every day](#settings-that-may-stay-empty) |
| `remote-address` | An optional parameter: the app's [address away from home](#settings-that-may-stay-empty), which a link you send starts with |
| `apiservice` | The ASP.NET Core API behind the web app, including planning and PDFs |
| `mcp` | The MCP server [Claude Desktop](claude-desktop.md) talks to |
| `web` | The React app, served by Vite. [On a server](#the-same-model-on-a-server) `apiservice` hands out its pages |
| `umami`, `umamidb`, `umami-password` | Optional: [how people use the app](analytics.md), as funnels. Umami in a container, its own database on the same server, and its password |
| `flagd` | Optional, together with Umami: which visitors see [which of two versions](analytics.md#two-versions) |
| `tunnel` | Optional: [a way in from outside](#a-way-in-from-outside), for a phone in the store |

## The AppHost, line by line

### Containers without Docker commands

```csharp
var postgres = builder.AddPostgres("postgres")
    .WithDataVolume();

var mealPlannerDb = postgres.AddDatabase("mealplannerdb");
var cache = builder.AddRedis("cache");
```

Aspire downloads the images, picks free ports and makes up a password. `WithDataVolume` keeps your plans between runs. The
volume's name includes a code for this folder, so a second checkout gets its own database. On a server the name is fixed.

### A password nobody has to think of

```csharp
var starterPassword = builder.AddParameter("starter-password",
        new GenerateParameterDefault { MinLength = 16, MinLower = 1, MinUpper = 1, MinNumeric = 1, MinSpecial = 1 }, secret: true, persist: true)
    .WithDescription("Signs in admin@home.local on a new database. …");
```

Somebody has to be able to sign in to a new database. A password in the README would open every copy of the app, so Aspire makes
one up, the way it does for PostgreSQL:

- **`GenerateParameterDefault`** describes a password that ASP.NET Core Identity accepts.
- **`persist`** saves it with this computer's user secrets, outside the repo, so it is the same after a restart.
- **`secret`** hides it in the dashboard until you ask to see it.

The API gets it with `.WithEnvironment("Starter__Password", starterPassword)`, and uses it only while there are no households yet.

### Settings that may stay empty

```csharp
var bucket = builder.AddParameter("b2-bucket").AsOptional()
    .WithDescription("Daily backups: the name of your private Backblaze B2 bucket.");
var applicationKey = builder.AddParameter("b2-application-key", secret: true).AsOptional()
    .WithDescription("Daily backups: the applicationKey that Backblaze showed once, when you made the key.");
apiService.WithEnvironment("Backblaze__Bucket", bucket);
```

The [daily backup](backups.md#every-day-to-backblaze-b2) needs an account of your own at Backblaze, and most people who try the app
don't have one. Aspire asks for a normal parameter without a value before it starts anything that uses it. With **`AsOptional`**
it doesn't ask, and the API starts without that setting.

You enter the values in the dashboard, where **`WithDescription`** explains each one. **Save to user secrets** keeps them outside the
repo. The API reads them when it starts, so restart it after a change.

All folders with this code on your computer share those secrets. That is why the AppHost only adds these parameters to the copy
on the usual port. A second copy would put its try-outs among your real backups.

One more setting may stay empty, the app's [address away from home](../remote-access.md#tell-the-app-its-address):

```csharp
if (webPort == usualWebPort || builder.Configuration["REMOTE_ADDRESS"] == "true")
    apiService.WithEnvironment("RemoteAccess__Address", builder.AddParameter("remote-address").AsOptional()
        .WithDescription("The app's address away from home, such as https://dinner.example.com. Links for a guest, for someone you invite to sign in and for a forgotten password start with it. It has to be https."));
```

Aspire can't work this one out. The address comes from Cloudflare or Caddy, which the AppHost doesn't start. And the app can't
either while you have it open at home, so [a link you send](household.md#where-a-link-starts) would only open there. With the
parameter, the API puts the address at the start of such a link. Without it, everything works as before.

It is no secret, because it is the start of every link you send. And a second copy doesn't get it: that copy isn't behind the
address, so its links would lead to the family's app, which doesn't know them. `REMOTE_ADDRESS=true` is for
[the tests](aspire-testing.md#safe-by-design), which run on another port and bring an example address.

### Services that find each other

```csharp
var apiService = builder.AddDotnetProject("apiservice", "../MealPlanner.ApiService/MealPlanner.ApiService.csproj")
    .WithReference(mealPlannerDb)
    .WaitFor(mealPlannerDb)
    .WithReference(cache)
    .WaitFor(cache)
    .WithHttpHealthCheck("/health");
```

- **`WithReference`** hands the service its connection string. The API only asks for `"mealplannerdb"` by name, so nobody has
  to write one, share one or keep one secret.
- **`WaitFor`** holds the service back until what it needs is healthy. The database accepts connections before the API starts
  its migrations.
- **`WithHttpHealthCheck`** decides when the API itself counts as ready. It only answers `/health` once migrations and sample
  data are done, so nothing that waits for it can arrive too early.

The API also gets a reference to the MCP server, for its address alone:

```csharp
apiService.WithReference(mcp);
```

Household settings puts that address in the [settings for Claude Desktop](claude-desktop.md#connect-it). Aspire hands it
over as `services:mcp:http:0`, so it is right in every copy of the app, also in the tests, where each port is another one.

`AddDotnetProject` is Aspire 17's way to add a .NET project by its path. It replaced `AddProject<T>`.

### A program the app needs

```csharp
apiService.WithRequiredCommand("claude", helpLink: "https://code.claude.com/docs/en/setup");
```

Planning runs the `claude` command, which Aspire can't download like a container. So Aspire looks for it at every start. If it
isn't there, the dashboard says **Missing command** above the resources, with a link to install it. The app starts anyway, as
only planning needs it. Aspire doesn't check whether you are signed in to `claude`. A failed plan's [trace](#our-own-steps-in-a-trace)
shows that.

### One cache, two jobs

The API connects to Redis with one line, again only by name:

```csharp
builder.AddRedisDistributedCache("cache");
```

That gives us a cache, and also the connection behind it. When [two people shop together](groceries.md#shop-together), Redis
tells every open grocery list that something changed.
[`ShoppingListUpdates.cs`](../../src/MealPlanner.ApiService/Shopping/ShoppingListUpdates.cs) needs little more than this:

```csharp
redis.GetSubscriber().Publish(Channel(planId), RedisValue.EmptyString, CommandFlags.FireAndForget);
```

The API then sends the new list to each phone as a server-sent event, over a request that stays open. It also looks at the
list every 15 seconds by itself. You can see why in the dashboard: stop `cache` while two phones have the list open, and a
change still arrives, only later.

### A web app is a resource too

```csharp
builder.AddJavaScriptApp("web", "../MealPlanner.Web", "dev")
    .WithReference(apiService)
    .WaitFor(apiService)
    .WithHttpEndpoint(port: webPort, targetPort: webPort, env: "PORT", isProxied: false)
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/");
```

Aspire runs `npm install` first (the `web-installer` you see in the dashboard), then `npm run dev`. The same
`WithReference` works across languages: it sets environment variables, and
[`vite.config.ts`](../../src/MealPlanner.Web/vite.config.ts) reads the API's address from them.

The containers' ports are Aspire's to choose. This one is fixed, because phones, calendars and kitchen screens remember the
address. The .NET services keep the ports in their `launchSettings.json`, which Claude Desktop counts on.
`isProxied: false` lets Vite listen on the home network itself, as Aspire's own proxy only listens on this computer.

### A way in from outside

```csharp
if (webPort == usualWebPort && builder.Configuration["DEV_TUNNEL"] is { Length: > 0 } tunnelName)
    builder.AddDevTunnel("tunnel", tunnelName)
        .WithReference(web)
        .WaitFor(web);
```

A [dev tunnel](https://aspire.dev/integrations/devtools/dev-tunnels/) gives the web app an `https` address that works
anywhere, for instance to [shop together](groceries.md#shop-together). Only the account that owns it can open it. Without
Aspire it takes a second terminal and a command to remember. Here it starts and stops with the app, has its own logs, and the
dashboard shows its address next to `tunnel-web-http`.

- **`WithReference`** says what the tunnel leads to: here the web app and nothing else.
- **`WaitFor`** keeps it closed until the web app answers.
- **`DEV_TUNNEL`** is its name, which you [save once](../remote-access.md#option-c--dev-tunnel-quickest-for-trying-it-out) with
  `aspire secret set`. Aspire keeps such settings outside the repo. Without it, the app has no tunnel.
- **The port check** is there because a tunnel has one host at a time. A second copy would cut off whoever uses the first.

If the tunnel can't start, for example because its tool isn't installed, the rest of the app runs as usual.

### The same model on a server

```csharp
builder.AddDockerComposeEnvironment("server")
```

With this line Aspire can write a Docker Compose file of everything above, for a server that is always on. `aspire run` starts nothing
more because of it, and the dashboard doesn't show it. What only a server needs is next to the resource it is about:

```csharp
var cache = builder.AddRedis("cache")
    .PublishAsDockerComposeService((_, service) => service.WithMemory("64M") …);
```

`builder.ExecutionContext.IsPublishMode` says which of the two is happening. A server gets one more parameter, `time-zone`, because its
clock is usually set to UTC. [On a server](server.md#how-aspire-does-it) has the rest, with the script that sends it there.

### Commands of our own

```csharp
apiService.WithPasswordLinkCommand(mealPlannerDb, webPort);
```

Only a master admin can help someone who [forgot their password](household.md#if-you-forgot-your-password). When they forgot
their own, nobody can sign in to help them. Whoever runs the app can, with **Reset a Password** in the **⋯** menu of
`apiservice`, or in a terminal:

```bash
aspire resource apiservice password-link --email admin@home.local --apphost src/MealPlanner.AppHost
```

[`PasswordLinkCommand.cs`](../../src/MealPlanner.AppHost/PasswordLinkCommand.cs) is one call to Aspire's `WithCommand`. From that,
Aspire makes the menu item, a dialog that asks for the **`Arguments`**, and the command for the terminal. The dashboard shows the
link at once, because the result says **`displayImmediately`**. The command needs no way in through the API: Aspire knows the
database's address, and the command saves the link there.

The second one is for trying things out:

```csharp
if (builder.Configuration["SEED_COMMAND"] == "true")
    apiService.WithSeedCommand(mealPlannerDb);
```

To try something out, you often need a household in a certain state first. This adds **Seed a Scenario** to the **⋯** menu of
`apiservice`. It makes a new household with a week of its own and a person who can sign in, and changes nothing that is
already there.

![The dialog of the seed command, with what each scenario makes and when to use it](images/dashboard-seed.jpg)

[`SeedCommand.cs`](../../src/MealPlanner.AppHost/SeedCommand.cs) uses `WithCommand` too, and [the tests](aspire-testing.md) run it:

- **`Arguments`** lists the scenarios to choose from, with what each one makes and when to use it. Aspire refuses any other name
  before our code runs.
- **`UpdateState`** keeps the command switched off until the API is healthy, because the API makes the tables.
- **`CommandResults.Success`** hands back the new sign-in as JSON.

It is off unless you ask for it, so your family's copy doesn't have it. [Ready-made households for tests](seeding.md) shows how to
use it, and how to add a scenario.

### A tool from somebody else

```csharp
if (builder.Configuration["ANALYTICS"] == "true")
```

Behind this line is a whole second product: [Umami](https://umami.is), which shows how people use the app. Aspire has no integration for
it, but the [Community Toolkit](https://github.com/CommunityToolkit/Aspire) has one, so it takes a NuGet package and `AddUmami`. It shares the
PostgreSQL server, sets itself up when it is healthy, and has three commands of its own. [Counting how people use the app](analytics.md)
explains it from the beginning, for people who have never drawn a funnel.

### Shared defaults

Both services call `AddServiceDefaults()` from
[`MealPlanner.ServiceDefaults`](../../src/MealPlanner.ServiceDefaults/Extensions.cs). That one line gives them health checks,
retries for outgoing requests, service discovery, and the logs, traces and metrics you see below.

## The dashboard

`aspire run` prints a link that signs you in. Its address here is https://localhost:18110.

### Is everything running?

![The dashboard's resource list, with every resource running](images/dashboard-resources.jpg)

Each resource has its state, its addresses and a button to stop or start it. **⋯** has the rest, such as **Restart**. To read
what a resource prints, select it and open **Console logs**.

### How does it fit together?

![The resource graph: web points to apiservice, which points to the database, the cache and the MCP server](images/dashboard-graph.jpg)

**Overview** opens with a summary: recent errors, live requests and the slowest addresses. The buttons at its top right switch
to the graph and back. The graph is drawn from the AppHost, so it is an architecture diagram that can't go out of date.

### What went wrong?

A red number next to a resource counts its new errors. Click it to see only those. No number means nothing new went wrong.

**Structured logs** has every line, not only the errors, and you can search it. These are the database commands of `apiservice`:

![Structured logs of apiservice, filtered to the database commands it ran](images/dashboard-logs.jpg)

The link under **Trace** opens the request that a line belongs to.

### Why was that slow?

![A list of requests with the services each one touched and how long it took](images/dashboard-traces.jpg)

**Traces** lists every request with the resources it touched. Open one to see where the time went:

![One request, broken down into its database and cache calls](images/dashboard-trace.jpg)

This is the web app asking whether Claude is still planning. The API looks up the household in PostgreSQL, then reads the
progress from Redis. We wrote no code for this view.

#### Our own steps in a trace

Planning a week takes minutes, but its request is answered at once and the work goes on in the background. Aspire can't know
that the two belong together, so here a little code of ours helps:

![The trace of planning a week: the request, the planning, and Claude's part of it, with the database calls around it](images/dashboard-planning-trace.jpg)

The request is the short bar at the top. **plan a week** is all the work after it, and **claude picks the meals** is the part
spent waiting for Claude. After that, the meals are saved. (For this picture a [stand-in](aspire-testing.md#safe-by-design)
answered in a moment. The real Claude's bar is by far the longest.)

If planning fails, both steps get a red mark. Click one to read the reason, such as "Not logged in · Please
run /login" from `claude`. The app itself only says that planning didn't work, so look here.

A step takes one line, in [`GenerationService.cs`](../../src/MealPlanner.ApiService/Planning/GenerationService.cs):

```csharp
using var trace = PlanningTrace.Start(…, job.AskedBy);   // … is "plan a week", "change a week" or "read a week"
```

`AskedBy` is where the request was in its trace when it put the job in the queue. That is what ties the two together. The steps
themselves are .NET's own `Activity`. The [shared defaults](#shared-defaults) send them to the dashboard.

The last step is **send notifications**, when the one who asked has [turned them on](household.md#notifications). It says how many
devices there were, and gets a red mark when none of them could be reached.

[Pairing a drink](recipes.md#pair-a-drink) waits for Claude too, inside its request. Its trace has the step **claude pairs a
drink**, which shows how much of the wait was Claude's and, with a red mark, why it failed. [Your own plan](planning.md#enter-your-own-plan)
goes through the same queue as planning, so its trace looks like the one above: **read a week**, and in it **claude reads the plan**.

Leaving something out can help as much. While Claude works, the app saves a progress note every second or so, and each one is
three calls to Redis. They would bury the steps that matter, so we keep them out of the trace. The look for
[reminders](household.md#reminders) happens every minute, day and night. It leaves nothing here at all, neither in the
traces nor in the logs, until there is a reminder to send:

```csharp
using var _ = SuppressInstrumentationScope.Begin();
```

### How is it doing over time?

![A graph of how long requests to apiservice take](images/dashboard-metrics.jpg)

**Metrics** charts request times, database connections, memory and more. The dots are single requests, and clicking one opens
its trace.

The tall peak is not a slow answer. An open grocery list keeps [one request open](#one-cache-two-jobs) for its live updates,
and its time counts until the list is closed.

## The same from the command line

Everything in the dashboard is also available as a command, which is how the coding agents working on this repo look at the
app. Add `--apphost src/MealPlanner.AppHost` to each:

| Command | Shows |
| --- | --- |
| `aspire describe` | Resources, health and addresses |
| `aspire logs apiservice --follow` | Console output, live |
| `aspire otel traces --has-error` | Failed requests and plans |
| `aspire wait web` | Nothing, until `web` is healthy. Useful in scripts |

## Run a second copy

```bash
WEB_PORT=18116 aspire start --isolated --apphost src/MealPlanner.AppHost
```

`--isolated` gives this copy its own ports and secrets, and `WEB_PORT` moves the one port we fixed. Run it from another
checkout or a git worktree: two copies from the same folder would share a database.

Add `SEED_COMMAND=true` in front to be able to fill it with [ready-made households](seeding.md#try-one-by-hand).

Next: [testing, step by step](testing-walkthrough.md).
