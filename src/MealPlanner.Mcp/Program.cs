using MealPlanner.Domain.Calendars;
using MealPlanner.Mcp;
using MealPlanner.ServiceDefaults;
using Microsoft.AspNetCore.Authentication;

var builder = WebApplication.CreateBuilder(args);

// Aspire defaults + shared persistence/tenant wiring.
builder.AddServiceDefaults();
builder.AddMealPlannerPersistence();

// Calendar provider for meeting-night detection. Swap StubCalendarService for the
// Google + Outlook implementation once OAuth credentials are configured (docs/calendars.md).
builder.Services.AddSingleton<ICalendarService, StubCalendarService>();

// Claude Desktop shows the key a member made in Household settings. The key also says which household it is about.
builder.Services.AddAuthentication(ClaudeKeyAuthentication.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, ClaudeKeyAuthentication>(ClaudeKeyAuthentication.SchemeName, null);
builder.Services.AddAuthorization();

// MCP server: tools + server-side prompts (the "skill"), exposed over Streamable HTTP.
builder.Services.AddMcpServer()
    .WithHttpTransport()
    .WithToolsFromAssembly()
    .WithPromptsFromAssembly();

var app = builder.Build();

app.MapDefaultEndpoints();

app.UseAuthentication();
app.UseAuthorization();

// Claude Desktop connects here. Without a working key nothing answers, not even the list of tools.
app.MapMcp("/mcp").RequireAuthorization();

app.Run();
