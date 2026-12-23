using MealPlanner.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MealPlanner.Domain.Data;

/// <summary>
/// Design-time factory so <c>dotnet ef migrations</c> can build the model without the Aspire host.
/// The connection string is a placeholder — migrations build the model, they don't connect.
/// </summary>
public sealed class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=mealplannerdb;Username=postgres;Password=postgres")
            .Options;

        return new AppDbContext(options, new TenantContext());
    }
}
