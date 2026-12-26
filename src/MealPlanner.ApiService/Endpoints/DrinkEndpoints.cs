using MealPlanner.ApiService.Drinks;
using MealPlanner.ApiService.Planning;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>
/// The home bar, which is the list of everything a household has to pour or to mix with, and the drinks that go with a recipe.
/// An <see cref="ISommelier"/> suggests them. <see cref="Pairings"/> checks its answer against the bar and against who is at
/// the table, and the household keeps the ones it likes with the recipe.
/// </summary>
public static class DrinkEndpoints
{
    /// <summary>Enough for a well-kept bar, and few enough to tell an AI about in one go.</summary>
    public const int MostBarItems = 150;
    public const int MostPairings = 12;
    public const int MostSeen = 40;

    /// <param name="Text">One thing or a whole list, with commas or on lines of their own.</param>
    public sealed record BarListDto(string? Text);
    public sealed record BarItemDto(string? Name, string? Shelf);

    /// <param name="MealId">The planned meal the drinks are for. It says who is at the table that day.</param>
    /// <param name="Seen">The drinks that were suggested before, when somebody asks for others.</param>
    public sealed record TableDto(Guid? MealId, string[]? Seen = null);
    public sealed record PairingDto(string? Kind, string? Name, string? Why, string[]? Ingredients, string? Method);

    public static IEndpointRouteBuilder MapDrinks(this IEndpointRouteBuilder app)
    {
        var bar = app.MapGroup("/api/bar").RequireHousehold();

        bar.MapGet("", async (AppDbContext db, CancellationToken ct) =>
            (await db.BarItems.AsNoTracking().ToListAsync(ct))
                .OrderBy(b => PairingPrompt.Order(b.Shelf)).ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase).Select(b => new { b.Id, b.Name, b.Shelf }));

        // Adds what isn't there yet, each on the shelf its name suggests.
        bar.MapPost("", async (AppDbContext db, BarListDto dto, CancellationToken ct) =>
        {
            var names = (dto.Text ?? "").Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
                .Select(n => Pairings.Words(n.Trim().TrimStart('-', '•', '*'), BarItem.MaxNameLength)).Where(n => n.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (names.Count == 0) return Results.BadRequest("Say what you have.");
            var have = await db.BarItems.Select(b => b.Name).ToListAsync(ct);
            var added = names.Where(n => !have.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
            if (have.Count + added.Count > MostBarItems)
                return Results.Problem($"A home bar holds {MostBarItems} things here. Remove something first.", statusCode: StatusCodes.Status400BadRequest);
            db.BarItems.AddRange(added.Select(n => new BarItem { Name = n, Shelf = BarShelves.Guess(n) }));
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { added = added.Count, alreadyThere = names.Count - added.Count });
        });

        bar.MapPut("/{id:guid}", async (AppDbContext db, Guid id, BarItemDto dto, CancellationToken ct) =>
        {
            if (await db.BarItems.FirstOrDefaultAsync(b => b.Id == id, ct) is not { } item) return Results.NotFound();
            if (dto.Shelf is not null)
            {
                if (!Enum.TryParse<BarShelf>(dto.Shelf, ignoreCase: true, out var shelf) || !Enum.IsDefined(shelf)) return Results.BadRequest("There is no such shelf.");
                item.Shelf = shelf;
            }
            if (dto.Name is not null)
            {
                if (Pairings.Words(dto.Name, BarItem.MaxNameLength) is not { Length: > 0 } name) return Results.BadRequest("Give it a name.");
                if ((await db.BarItems.Where(b => b.Id != id).Select(b => b.Name).ToListAsync(ct)).Contains(name, StringComparer.OrdinalIgnoreCase))
                    return Results.Problem("That is in the bar already.", statusCode: StatusCodes.Status409Conflict);
                item.Name = name;
            }
            await db.SaveChangesAsync(ct);
            return Results.Ok();
        });

        bar.MapDelete("/{id:guid}", async (AppDbContext db, Guid id, CancellationToken ct) =>
            await db.BarItems.Where(b => b.Id == id).ExecuteDeleteAsync(ct) > 0 ? Results.NoContent() : Results.NotFound());

        var pairings = app.MapGroup("/api/recipes/{id:guid}/pairings").RequireHousehold();

        // The drinks the household keeps with this recipe.
        pairings.MapGet("", async (AppDbContext db, Guid id, CancellationToken ct) =>
            await db.Recipes.AnyAsync(r => r.Id == id, ct)
                ? Results.Ok(await db.DrinkPairings.AsNoTracking().Where(p => p.RecipeId == id).OrderBy(p => p.CreatedAt).ThenBy(p => p.Id)
                    .Select(p => new { p.Id, p.Kind, p.Name, p.Why, p.Ingredients, p.Method }).ToListAsync(ct))
                : Results.NotFound());

        // Asks for suggestions. Nothing is saved: the household picks from them.
        pairings.MapPost("/suggest", async (AppDbContext db, ISommelier sommelier, ILoggerFactory logs, Guid id, TableDto dto, CancellationToken ct) =>
        {
            if (await db.Recipes.AsNoTracking().Include(r => r.Ingredients).FirstOrDefaultAsync(r => r.Id == id, ct) is not { } recipe) return Results.NotFound();
            var stock = await db.BarItems.AsNoTracking().ToListAsync(ct);
            var request = new PairingRequest(recipe.Name, [.. recipe.Ingredients.OrderBy(i => i.Order).Select(i => i.Name)], await TableAsync(db, dto.MealId, ct), stock)
            {
                Seen = [.. (dto.Seen ?? []).Select(n => Pairings.Words(n, BarItem.MaxNameLength)).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(MostSeen)],
            };

            IReadOnlyList<SuggestedDrink> suggested;
            using (var step = PlanningTrace.Start($"{sommelier.Name.ToLowerInvariant()} pairs a drink"))   // in the dashboard's trace of this request
            {
                try { suggested = await sommelier.SuggestAsync(request, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    step.Failed(ex);
                    logs.CreateLogger(typeof(DrinkEndpoints)).LogError(ex, "{Sommelier} could not pair a drink with {Recipe}", sommelier.Name, recipe.Name);
                    // The reason is in the log and in the trace. It can name files of this computer, so it isn't sent along.
                    return Results.Problem($"{sommelier.Name} couldn’t suggest drinks just now.", statusCode: StatusCodes.Status502BadGateway);
                }
            }

            // "Others" means others, also when the AI repeats itself.
            var fresh = suggested.Where(s => !request.Seen.Contains(Pairings.Words(s.Name, BarItem.MaxNameLength), StringComparer.OrdinalIgnoreCase));
            var groups = Pairings.Sort(fresh, stock, request.AlcoholFreeOnly);
            return Results.Ok(new
            {
                table = request.Table.Select(d => new { d.Name, d.IsOfDrinkingAge, d.IsGuest }),
                alcoholFreeOnly = request.AlcoholFreeOnly,
                barIsEmpty = stock.Count == 0,
                groups.BestMatch, groups.FromYourBar, groups.OneOrTwoAway,
            });
        });

        // Keeps a drink with the recipe. One of the same name is replaced.
        pairings.MapPost("", async (AppDbContext db, Guid id, PairingDto dto, CancellationToken ct) =>
        {
            if (!await db.Recipes.AnyAsync(r => r.Id == id, ct)) return Results.NotFound();
            if (!Enum.TryParse<DrinkKind>(dto.Kind, ignoreCase: true, out var kind) || !Enum.IsDefined(kind)) return Results.BadRequest("Say what kind of drink it is.");
            if (Pairings.Words(dto.Name, BarItem.MaxNameLength) is not { Length: > 0 } name) return Results.BadRequest("Name the drink.");

            var kept = await db.DrinkPairings.Where(p => p.RecipeId == id).ToListAsync(ct);
            var pairing = kept.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (pairing is null)
            {
                if (kept.Count >= MostPairings)
                    return Results.Problem($"A recipe keeps {MostPairings} drinks here. Remove one first.", statusCode: StatusCodes.Status400BadRequest);
                db.DrinkPairings.Add(pairing = new() { RecipeId = id, Name = name });
            }
            (pairing.Kind, pairing.Name, pairing.Why) = (kind, name, Pairings.Words(dto.Why, Pairings.MaxSentence));
            pairing.Ingredients = [.. (dto.Ingredients ?? []).Select(i => Pairings.Words(i, BarItem.MaxNameLength)).Where(i => i.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(Pairings.MostIngredients)];
            pairing.Method = Pairings.Words(dto.Method, Pairings.MaxSentence) is { Length: > 0 } method ? method : null;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { pairing.Id });
        });

        app.MapGroup("/api/pairings").RequireHousehold().MapDelete("/{id:guid}", async (AppDbContext db, Guid id, CancellationToken ct) =>
            await db.DrinkPairings.Where(p => p.Id == id).ExecuteDeleteAsync(ct) > 0 ? Results.NoContent() : Results.NotFound());

        return app;
    }

    /// <summary>
    /// Who the drinks are for. For a planned meal, the family members who are home that day, and the guests when it is a dinner.
    /// For a recipe that isn't planned, the family.
    /// </summary>
    private static async Task<List<Drinker>> TableAsync(AppDbContext db, Guid? mealId, CancellationToken ct)
    {
        var members = await db.Members.AsNoTracking().Include(m => m.AwayDays).OrderBy(m => m.Name).ThenBy(m => m.Id).ToListAsync(ct);
        var meal = mealId is { } id ? await db.MealPlanEntries.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, ct) : null;
        var home = meal is null ? members : [.. members.Where(m => m.AwayDays.All(a => a.Date != meal.Date))];
        if (home.Count == 0) home = members;   // a meal on a day that everyone is away: they know better, as Batch says
        var table = home.Select(m => new Drinker(m.Name, m.IsOfDrinkingAge, m.DrinkNotes)).ToList();
        if (meal is { Slot: MealSlot.Dinner })   // guests eat the dinner, and are gone before its leftovers are lunch
            table.AddRange((await db.DinnerGuestsAsync(meal.Date, meal.Date, ct: ct))
                .Select(g => new Drinker(g.Name, g.Preferences.IsOfDrinkingAge, g.Preferences.DrinkNotes, IsGuest: true)));
        return table;
    }
}
