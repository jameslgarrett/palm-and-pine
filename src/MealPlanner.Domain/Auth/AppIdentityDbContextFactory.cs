using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MealPlanner.Domain.Auth;

/// <summary>Design-time factory for <c>dotnet ef migrations</c> (placeholder connection; builds the model only).</summary>
public sealed class AppIdentityDbContextFactory : IDesignTimeDbContextFactory<AppIdentityDbContext>
{
    public AppIdentityDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AppIdentityDbContext>()
            .UseNpgsql(
                "Host=localhost;Database=mealplannerdb;Username=postgres;Password=postgres",
                b => b.MigrationsHistoryTable("__EFMigrationsHistory_Identity"))
            .Options;

        return new AppIdentityDbContext(options);
    }
}
