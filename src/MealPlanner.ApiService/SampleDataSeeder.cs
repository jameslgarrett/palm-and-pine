using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService;

/// <summary>Dev sample data for the demo tenant so the PWA shows real content on first launch.</summary>
public static class SampleDataSeeder
{
    public static async Task SeedDemoAsync(AppDbContext db, Guid tenantId)
    {
        if (await db.Recipes.IgnoreQueryFilters().AnyAsync(r => r.TenantId == tenantId))
            return;

        Recipe R(string name, int prep, int cook, Appliances app, (string Name, string Amount, ItemCategory Cat)[] ings, string[] steps, string[] tags) => new()
        {
            TenantId = tenantId,
            Name = name,
            IsLowCarb = true,
            PrepMinutes = prep,
            CookMinutes = cook,
            RequiredAppliances = app,
            Origin = RecipeOrigin.Manual,
            Tags = [.. tags],
            Ingredients = [.. ings.Select((i, idx) => new RecipeIngredient { TenantId = tenantId, Order = idx + 1, Name = i.Name, Amount = i.Amount, Category = i.Cat })],
            Steps = [.. steps.Select((t, idx) => new RecipeStep { TenantId = tenantId, Order = idx + 1, Text = t })],
        };

        var fajita = R("Crockpot Chicken Fajita Bowls", 15, 360, Appliances.CrockPot,
            [("Chicken thighs", "2 lb", ItemCategory.MeatDeli), ("Bell peppers", "3", ItemCategory.Produce),
             ("Onion", "1", ItemCategory.Produce), ("Fajita seasoning", "2 tbsp", ItemCategory.SpicesSeasonings),
             ("Cauliflower rice", "1 bag", ItemCategory.Frozen)],
            ["Add chicken, sliced peppers and onion to the crockpot.", "Sprinkle fajita seasoning over the top.",
             "Cook on low 6 hours.", "Serve over warmed cauliflower rice."],
            ["low-carb", "crockpot", "easy"]);

        var salmon = R("Sheet-Pan Salmon & Asparagus", 10, 15, Appliances.Stove,
            [("Salmon fillets", "4", ItemCategory.MeatDeli), ("Asparagus", "1 bunch", ItemCategory.Produce),
             ("Olive oil", "2 tbsp", ItemCategory.PantryDry), ("Lemon", "1", ItemCategory.Produce),
             ("Salt & pepper", "", ItemCategory.SpicesSeasonings)],
            ["Heat oven to 400°F.", "Toss asparagus with olive oil, salt and pepper on a sheet pan.",
             "Add salmon and squeeze lemon over.", "Roast 12–15 minutes."],
            ["low-carb", "quick"]);

        var greek = R("Greek Salad with Grilled Chicken", 15, 10, Appliances.Stove,
            [("Chicken breast", "2", ItemCategory.MeatDeli), ("Cucumber", "1", ItemCategory.Produce),
             ("Tomatoes", "2", ItemCategory.Produce), ("Feta", "4 oz", ItemCategory.Refrigerated),
             ("Kalamata olives", "1/2 cup", ItemCategory.PantryDry), ("Olive oil", "2 tbsp", ItemCategory.PantryDry)],
            ["Grill the seasoned chicken, then slice.", "Chop cucumber and tomatoes.",
             "Combine with feta and olives, drizzle with olive oil.", "Top with the chicken."],
            ["low-carb", "lunch"]);

        db.Recipes.AddRange(fajita, salmon, greek);

        var monday = DateOnly.FromDateTime(DateTime.UtcNow);
        monday = monday.AddDays(-(((int)monday.DayOfWeek + 6) % 7)); // rewind to Monday

        db.MealPlans.Add(new MealPlan
        {
            TenantId = tenantId,
            WeekStart = monday,
            DeliveryDate = monday.AddDays(2),
            Status = PlanStatus.InReview,
            ReviewOpensAt = DateTimeOffset.UtcNow,
            ReviewClosesAt = DateTimeOffset.UtcNow.AddHours(24),
            Entries =
            [
                new() { TenantId = tenantId, Date = monday, Slot = MealSlot.Dinner, Recipe = fajita, IsEasyNight = true, Servings = 2 },
                new() { TenantId = tenantId, Date = monday.AddDays(1), Slot = MealSlot.Dinner, Recipe = salmon, Servings = 2 },
                new() { TenantId = tenantId, Date = monday.AddDays(2), Slot = MealSlot.Lunch, Recipe = greek, Servings = 2 },
            ],
        });

        await db.SaveChangesAsync();
    }
}
