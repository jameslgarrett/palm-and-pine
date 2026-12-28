using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService;

/// <summary>Applies migrations, has the database keep the log, and gives a new database its first account and households.</summary>
public static class DbInitializer
{
    public static async Task InitializeAsync(WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;

        var db = sp.GetRequiredService<AppDbContext>();
        var identity = sp.GetRequiredService<AppIdentityDbContext>();
        await db.Database.MigrateAsync();
        await identity.Database.MigrateAsync();
        await AuditTriggers.EnsureAsync(identity.Database);

        await EnsureAppliancesAsync(db);

        // Only on a new database. On a later start this must not bring back a member who was removed, or let in whoever has
        // the starter account's email by now.
        if (!await db.Households.IgnoreQueryFilters().AnyAsync())
            await AddStarterHouseholdsAsync(db, sp.GetRequiredService<UserManager<AppUser>>(), app.Configuration["Starter:Password"]);

        if (await db.Households.IgnoreQueryFilters().FirstOrDefaultAsync(h => h.Subdomain == "demo") is { } demo)
            await SampleDataSeeder.SeedDemoAsync(db, demo.Id);

        await BackfillProteinsAsync(db);
        await SortIngredientsAsync(db);
        await CleanProfilePhotosAsync(identity);
    }

    /// <summary>
    /// Planned recipes used to have nearly everything under "Other", because the AI was never told the names of the categories.
    /// Recipes somebody typed in or changed stay as they are: there "Other" can be what they want.
    /// </summary>
    private static async Task SortIngredientsAsync(AppDbContext db)
    {
        foreach (var i in await db.RecipeIngredients.IgnoreQueryFilters()
            .Where(i => i.Category == ItemCategory.Other && i.Recipe!.Origin != RecipeOrigin.Custom).ToListAsync())
            i.Category = ItemCategories.Guess(i.Name) ?? ItemCategory.Other;
        await db.SaveChangesAsync();   // only the ones that are different now
    }

    /// <summary>Profile photos used to be kept as they came from the phone, with the place they were taken.</summary>
    private static async Task CleanProfilePhotosAsync(AppIdentityDbContext identity)
    {
        foreach (var user in await identity.Users.Where(u => u.PhotoBase64 != null).ToListAsync())
            user.PhotoBase64 = ProfilePhoto.WithoutCameraData(user.PhotoBase64!);
        await identity.SaveChangesAsync();   // only the ones that are different now
    }

    /// <summary>Sets PrimaryProtein on any recipe missing it (so the "primary meat" filter works on existing data).</summary>
    private static async Task BackfillProteinsAsync(AppDbContext db)
    {
        var recipes = await db.Recipes.IgnoreQueryFilters().Include(r => r.Ingredients)
            .Where(r => r.PrimaryProtein == null).ToListAsync();
        if (recipes.Count == 0) return;
        foreach (var r in recipes)
            r.PrimaryProtein = ProteinClassifier.Infer(r.Name, r.Ingredients.Select(i => i.Name));
        await db.SaveChangesAsync();
    }

    private static async Task EnsureAppliancesAsync(AppDbContext db)
    {
        if (await db.ApplianceCatalog.AnyAsync()) return;
        var defaults = new[] { "CrockPot", "Blender", "Stove", "Microwave", "Oven", "Air Fryer", "Instant Pot" };
        for (var i = 0; i < defaults.Length; i++)
            db.ApplianceCatalog.Add(new Appliance { Name = defaults[i], SortOrder = i });
        await db.SaveChangesAsync();
    }

    public const string StarterEmail = "admin@home.local";

    /// <summary>
    /// A household to try things in, an empty one to use, and one account for both. The households are saved in one go, so a
    /// start that is cut short is done again.
    /// </summary>
    private static async Task AddStarterHouseholdsAsync(AppDbContext db, UserManager<AppUser> users, string? password)
    {
        var demo = new Household { Name = "Demo Household", Subdomain = "demo", IsDemo = true };
        var home = new Household { Name = "My Household", Subdomain = "home" };
        var user = await EnsureStarterAsync(users, password, home.Id);

        foreach (var household in new[] { demo, home })
        {
            db.Households.Add(household);
            db.Members.Add(new HouseholdMember { TenantId = household.Id, Name = "Admin", Email = user.Email, IdentityUserId = user.Id });
        }
        await db.SaveChangesAsync();
    }

    private static async Task<AppUser> EnsureStarterAsync(UserManager<AppUser> users, string? password, Guid householdId)
    {
        if (await users.FindByEmailAsync(StarterEmail) is { } existing) return existing;
        if (string.IsNullOrEmpty(password))
            throw new InvalidOperationException("A new database needs a password for its first account. The AppHost makes one up; without it, set Starter:Password.");

        var user = new AppUser { UserName = StarterEmail, Email = StarterEmail, EmailConfirmed = true, HouseholdId = householdId, IsAdmin = true };
        var made = await users.CreateAsync(user, password);
        return made.Succeeded ? user
            : throw new InvalidOperationException($"The first account could not be made. {string.Join(' ', made.Errors.Select(e => e.Description))}");
    }
}
