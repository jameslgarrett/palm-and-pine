using MealPlanner.Domain.Entities;

namespace MealPlanner.Domain.Meals;

/// <summary>Somebody at the table who shouldn't get this meal as it is.</summary>
/// <param name="Who">Null: nobody in the household eats it.</param>
/// <param name="CantEat">Or else they only don't like it.</param>
/// <param name="Foods">The ingredients it is about, in short.</param>
/// <param name="Because">What the person, or somebody for them, typed about it.</param>
public sealed record FoodWarning(string? Who, bool CantEat, IReadOnlyList<string> Foods, IReadOnlyList<string> Because);

/// <summary>
/// Who eats on each of these days, and what they don't eat. The planner asks Claude to go by it. This looks at every meal,
/// whoever chose it, and also when a guest is invited after the week was planned.
/// </summary>
public sealed class WhoEats(HouseholdProfile? household, IReadOnlyList<HouseholdMember> members, IReadOnlyList<DinnerGuest> guests)
{
    private sealed record Eater(string? Name, List<AvoidedFood> CantEat, List<AvoidedFood> Dislikes);

    private readonly Eater _everyone = Of(null, household?.Dislikes ?? [], []);   // the settings call them "Restrictions & Dislikes", and avoid them all
    private readonly Dictionary<Guid, Eater> _eaters = members.Select(m => (m.Id, Of(m.Name, m.DietaryRestrictions, m.Dislikes)))
        .Concat(guests.DistinctBy(g => g.GuestId).Select(g => (g.GuestId, Of(g.Name, g.Preferences.DietaryRestrictions, g.Preferences.Dislikes)))).ToDictionary();
    private readonly Dictionary<(AvoidedFood, string, bool), bool> _known = [];   // the same things are in most recipes

    /// <summary>The people at a meal: whoever is home that day, and for dinner the guests too. Its leftovers are for the family.</summary>
    public IReadOnlyList<Guid> At(DateOnly day, MealSlot slot)
    {
        var home = members.Where(m => m.AwayDays.All(a => a.Date != day)).ToList();
        if (home.Count == 0) home = [.. members];   // a meal on a day that everyone is away: they know better, as Batch says
        return [.. home.Select(m => m.Id), .. guests.Where(g => slot == MealSlot.Dinner && g.Date == day).Select(g => g.GuestId)];
    }

    /// <param name="recipe">With its ingredients. Without any, its name has to do.</param>
    public List<FoodWarning> Check(Recipe recipe, IEnumerable<Guid> people)
    {
        List<(string Name, string Short)> foods = recipe.Ingredients.Count == 0 ? [(recipe.Name, recipe.Name)]
            : [.. recipe.Ingredients.OrderBy(i => i.Order).Select(i => (i.Name, Short(i)))];
        var warnings = new List<FoodWarning>();
        foreach (var eater in people.Select(id => _eaters[id]).Prepend(_everyone))
        {
            var (cant, because) = Found(eater.CantEat, hiddenToo: true, foods);
            if (cant.Count > 0) warnings.Add(new(eater.Name, true, cant, because));
            var (dislikes, why) = Found(eater.Dislikes, hiddenToo: false, foods.FindAll(f => !cant.Contains(f.Short)));
            if (dislikes.Count > 0) warnings.Add(new(eater.Name, false, dislikes, why));
        }
        return warnings;
    }

    private (List<string> Foods, List<string> Because) Found(List<AvoidedFood> avoided, bool hiddenToo, List<(string Name, string Short)> foods)
    {
        var found = avoided.SelectMany(a => foods.Where(f => IsIn(a, f.Name, hiddenToo)).Select(f => (f.Short, a.Typed))).ToList();
        return ([.. foods.Select(f => f.Short).Where(f => found.Exists(x => x.Short == f)).Distinct()], [.. found.Select(f => f.Typed).Distinct(StringComparer.OrdinalIgnoreCase)]);
    }

    private bool IsIn(AvoidedFood avoided, string ingredient, bool hiddenToo) =>
        _known.TryGetValue((avoided, ingredient, hiddenToo), out var isIn) ? isIn : _known[(avoided, ingredient, hiddenToo)] = avoided.IsIn(ingredient, hiddenToo);

    private static string Short(RecipeIngredient ingredient)
    {
        var name = GroceryName.InShort(ingredient.Name);
        if (name.Length == 0) name = ingredient.Name.Trim().ToLowerInvariant();
        return ingredient.Optional ? $"{name} (optional)" : name;
    }

    private static Eater Of(string? name, IEnumerable<string> cantEat, IEnumerable<string> dislikes) => new(name, Read(cantEat), Read(dislikes));
    private static List<AvoidedFood> Read(IEnumerable<string> typed) => [.. typed.Select(AvoidedFood.Read).OfType<AvoidedFood>()];
}
