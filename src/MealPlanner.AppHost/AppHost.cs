using MealPlanner.AppHost;

var builder = DistributedApplication.CreateBuilder(args);

// The web app's port says which copy this is: the one the family uses, or a second one that somebody tries something in.
const int usualWebPort = 18115;
var webPort = int.TryParse(builder.Configuration["WEB_PORT"], out var port) ? port : usualWebPort;

// `aspire run` starts everything below on this computer. `aspire publish` writes a Docker Compose file of it, for a server.
var onServer = builder.ExecutionContext.IsPublishMode;
builder.AddServer();

// Postgres (Aspire-managed container) with a persistent data volume. Here its name comes from this folder, so every checkout has
// data of its own. On a server it must stay the same, wherever the app was published from, or an update would start with nothing.
var postgres = builder.AddPostgres("postgres")
    .WithDataVolume(onServer ? "postgres-data" : null)
    .PublishAsDockerComposeService((_, service) => service.WithMemory("256M")
        .WithCheck("CMD-SHELL", "pg_isready --username postgres --host 127.0.0.1"));

var mealPlannerDb = postgres.AddDatabase("mealplannerdb");

// Redis — distributed cache backing the "generation in progress" lock (survives page refresh). It also passes on that
// somebody changed the grocery list, so everyone who is shopping sees it at once, whichever copy of the API serves them.
var cache = builder.AddRedis("cache")
    .PublishAsDockerComposeService((_, service) => service.WithMemory("64M")
        .WithCheck("CMD-SHELL", "redis-cli -a \"$$REDIS_PASSWORD\" --no-auth-warning ping | grep -q PONG"));

// The password of the first account, which a new database comes with. Aspire makes it up on the first start and keeps it with
// this computer's other secrets, so no copy of the app has a password that can be read in the repo.
var starterPassword = builder.AddParameter("starter-password",
        new GenerateParameterDefault { MinLength = 16, MinLower = 1, MinUpper = 1, MinNumeric = 1, MinSpecial = 1 }, secret: true, persist: true)
    .WithDescription("Signs in admin@home.local on a new database. Changing it here later changes nothing: do that in the app, under Your Profile.");

// Backend REST API (for the React PWA).
var apiService = builder.AddDotnetProject("apiservice", "../MealPlanner.ApiService/MealPlanner.ApiService.csproj")
    .WithReference(mealPlannerDb)
    .WaitFor(mealPlannerDb)
    .WithReference(cache)
    .WaitFor(cache)
    .WithEnvironment("Starter__Password", starterPassword)
    .WithRequiredCommand("claude", helpLink: "https://code.claude.com/docs/en/setup")   // for planning; without it Aspire only warns
    .WithHttpHealthCheck("/health")   // healthy = migrated, seeded and answering; the web app waits for this
    .PublishWithClaudeCommand().BuildForServer().WithSmallServerSettings()
    .PublishAsDockerComposeService((_, service) => service.WithMemory("1G").WithAliveCheck()   // claude runs in here while it plans
        .WaitsUntilHealthy("postgres", "cache").BehindWebServer(ServerExtensions.AppHostName)
        // What has to outlive an update: Claude's sign-in, and the keys that people's own sign-ins are sealed with.
        .AddVolume(new() { Name = "home", Type = "volume", Source = "home", Target = "/home/app" }));

// MCP server (tools + prompts served to Claude Desktop). Claude Desktop keeps its address, so the port is always the one in
// that project's launchSettings.json (5073).
var mcp = builder.AddDotnetProject("mcp", "../MealPlanner.Mcp/MealPlanner.Mcp.csproj")
    .WithReference(mealPlannerDb)
    .WaitFor(mealPlannerDb)
    .WithHttpHealthCheck("/health")
    .BuildForServer().WithSmallServerSettings()
    .PublishAsDockerComposeService((_, service) => service.WithMemory("256M").WithAliveCheck()
        .WaitsUntilHealthy("apiservice")   // which makes the tables
        .BehindWebServer(ServerExtensions.McpHostName));

apiService.WithReference(mcp);   // Household settings shows the MCP server's address to set up Claude Desktop with

// A backup every day in your own Backblaze B2 storage, once these have a value. All are optional: without them the app starts as
// usual, and Master Admin says what is missing. Aspire keeps them with this computer's other secrets, which every checkout reads.
// So only the family's copy gets them, or a second copy would put its try-outs among the family's backups.
if (onServer || webPort == usualWebPort || builder.Configuration["BACKBLAZE"] == "true")
{
    var endpoint = builder.AddParameter("b2-endpoint").AsOptional()
        .WithDescription("Daily backups: the bucket's Endpoint on Backblaze's website, such as s3.us-west-004.backblazeb2.com.");
    var bucket = builder.AddParameter("b2-bucket").AsOptional()
        .WithDescription("Daily backups: the name of your private Backblaze B2 bucket.");
    var keyId = builder.AddParameter("b2-key-id").AsOptional()
        .WithDescription("Daily backups: the keyID of an application key that can read and write in that bucket.");
    var applicationKey = builder.AddParameter("b2-application-key", secret: true).AsOptional()
        .WithDescription("Daily backups: the applicationKey that Backblaze showed once, when you made the key.");
    apiService
        .WithEnvironment("Backblaze__Endpoint", endpoint)
        .WithEnvironment("Backblaze__Bucket", bucket)
        .WithEnvironment("Backblaze__KeyId", keyId)
        .WithEnvironment("Backblaze__ApplicationKey", applicationKey);
}

// Away from home: the address the app has there, once you gave it one (docs/remote-access.md). The app can't tell what it is
// while somebody has it open at home, so a link for a guest would only open on the home network. Optional, like Backblaze.
// Only the copy on the usual port is behind that address: a second copy would send people to the family's app with a link
// that only its own database knows.
if (onServer || webPort == usualWebPort || builder.Configuration["REMOTE_ADDRESS"] == "true")
    apiService.WithEnvironment("RemoteAccess__Address", builder.AddParameter("remote-address").AsOptional()
        .WithDescription("The app's address away from home, such as https://dinner.example.com. Links for a guest, for someone you invite to sign in and for a forgotten password start with it. It has to be https."));

// "Today" and the time of a reminder follow this computer's clock. A server's clock is usually set to UTC, so it has to be told.
if (onServer)
{
    var timeZone = builder.AddParameter("time-zone").WithDescription("Where the kitchen is, such as America/New_York.");
    apiService.WithEnvironment("Kitchen__TimeZone", timeZone);
    mcp.WithEnvironment("Kitchen__TimeZone", timeZone);
}

// For a master admin who can't sign in any more. Anyone else gets their link from the master admin, in the app.
apiService.WithPasswordLinkCommand(mealPlannerDb, webPort);

// Ready-made households for trying things out. Off unless asked for, and not tied to the Development environment, because the
// copy a family uses runs with `aspire run` too.
if (builder.Configuration["SEED_COMMAND"] == "true")
    apiService.WithSeedCommand(mealPlannerDb);

// React + Tailwind PWA (cook-mode + review screens). Aspire injects PORT via the http endpoint.
// The port is fixed and unproxied: a page pinned on Apple HomeView and calendar subscriptions need the same address after
// every restart, and Aspire's proxy only listens on this computer while Vite also serves the home network.
// Set WEB_PORT to run a second checkout at the same time.
var web = builder.AddJavaScriptApp("web", "../MealPlanner.Web", "dev")
    .WithReference(apiService)
    .WaitFor(apiService)
    .WithHttpEndpoint(port: webPort, targetPort: webPort, env: "PORT", isProxied: false)
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/");

// On a server there is no Vite: the pages are built once, and the API hands them out (BuiltWebApp.cs).
apiService.PublishWithContainerFiles(web.BuildForServer().WithDockerfileBaseImage(buildImage: "--platform=$BUILDPLATFORM node:24-slim"), "wwwroot");

// How people use the app: which pages they open and how far they get, as funnels in Umami. Open source, and it keeps everything on
// this computer. Off unless asked for, because most families don't want to be counted. See docs/user-guide/analytics.md.
if (!onServer && builder.Configuration["ANALYTICS"] == "true")
{
    var umamiPassword = builder.AddParameter("umami-password", new GenerateParameterDefault { MinLength = 20, Special = false }, secret: true, persist: true)
        .WithDescription("Signs in admin to Umami. It replaces the password that every new Umami has.");
    var umami = builder.AddUmami("umami")
        .WithImageTag("3.5")                               // the first version that understands SALT_ROTATION=never
        .WithPostgreSQL(postgres.AddDatabase("umamidb"))   // the same server, but a database of its own
        .WithEnvironment("DISABLE_TELEMETRY", "1")         // Umami would report to its makers that somebody uses it
        .WithEnvironment("DISABLE_UPDATES", "1")
        .WithEnvironment("SALT_ROTATION", "never")         // or everybody would be somebody new each month, in the middle of a funnel
        .WithFunnels(umamiPassword)
        .WithPretendVisitorsCommand(umamiPassword)
        .WithCompareVersionsCommand(umamiPassword)
        .WithCampaignLinkCommand($"http://localhost:{webPort}/");

    // Which visitors see version A of something and which see B. The file says so, and flagd notices when somebody changes it.
    var flagd = builder.AddFlagd("flagd").WithBindFileSync("flags");

    // The web app tells the API, and only the API talks to these two. Neither waits for them: the app works while they are off.
    apiService.WithReference(umami).WithEnvironment("Analytics__Enabled", "true")
        .WithEnvironment("Flags__Address", flagd.Resource.OfrepEndpoint);
    web.WithEnvironment("VITE_ANALYTICS", "true");
}

// Away from home: a web address that only the owner's Microsoft or GitHub account can open. DEV_TUNNEL is the tunnel's name;
// without it there is none. A tunnel has one host at a time, so a second checkout, which has another port, must not take it
// from the copy the family is using. See docs/remote-access.md.
if (!onServer && webPort == usualWebPort && builder.Configuration["DEV_TUNNEL"] is { Length: > 0 } tunnelName)
    builder.AddDevTunnel("tunnel", tunnelName)
        .WithReference(web)
        .WaitFor(web);

builder.Build().Run();
