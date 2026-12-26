using MealPlanner.Mcp;
using MealPlanner.ServiceDefaults;
using Microsoft.AspNetCore.Authentication;

var builder = WebApplication.CreateBuilder(args);

// Aspire defaults + shared persistence/tenant wiring.
builder.AddServiceDefaults();
builder.AddMealPlannerPersistence();

// Claude Desktop shows the key a member made in Household settings. The key also says which household it is about.
builder.Services.AddAuthentication(ClaudeKeyAuthentication.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, ClaudeKeyAuthentication>(ClaudeKeyAuthentication.SchemeName, null);
builder.Services.AddAuthorization();

// A photo file goes to a link that a tool gave out, made for the address the caller used. See RecipePhotoUploads.
builder.Services.AddDataProtection();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<RecipePhotoUploads>();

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

// The one address here that goes by something other than a member's key: a link that a tool gave out a moment ago, to someone
// who had a key.
RecipePhotoUploads.MapRecipePhotoUploads(app);

app.Run();
