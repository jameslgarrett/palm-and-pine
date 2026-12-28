using System.Text.Json;
using MealPlanner.ApiService.Recipes;
using MealPlanner.Domain.Entities;
using Microsoft.Extensions.Caching.Distributed;

namespace MealPlanner.ApiService.Planning;

/// <summary>A week that somebody planned themselves and wrote down. The week itself changes only when they agree to what was understood.</summary>
/// <param name="Id">A new one each time it is sent, so that an answer to an earlier text can't take the place of this one.</param>
/// <param name="Preview">What was understood, or null as long as nobody has read it.</param>
public sealed record OwnPlan(Guid Id, string Text, OwnPlanPreview? Preview = null)
{
    public const int MaxLength = 20_000;
}

/// <param name="Meals">In the order they are eaten.</param>
/// <param name="Recipes">The recipes that would be new. Meals point at them, so that one that is cooked twice is saved once.</param>
/// <param name="Notes">What was understood about the week as a whole, or wasn't.</param>
public sealed record OwnPlanPreview(PreviewMeal[] Meals, RecipeInput[] Recipes, DateOnly[] DiningOut, bool GroceriesBought, string[] Notes);

/// <summary>Where a meal's recipe comes from. <see cref="Choose"/>: from nowhere yet, so somebody has to.</summary>
public enum MealSource { Choose, Saved, Link, Web, Pasted, Leftovers }

/// <param name="Wrote">Their own words for it.</param>
/// <param name="RecipeId">A recipe the household has already.</param>
/// <param name="NewRecipe">Its place in <see cref="OwnPlanPreview.Recipes"/>.</param>
/// <param name="LeftoverOf">The place of the meal it is left over from.</param>
/// <param name="Link">The address they gave, when its page could not be read.</param>
public sealed record PreviewMeal(DateOnly Date, MealSlot Slot, string Wrote, MealSource Source, Guid? RecipeId = null, int? NewRecipe = null,
    int? LeftoverOf = null, string? Link = null, string? Note = null);

/// <summary>
/// Keeps what somebody wrote until they agree to it, in Redis, for a day. It isn't part of the household's data before that, so there is
/// nothing to clean up when they change their mind.
/// </summary>
public sealed class OwnPlans(IDistributedCache cache)
{
    private static readonly DistributedCacheEntryOptions Ttl = new() { AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(1) };

    private static string Key(Guid tenantId, DateOnly week) => $"ownplan:{tenantId}:{week:yyyy-MM-dd}";

    public Task SaveAsync(Guid tenantId, DateOnly week, OwnPlan plan, CancellationToken ct = default) =>
        cache.SetStringAsync(Key(tenantId, week), JsonSerializer.Serialize(plan), Ttl, ct);

    public async Task<OwnPlan?> GetAsync(Guid tenantId, DateOnly week, CancellationToken ct = default) =>
        await cache.GetStringAsync(Key(tenantId, week), ct) is { } saved ? JsonSerializer.Deserialize<OwnPlan>(saved) : null;

    public Task RemoveAsync(Guid tenantId, DateOnly week, CancellationToken ct = default) => cache.RemoveAsync(Key(tenantId, week), ct);
}
