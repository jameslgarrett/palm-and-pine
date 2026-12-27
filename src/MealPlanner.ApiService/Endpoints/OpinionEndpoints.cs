using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>What everybody thought of a dinner. The planner brings back what they would have again, and leaves out what they wouldn't.</summary>
public static class OpinionEndpoints
{
    private const int MostDays = 31;

    /// <param name="Verdict">Null takes back what was said.</param>
    public sealed record OpinionDto(Verdict? Verdict);

    public static IEndpointRouteBuilder MapOpinions(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireHousehold();

        // The dinners of these days that whoever asks was home for, with what they said. The household comes before what's wrong with the days.
        api.MapGet("/how-was-it", async (AppDbContext db, HttpContext ctx, IConfiguration cfg, DateOnly? from, DateOnly? to, CancellationToken ct) =>
        {
            if (from is not { } first || to is not { } last || last < first || last.DayNumber - first.DayNumber >= MostDays) return Problem($"Ask for 1 to {MostDays} days.");
            if (await MemberEndpoints.CurrentMemberAsync(ctx, db) is not { } me) return Results.Ok(Array.Empty<HowWasIt>());
            me = await db.Members.AsNoTracking().Include(m => m.AwayDays).FirstAsync(m => m.Id == me.Id, ct);
            var meals = await db.MealPlanEntries.AsNoTracking().Where(e => e.Date >= first && e.Date <= last).ToListAsync(ct);
            var recipes = meals.Select(m => m.RecipeId).ToHashSet();
            var said = await db.RecipeOpinions.AsNoTracking().Where(o => o.MemberId == me.Id && recipes.Contains(o.RecipeId)).ToListAsync(ct);
            var notCooked = (await db.CookedDays.AsNoTracking().Where(c => !c.WasCooked && c.Date >= first && c.Date <= last).ToListAsync(ct)).Select(c => (c.RecipeId, c.Date)).ToHashSet();
            var dinnerTime = await db.Profiles.Select(p => (TimeOnly?)p.DinnerTime).FirstOrDefaultAsync(ct) ?? HouseholdProfile.UsualDinnerTime;
            var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, KitchenClock.Zone(cfg[KitchenClock.Setting])).DateTime;
            return Results.Ok(HowWasIt.For(me, meals, said, notCooked, now, dinnerTime));
        });

        // Everybody in the household, also who didn't say anything yet.
        api.MapGet("/recipes/{id:guid}/opinions", async (AppDbContext db, HttpContext ctx, Guid id, CancellationToken ct) =>
        {
            if (!await db.Recipes.AnyAsync(r => r.Id == id, ct)) return Results.NotFound();
            var me = await MemberEndpoints.CurrentMemberAsync(ctx, db);
            var said = await db.RecipeOpinions.AsNoTracking().Where(o => o.RecipeId == id).ToDictionaryAsync(o => o.MemberId, ct);
            var members = await db.Members.AsNoTracking().OrderBy(m => m.Name).ThenBy(m => m.Id).Select(m => new { m.Id, m.Name }).ToListAsync(ct);
            return Results.Ok(members.OrderBy(m => m.Id != me?.Id).Select(m => new { memberId = m.Id, m.Name, isYou = m.Id == me?.Id, said.GetValueOrDefault(m.Id)?.Verdict }));
        });

        api.MapPut("/recipes/{id:guid}/opinions/mine", async (AppDbContext db, HttpContext ctx, IConfiguration cfg, Guid id, OpinionDto dto, CancellationToken ct) =>
            await MemberEndpoints.CurrentMemberAsync(ctx, db) is { } me ? await SayAsync(db, cfg, id, me.Id, dto.Verdict, ct) : Problem("You aren't one of this household's family members."));

        // For somebody else, such as a child without a sign-in.
        api.MapPut("/recipes/{id:guid}/opinions/{memberId:guid}", async (AppDbContext db, IConfiguration cfg, Guid id, Guid memberId, OpinionDto dto, CancellationToken ct) =>
            await db.Members.AnyAsync(m => m.Id == memberId, ct) ? await SayAsync(db, cfg, id, memberId, dto.Verdict, ct) : Results.NotFound());

        return app;
    }

    private static async Task<IResult> SayAsync(AppDbContext db, IConfiguration cfg, Guid recipe, Guid member, Verdict? verdict, CancellationToken ct)
    {
        if (!await db.Recipes.AnyAsync(r => r.Id == recipe, ct)) return Results.NotFound();
        if (verdict is { } unknown && !Enum.IsDefined(unknown)) return Problem("Say again, fine or not again.");
        var opinion = await db.RecipeOpinions.FirstOrDefaultAsync(o => o.RecipeId == recipe && o.MemberId == member, ct);
        if (verdict is not { } said)
        {
            if (opinion is not null) db.RecipeOpinions.Remove(opinion);
        }
        else
        {
            if (opinion is null) db.RecipeOpinions.Add(opinion = new() { RecipeId = recipe, MemberId = member });
            (opinion.Verdict, opinion.Date) = (said, KitchenClock.Today(cfg[KitchenClock.Setting]));
        }
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static IResult Problem(string why) => Results.Problem(why, statusCode: StatusCodes.Status400BadRequest);
}
