var builder = DistributedApplication.CreateBuilder(args);

// Postgres (Aspire-managed container) with a persistent data volume.
var postgres = builder.AddPostgres("postgres")
    .WithDataVolume();

var mealPlannerDb = postgres.AddDatabase("mealplannerdb");

// Redis — distributed cache backing the "generation in progress" lock (survives page refresh). It also passes on that
// somebody changed the grocery list, so everyone who is shopping sees it at once, whichever copy of the API serves them.
var cache = builder.AddRedis("cache");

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
    .WithHttpHealthCheck("/health");   // healthy = migrated, seeded and answering; the web app waits for this

// Which AI plans: claude, unless PLANNER says otherwise. The API's Program.cs has the list. Without the command Aspire only warns.
var planner = builder.Configuration["PLANNER"] is { Length: > 0 } choice ? choice.ToLowerInvariant() : "claude";
apiService.WithEnvironment("PLANNER", planner);
if (planner == "claude")
    apiService.WithRequiredCommand("claude", helpLink: "https://code.claude.com/docs/en/setup");
if (builder.Configuration["OLLAMA_MODEL"] is { Length: > 0 } model)
    apiService.WithEnvironment("OLLAMA_MODEL", model);

// MCP server (tools + prompts served to Claude Desktop). Claude Desktop keeps its address, so the port is always the one in
// that project's launchSettings.json (5073).
var mcp = builder.AddDotnetProject("mcp", "../MealPlanner.Mcp/MealPlanner.Mcp.csproj")
    .WithReference(mealPlannerDb)
    .WaitFor(mealPlannerDb)
    .WithHttpHealthCheck("/health");

apiService.WithReference(mcp);   // Household settings shows the MCP server's address to set up Claude Desktop with

// Ready-made households for trying things out. Off unless asked for, and not tied to the Development environment, because the
// copy a family uses runs with `aspire run` too.
if (builder.Configuration["SEED_COMMAND"] == "true")
    apiService.WithSeedCommand(mealPlannerDb);

// React + Tailwind PWA (cook-mode + review screens). Aspire injects PORT via the http endpoint.
// The port is fixed and unproxied: a page pinned on Apple HomeView and calendar subscriptions need the same address after
// every restart, and Aspire's proxy only listens on this computer while Vite also serves the home network.
// Set WEB_PORT to run a second checkout at the same time.
const int usualWebPort = 18115;
var webPort = int.TryParse(builder.Configuration["WEB_PORT"], out var port) ? port : usualWebPort;
var web = builder.AddJavaScriptApp("web", "../MealPlanner.Web", "dev")
    .WithReference(apiService)
    .WaitFor(apiService)
    .WithHttpEndpoint(port: webPort, targetPort: webPort, env: "PORT", isProxied: false)
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/");

// Away from home: a web address that only the owner's Microsoft or GitHub account can open. DEV_TUNNEL is the tunnel's name;
// without it there is none. A tunnel has one host at a time, so a second checkout, which has another port, must not take it
// from the copy the family is using. See docs/remote-access.md.
if (webPort == usualWebPort && builder.Configuration["DEV_TUNNEL"] is { Length: > 0 } tunnelName)
    builder.AddDevTunnel("tunnel", tunnelName)
        .WithReference(web)
        .WaitFor(web);

builder.Build().Run();
