using MealPlanner.ApiService;
using MealPlanner.ApiService.Analytics;
using MealPlanner.ApiService.Backups;
using MealPlanner.ApiService.Drinks;
using MealPlanner.ApiService.Endpoints;
using MealPlanner.ApiService.MasterAdmin;
using MealPlanner.ApiService.Notifications;
using MealPlanner.ApiService.Planning;
using MealPlanner.ApiService.Scheduling;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Tenancy;
using MealPlanner.ServiceDefaults;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// QuestPDF Community license (free for individuals & orgs under $1M USD/yr).
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
// Recipes come from anywhere, so they can contain any character. By default, QuestPDF makes no PDF at all when its own font
// lacks one. Use this computer's fonts too, and print an empty box for a character that none of them has.
QuestPDF.Settings.UseSystemFonts = true;
QuestPDF.Settings.ThrowOnMissingTextGlyphs = false;
QuestPDF.Settings.ThrowOnMissingFontFamilies = false;

// Aspire defaults + shared persistence/tenant wiring.
builder.AddServiceDefaults();
builder.AddMealPlannerPersistence();

builder.Services.AddOpenApi(options => options.AddSeedLinks());
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
    o.SerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles;
});

// Identity: separate context + migrations-history table; same Postgres database.
builder.Services.AddDbContext<AppIdentityDbContext>((services, o) =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("mealplannerdb"),
        b => b.MigrationsHistoryTable("__EFMigrationsHistory_Identity")).AddInterceptors(services.GetRequiredService<AuditInterceptor>()));
builder.EnrichNpgsqlDbContext<AppIdentityDbContext>();

builder.Services.AddAuthorization();
// Whoever changes the rules for a password also changes them in passwords.ts, which tells people about them.
builder.Services.AddIdentityApiEndpoints<AppUser>(o => o.Password.RequiredLength = 8)
    .AddEntityFrameworkStores<AppIdentityDbContext>();

// Wrong passwords are counted for the address they come from. Every request comes from the program in front of the API, which says
// whom it is for. On a server Aspire has the API believe that (ASPNETCORE_FORWARDEDHEADERS_ENABLED). At home it is the web app's
// server, and ASP.NET Core only believes programs on this computer.
builder.Services.AddSingleton<WrongPasswords>();
if (builder.Environment.IsDevelopment())
    builder.Services.Configure<ForwardedHeadersOptions>(o => o.ForwardedHeaders = ForwardedHeaders.XForwardedFor);

// External SSO — registered only when credentials are configured (see docs/sso.md).
// Apple additionally needs AspNet.Security.OAuth.Apple + a .p8 key (documented in docs/sso.md).
var externalAuth = builder.Services.AddAuthentication();
var googleCfg = builder.Configuration.GetSection("Authentication:Google");
if (!string.IsNullOrWhiteSpace(googleCfg["ClientId"]))
    externalAuth.AddGoogle(o => { o.ClientId = googleCfg["ClientId"]!; o.ClientSecret = googleCfg["ClientSecret"]!; });
var msCfg = builder.Configuration.GetSection("Authentication:Microsoft");
if (!string.IsNullOrWhiteSpace(msCfg["ClientId"]))
    externalAuth.AddMicrosoftAccount(o => { o.ClientId = msCfg["ClientId"]!; o.ClientSecret = msCfg["ClientSecret"]!; });

// What master admins do is written down. See MasterAdmin/AuditLog.cs.
builder.Services.AddScoped<AuditLog>();
builder.Services.AddScoped<HouseholdOfRequest>();

// Background scheduler: advances meal-plan review windows (no AI).
builder.Services.AddHostedService<PlanningScheduler>();

// Who picks the meals: the headless `claude` CLI, which the owner of this computer signed in to. Another AI is another IMealWriter
// with an Add… method of its own. Choose between them here and nowhere else.
builder.Services.AddClaudeMealWriter(builder.Configuration);
// Who suggests the drinks for a dish: the same `claude` command. Another AI is another ISommelier, chosen here and nowhere else.
builder.Services.AddClaudeSommelier();
// Who reads a week that somebody planned themselves: the same `claude` command. Another AI is another IPlanReader, chosen here and nowhere else.
builder.Services.AddClaudePlanReader();
builder.Services.AddSingleton<OwnPlans>();
builder.Services.AddScoped<OwnPlanReading>();
builder.Services.AddScoped<MealPlanner.ApiService.Planning.IDraftPlanner,
    MealPlanner.ApiService.Planning.WeekPlanner>();
builder.Services.AddSingleton<MealPlanner.ApiService.Planning.RecipeImageEnricher>();

// Ordering: audited buying decisions + Playwright-driven checkout (disabled until a login session is provided).
builder.Services.Configure<MealPlanner.ApiService.Planning.OrderingOptions>(
    builder.Configuration.GetSection("Ordering"));
builder.Services.AddScoped<MealPlanner.ApiService.Planning.IOrderPlacer,
    MealPlanner.ApiService.Planning.OrderPlacer>();

// Redis-backed generation lock + background worker (a page refresh keeps showing "in progress").
// This also gives us the connection to Redis itself, which tells open grocery lists about each other's changes.
builder.AddRedisDistributedCache("cache");
builder.Services.AddSingleton<MealPlanner.ApiService.Shopping.ShoppingListUpdates>();
builder.Services.AddScoped<MealPlanner.ApiService.Shopping.SharedShoppingList>();
builder.Services.AddSingleton<MealPlanner.ApiService.Planning.GenerationStatus>();
builder.Services.AddSingleton<MealPlanner.ApiService.Planning.GenerationProgress>();
builder.Services.AddSingleton<MealPlanner.ApiService.Planning.GenerationQueue>();
builder.Services.AddHostedService<MealPlanner.ApiService.Planning.GenerationWorker>();

// Tells phones that a plan is ready, or that there is no new backup.
builder.Services.AddSingleton<Notifier>();
builder.Services.AddHostedService(services => services.GetRequiredService<Notifier>());

// Reminds people to start cooking, and of the meat in the freezer.
builder.Services.AddHostedService<Reminders>();

// Backups of the whole database: to download, and every day to Backblaze B2 when somebody has set that up.
builder.Services.Configure<BackblazeOptions>(builder.Configuration.GetSection("Backblaze"));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<BackblazeStore>();
builder.Services.AddSingleton<BackupService>();
builder.Services.AddHostedService<DailyBackup>();

// How people use the app, for funnels and campaigns, when the AppHost was started with ANALYTICS=true. Umami keeps the numbers.
// Another program is another IAnalytics, chosen here and nowhere else. flagd decides who sees which version of something.
if (builder.Configuration.CountsVisits()) builder.Services.AddVisits().AddUmami().AddFlagd(builder.Configuration);

var app = builder.Build();

app.MapDefaultEndpoints();

// Apply migrations. A new database also gets its first account and households.
await DbInitializer.InitializeAsync(app);

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

if (app.Environment.IsDevelopment()) app.UseForwardedHeaders();
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseSignedInAs();
app.UseAuthorization();
app.UseTenantResolution();
app.UseSignedInAsLog();
if (app.Configuration.CountsVisits()) app.UseRateLimiter();

// Identity endpoints: /auth/register, /auth/login, /auth/refresh, etc.
var authGroup = app.MapGroup("/auth");
var identity = authGroup.MapIdentityApi<AppUser>();
identity.OnlyWithInvitation().OnlyTheOwner("change how they sign in");
identity.LimitWrongPasswords();

// Which SSO providers are configured (drives the login screen's buttons).
authGroup.MapGet("/providers", (IConfiguration cfg) =>
{
    var providers = new List<string>();
    if (!string.IsNullOrWhiteSpace(cfg["Authentication:Google:ClientId"])) providers.Add("Google");
    if (!string.IsNullOrWhiteSpace(cfg["Authentication:Microsoft:ClientId"])) providers.Add("Microsoft");
    if (!string.IsNullOrWhiteSpace(cfg["Authentication:Apple:ClientId"])) providers.Add("Apple");
    return Results.Ok(providers);
});

app.MapGet("/whoami", (ITenantContext tenant) => new { tenantId = tenant.TenantId });

// Everything under /api needs a signed-in user, in development mode too: the web app is open to the home network.
app.MapAccount();
app.MapHousehold();
app.MapMembers();
app.MapRecipes();
app.MapPlans();
app.MapOrders();
app.MapNeededItems();

// The week's grocery list, shared by everyone who is shopping for it.
app.MapShopping();
app.MapStores();
app.MapRegularItems();
app.MapSpending();
app.MapOpinions();

// Links that let a family member's account into the household.
app.MapInvitations();
app.MapPasswordLinks();

// The people who come for dinner, and the link each of them gets to say what they eat.
app.MapGuests();

// The home bar, and the drinks that go with a recipe.
app.MapDrinks();

// Adding, editing and deleting recipes.
app.MapRepeatWeek();
app.MapOwnPlans();
app.MapPlannedMeals();
app.MapFoodWarnings();
app.MapUseUp();
app.MapRecipeEditing();
app.MapRecipePhotos();
app.MapCalendars();

// Each member's own key for Claude Desktop.
app.MapClaudeKey();

// The devices that get notifications.
app.MapNotifications();
app.MapReminders();

// Backups of everything, for the master admin.
app.MapBackups();

// Every household and every profile, for the master admin, who can also use the app as somebody else. The log has all of it.
app.MapHouseholdAdmin();
app.MapProfileAdmin();
app.MapSignedInAs();
app.MapAuditLog();

// What people do in the app, to count it.
if (app.Configuration.CountsVisits()) app.MapVisits();

// Sign-in-free recipe pages, calendar and grocery list behind the household's secret kitchen link (Apple HomeView).
app.MapKitchen();

// The web app itself, when it is part of this image.
app.MapBuiltWebApp();

app.Run();
