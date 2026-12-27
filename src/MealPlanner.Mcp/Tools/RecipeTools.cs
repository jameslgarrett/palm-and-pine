using System.ComponentModel;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;

namespace MealPlanner.Mcp.Tools;

[McpServerToolType]
public static class RecipeTools
{
    public sealed record RecipeIngredientInput(string Name, string? Amount, string Category);

    [McpServerTool(Name = "search_recipes"), Description("Search the saved recipe library by name, ingredient or tag. ALWAYS try this before searching the web — saved recipes are instant. favoriteOf names the family members whose favorite a recipe is, again and notAgain those who said after a dinner that they would or wouldn't have it again, and matchingIngredients why a recipe was found whose name doesn't say it.")]
    public static async Task<object> SearchRecipes(AppDbContext db, IConfiguration settings,
        [Description("Words that all have to be in the recipe's name or ingredients, such as 'spinach' or 'lemon chicken' (optional)")] string? query = null,
        [Description("Tag to filter by, e.g. 'crockpot' (optional)")] string? tag = null,
        [Description("Only the family's favorites, the ones they haven't cooked for the longest first")] bool favorites = false)
    {
        var q = db.Recipes.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(tag))
            q = q.Where(r => r.Tags.Contains(tag));
        if (favorites) q = q.Where(r => db.RecipeFavorites.Any(f => f.RecipeId == r.Id));

        var why = new Dictionary<Guid, IReadOnlyList<string>>();
        if (!string.IsNullOrWhiteSpace(query))
        {
            var search = new RecipeSearch(query);
            foreach (var r in await q.Select(r => new { r.Id, r.Name, Ingredients = r.Ingredients.OrderBy(i => i.Order).Select(i => i.Name).ToList() }).ToListAsync())
                if (search.Find(r.Name, r.Ingredients) is { } with) why[r.Id] = with;
            var ids = why.Keys.ToList();
            q = q.Where(r => ids.Contains(r.Id));
        }

        var cooked = await db.CookedDaysAsync(KitchenClock.Today(settings[KitchenClock.Setting]));
        var found = (await q.OrderBy(r => r.Name)
                .Select(r => new
                {
                    r.Id, r.Name, r.SourceUrl, r.ImageUrl, r.PhotoUrl, r.PrepMinutes, r.CookMinutes, r.IsLowCarb, r.Nutrition, r.Tags,
                    favoriteOf = db.RecipeFavorites.Where(f => f.RecipeId == r.Id).Select(f => f.Member!.Name).OrderBy(name => name).ToList(),
                    again = db.RecipeOpinions.Where(o => o.RecipeId == r.Id && o.Verdict == Verdict.Again).Select(o => o.Member!.Name).OrderBy(name => name).ToList(),
                    notAgain = db.RecipeOpinions.Where(o => o.RecipeId == r.Id && o.Verdict == Verdict.NotAgain).Select(o => o.Member!.Name).OrderBy(name => name).ToList(),
                }).ToListAsync())
            .Select(r => new
            {
                id = r.Id, r.Name, r.SourceUrl, r.ImageUrl, ownPhoto = r.PhotoUrl != null, r.PrepMinutes, r.CookMinutes, r.IsLowCarb, nutritionPerServing = r.Nutrition, tags = r.Tags, r.favoriteOf, r.again, r.notAgain, matchingIngredients = why.GetValueOrDefault(r.Id) ?? [],
                timesCooked = cooked[r.Id].Count(), lastCooked = cooked[r.Id].Select(day => (DateOnly?)day).FirstOrDefault(),
            });
        // What is called like that comes before what only has it inside, or it could be beyond the 50.
        return (favorites ? found.OrderBy(r => r.lastCooked ?? DateOnly.MinValue) : found.OrderBy(r => r.matchingIngredients.Count > 0).ThenByDescending(r => r.lastCooked)).Take(50);
    }

    [McpServerTool(Name = "get_recipe"), Description("Get a saved recipe's full ingredients and steps by id. ownPhoto says whether the household gave it a photo of its own, which is shown instead of imageUrl. toDrink is the drinks the household keeps with it: what each is, why it goes with the dish, what goes into it and how to mix it.")]
    public static async Task<object?> GetRecipe(AppDbContext db, [Description("Recipe id (GUID)")] Guid id)
    {
        var r = await db.Recipes.AsNoTracking()
            .Include(x => x.Ingredients).Include(x => x.Steps)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (r is null) return null;

        return new
        {
            r.Id, r.Name, r.Description, r.SourceUrl, r.ImageUrl, ownPhoto = r.PhotoUrl != null, r.PrepMinutes, r.CookMinutes, servings = r.DefaultServings, r.IsLowCarb, nutritionPerServing = r.Nutrition,
            appliances = r.RequiredAppliances.ToString(),
            tags = r.Tags,
            ingredients = r.Ingredients.OrderBy(i => i.Order).Select(i => new { i.Name, i.Amount, category = i.Category.ToString(), i.Optional }),
            steps = r.Steps.OrderBy(s => s.Order).Select(s => new { s.Order, s.Text, s.TimerMinutes }),
            toDrink = (await db.DrinksWithAsync([id]))[id].Select(d => new { kind = d.Kind.ToString(), d.Name, d.Why, ingredients = d.Ingredients, d.Method }),
        };
    }

    [McpServerTool(Name = "upsert_recipe"), Description("Save a recipe found online or entered manually (ingredients + steps + source URL) so it can be retrieved instantly next time. Returns the new recipe id.")]
    public static async Task<object> UpsertRecipe(AppDbContext db,
        [Description("Recipe name")] string name,
        [Description("Ingredients (name, optional amount, and category: Refrigerated/Frozen/Produce/MeatDeli/BreadBakery/PantryDry/SpicesSeasonings/Snacks/Beverages/ToiletriesHousehold/Other)")] RecipeIngredientInput[] ingredients,
        [Description("Ordered preparation steps")] string[] steps,
        [Description("Source URL if found online (optional)")] string? sourceUrl = null,
        [Description("Featured image URL from the source page (the og:image) — used as the recipe's photo (optional)")] string? imageUrl = null,
        [Description("Hands-on prep time in minutes")] int prepMinutes = 0,
        [Description("Unattended cook/bake time in minutes (0 if none)")] int cookMinutes = 0,
        [Description("Is this low-carb?")] bool isLowCarb = true,
        [Description("Primary protein for filtering (Chicken/Beef/Pork/Fish/Seafood/Turkey/Vegetarian/…); inferred from the recipe if omitted")] string? primaryProtein = null,
        [Description("Tags, e.g. ['low-carb','crockpot']")] string[]? tags = null,
        [Description("How many people the ingredient amounts are for, in one meal. The grocery list buys more or less of them by it")] int? servings = null,
        [Description("What the recipe's page says one serving has: calories, and grams of carbs, fiber, protein and fat. Leave out what it doesn't say; never estimate it (optional)")] Nutrition? nutritionPerServing = null)
    {
        var recipe = new Recipe
        {
            Name = name,
            SourceUrl = sourceUrl,
            ImageUrl = imageUrl,
            Origin = sourceUrl is null ? RecipeOrigin.Manual : RecipeOrigin.WebCaptured,
            PrepMinutes = prepMinutes,
            CookMinutes = cookMinutes,
            DefaultServings = servings is >= 1 and <= 100 ? servings : null,
            Nutrition = nutritionPerServing?.CanBeOneServing() == true ? nutritionPerServing.OrNull() : null,
            IsLowCarb = isLowCarb,
            PrimaryProtein = string.IsNullOrWhiteSpace(primaryProtein)
                ? ProteinClassifier.Infer(name, ingredients.Select(i => i.Name))
                : primaryProtein,
            Tags = tags?.ToList() ?? [],
            Ingredients = ingredients.Select((i, idx) => new RecipeIngredient
            {
                Order = idx + 1,
                Name = i.Name,
                Amount = i.Amount,
                Category = ItemCategories.Read(i.Category, i.Name),
            }).ToList(),
            Steps = steps.Select((t, idx) => new RecipeStep { Order = idx + 1, Text = t }).ToList(),
        };

        db.Recipes.Add(recipe);
        await db.SaveChangesAsync();
        return new { saved = true, id = recipe.Id, name = recipe.Name };
    }
}
