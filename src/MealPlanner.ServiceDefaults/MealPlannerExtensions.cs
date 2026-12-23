using MealPlanner.Domain.Data;
using MealPlanner.Domain.Tenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MealPlanner.ServiceDefaults;

/// <summary>Shared persistence + tenant wiring used by both the API and the MCP server.</summary>
public static class MealPlannerExtensions
{
    public static TBuilder AddMealPlannerPersistence<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddScoped<TenantContext>();
        builder.Services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());

        builder.Services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(builder.Configuration.GetConnectionString("mealplannerdb")));
        builder.EnrichNpgsqlDbContext<AppDbContext>();

        return builder;
    }

    /// <summary>Scopes each request to the signed-in user's household. Add it after UseAuthentication.</summary>
    public static WebApplication UseTenantResolution(this WebApplication app)
    {
        app.UseMiddleware<TenantResolutionMiddleware>();
        return app;
    }
}
