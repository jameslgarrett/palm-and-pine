using System.Security.Cryptography;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MealPlanner.Seed;

/// <summary>What was made, and the only place where the password can be read: the database has its hash.</summary>
public sealed record Seeded(string Scenario, string Household, string Email, string Password, Guid PlanId, DateOnly WeekStart);

/// <summary>
/// Ready-made situations to try the app in. Each one is a new household with one person of its own, saved straight into the
/// database, so nothing that was already there changes.
/// </summary>
public static class Scenarios
{
    /// <summary>The names that can be asked for, each with what it makes.</summary>
    public static readonly IReadOnlyDictionary<string, string> All = new Dictionary<string, string>
    {
        ["planned-week"] = "This week has two dinners and is open for review",
        ["review-over"] = "This week's review time ended an hour ago, and nothing has noticed yet",
    };

    public static async Task<Seeded> PlantAsync(string scenario, string connectionString, CancellationToken ct = default)
    {
        if (!All.ContainsKey(scenario)) throw new ArgumentException($"There is no scenario '{scenario}'.", nameof(scenario));

        var tag = Guid.NewGuid().ToString("N")[..8];
        var household = new Household { Name = $"Seeded {scenario} {tag}", Subdomain = $"seed-{tag}" };
        var email = $"alex-{tag}@example.com";
        var password = $"Aa1!{Convert.ToHexString(RandomNumberGenerator.GetBytes(12))}";
        var user = new AppUser
        {
            UserName = email, NormalizedUserName = email.ToUpperInvariant(), Email = email, NormalizedEmail = email.ToUpperInvariant(),
            EmailConfirmed = true, SecurityStamp = Guid.NewGuid().ToString(), HouseholdId = household.Id,
        };
        user.PasswordHash = new PasswordHasher<AppUser>().HashPassword(user, password);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var plan = new MealPlan
        {
            WeekStart = monday, Status = PlanStatus.InReview, ReviewOpensAt = DateTimeOffset.UtcNow.AddDays(-1),
            ReviewClosesAt = DateTimeOffset.UtcNow.AddHours(scenario == "review-over" ? -1 : 24),
            Entries =
            [
                new() { Date = monday, Slot = MealSlot.Dinner, Recipe = Recipe("Seeded Lemon Chicken", 15, 30, ("chicken thighs", "2 lb", ItemCategory.MeatDeli), ("lemons", "2", ItemCategory.Produce)) },
                new() { Date = monday.AddDays(1), Slot = MealSlot.Dinner, Recipe = Recipe("Seeded Bean Chili", 10, 40, ("black beans", "2 cans", ItemCategory.PantryDry), ("onion", "1", ItemCategory.Produce)) },
            ],
        };

        // Everything or nothing: an account without its household could never be used.
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        await using var accounts = new AppIdentityDbContext(new DbContextOptionsBuilder<AppIdentityDbContext>().UseNpgsql(connection).Options);
        await accounts.Database.UseTransactionAsync(transaction, ct);
        accounts.Users.Add(user);
        await accounts.SaveChangesAsync(ct);

        var tenant = new TenantContext();
        tenant.SetTenant(household.Id);   // everything saved below belongs to this household
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options, tenant);
        await db.Database.UseTransactionAsync(transaction, ct);
        db.Households.Add(household);
        db.Profiles.Add(new HouseholdProfile());
        db.Members.Add(new HouseholdMember { Name = "Alex", Email = email, IdentityUserId = user.Id });
        db.MealPlans.Add(plan);
        await db.SaveChangesAsync(ct);

        await transaction.CommitAsync(ct);
        return new(scenario, household.Name, email, password, plan.Id, monday);
    }

    private static Recipe Recipe(string name, int prep, int cook, params (string Name, string Amount, ItemCategory Category)[] ingredients) => new()
    {
        Name = name, PrepMinutes = prep, CookMinutes = cook, DefaultServings = 2,
        PrimaryProtein = ProteinClassifier.Infer(name, ingredients.Select(i => i.Name)),   // the API only fills it in when it starts
        Ingredients = [.. ingredients.Select((i, n) => new RecipeIngredient { Order = n + 1, Name = i.Name, Amount = i.Amount, Category = i.Category })],
        Steps = [new() { Order = 1, Text = "Cook everything until it is done." }],
    };
}
