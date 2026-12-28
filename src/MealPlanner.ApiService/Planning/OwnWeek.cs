using MealPlanner.ApiService.Endpoints;
using MealPlanner.ApiService.Recipes;
using MealPlanner.ApiService.Shopping;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Planning;

/// <summary>A week as somebody agreed to it on the "Enter Your Own Plan" page, after their corrections.</summary>
/// <param name="Replaces">The plan they saw while they agreed, or null when the week had none.</param>
/// <param name="GroceriesBought">Everything the meals need is in the house already.</param>
/// <param name="Recipes">New recipes. Only the ones that a meal points at are saved.</param>
public sealed record OwnWeek(Guid? Replaces, bool GroceriesBought, DateOnly[]? DiningOut, RecipeInput[]? Recipes, OwnMeal[]? Meals)
{
    /// <summary>What is wrong with it, or null when it can be saved.</summary>
    public string? Problem(DateOnly weekStart)
    {
        if (weekStart.DayOfWeek != DayOfWeek.Monday) return "A week starts on a Monday.";
        if (Meals is not { Length: > 0 } meals) return "There are no meals in this plan.";
        if (meals.Any(m => !IsIn(weekStart, m.Date)) || (DiningOut ?? []).Any(day => !IsIn(weekStart, day))) return "That day is in another week.";
        if (meals.GroupBy(m => (m.Date, m.Slot)).FirstOrDefault(g => g.Count() > 1)?.Key is var (date, slot)) return $"There are two meals for {slot.ToString().ToLowerInvariant()} on {date:dddd}.";
        if (meals.Any(m => (DiningOut ?? []).Contains(m.Date))) return "A day that you eat out has no meals.";
        foreach (var meal in meals)
        {
            if (new object?[] { meal.RecipeId, meal.NewRecipe, meal.LeftoverOf }.Count(from => from is not null) != 1) return "Every meal needs one recipe.";
            if (meal.NewRecipe is { } at && (at < 0 || at >= (Recipes?.Length ?? 0))) return "Every meal needs one recipe.";
            if (meal.LeftoverOf is { } of && (of < 0 || of >= meals.Length || meals[of].LeftoverOf is not null
                    || (meals[of].Date, meals[of].Slot.DayOrder()).CompareTo((meal.Date, meal.Slot.DayOrder())) >= 0))
                return "Leftovers can’t be eaten before they are cooked.";
        }
        return meals.Select(m => m.NewRecipe).OfType<int>().Distinct().Select(at => Recipes![at].Problem()).OfType<string>().FirstOrDefault();
    }

    private static bool IsIn(DateOnly weekStart, DateOnly day) => day >= weekStart && day < weekStart.AddDays(7);

    public enum Outcome { Saved, Changed, NoRecipe }

    /// <summary>
    /// Makes it the plan of its week. Everything happens in one transaction: when any of it fails, the week, the recipes and the
    /// grocery list are as they were. The earlier plan stays behind it unseen, as when Claude plans a week again.
    /// </summary>
    public async Task<(Outcome Outcome, Guid PlanId)> SaveAsync(AppDbContext db, DateOnly weekStart, Guid? savedBy, CancellationToken ct) =>
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();   // it starts over when the connection was lost
            await using var everything = await db.Database.BeginTransactionAsync(ct);
            var current = await db.CurrentPlans.Where(p => p.WeekStart == weekStart).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct);
            if (current != Replaces) return (Outcome.Changed, Guid.Empty);

            var ids = Meals!.Select(m => m.RecipeId).OfType<Guid>().Distinct().ToList();
            var saved = await db.Recipes.Where(r => ids.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
            if (saved.Count < ids.Count) return (Outcome.NoRecipe, Guid.Empty);
            var added = Meals!.Select(m => m.NewRecipe).OfType<int>().Distinct().ToDictionary(at => at, at => Add(db, Recipes![at]));

            var plan = new MealPlan { WeekStart = weekStart, DiningOutDates = [.. (DiningOut ?? []).Distinct().Order()] };
            db.MealPlans.Add(plan);
            foreach (var meal in Meals!)
            {
                var cooked = meal.LeftoverOf is { } of ? Meals![of] : meal;
                var recipe = cooked.RecipeId is { } id ? saved[id] : added[cooked.NewRecipe!.Value];
                db.MealPlanEntries.Add(new MealPlanEntry
                {
                    MealPlan = plan, Date = meal.Date, Slot = meal.Slot, RecipeId = recipe.Id, IsLeftover = meal.LeftoverOf is not null, IsEasyNight = recipe.IsEasyWeeknight,
                });
            }
            await db.SaveChangesAsync(ct);
            if (GroceriesBought) await WeekShoppingList.BuildBoughtAsync(db, plan, savedBy);
            await everything.CommitAsync(ct);
            return (Outcome.Saved, plan.Id);
        });

    private static Recipe Add(AppDbContext db, RecipeInput input)
    {
        // A page that only the AI could open has no picture yet, so the app looks at it again another time.
        var recipe = new Recipe { Name = "", PageReadAt = input is { SourceUrl: not null, ImageUrl: null } ? null : DateTimeOffset.UtcNow };
        db.Recipes.Add(recipe);
        RecipeEditingEndpoints.Fill(db, recipe, input);
        return recipe;
    }
}

/// <summary>One meal, with a saved recipe, a new one, or what is left of an earlier meal.</summary>
/// <param name="NewRecipe">Its place in <see cref="OwnWeek.Recipes"/>.</param>
/// <param name="LeftoverOf">The place of that meal in <see cref="OwnWeek.Meals"/>.</param>
public sealed record OwnMeal(DateOnly Date, MealSlot Slot, Guid? RecipeId = null, int? NewRecipe = null, int? LeftoverOf = null);
