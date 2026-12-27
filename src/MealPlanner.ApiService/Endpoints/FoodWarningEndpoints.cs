using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>Which recipes have something in them that a person at the table can't eat or doesn't like.</summary>
public static class FoodWarningEndpoints
{
    private const int MostDays = 14;

    /// <param name="Meals">Which of the tables eats breakfast and lunch that day, and which one eats dinner.</param>
    public sealed record Day(DateOnly Date, int Meals, int Dinner);

    public static IEndpointRouteBuilder MapFoodWarnings(this IEndpointRouteBuilder app)
    {
        // For every recipe at once, so that a page can say it for any day the moment somebody chooses that day. Most days have the
        // same people at the table, so each such table is in the answer only once.
        app.MapGroup("/api").RequireHousehold().MapGet("/food-warnings", async (AppDbContext db, DateOnly? from, DateOnly? to, CancellationToken ct) =>
        {
            if (from is not { } first || to is not { } last) return Results.BadRequest("Say from which day to which day.");
            if (last < first || last.DayNumber - first.DayNumber >= MostDays) return Results.BadRequest($"Ask for up to {MostDays} days.");
            var eat = await db.WhoEatsAsync(first, last, ct);
            var tables = new List<IReadOnlyList<Guid>>();
            var days = Enumerable.Range(0, last.DayNumber - first.DayNumber + 1).Select(first.AddDays)
                .Select(day => new Day(day, Table(eat.At(day, MealSlot.Lunch)), Table(eat.At(day, MealSlot.Dinner)))).ToList();
            var recipes = await db.Recipes.AsNoTracking().Include(r => r.Ingredients).ToListAsync(ct);
            return Results.Ok(new
            {
                days,
                tables = tables.Select(people => recipes.Select(r => (r.Id, Warnings: eat.Check(r, people))).Where(r => r.Warnings.Count > 0).ToDictionary(r => r.Id, r => r.Warnings)),
            });

            int Table(IReadOnlyList<Guid> people)
            {
                var index = tables.FindIndex(t => t.SequenceEqual(people));
                if (index < 0) { tables.Add(people); index = tables.Count - 1; }
                return index;
            }
        });
        return app;
    }
}
