using System.Security.Claims;
using MealPlanner.ApiService.Shopping;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Seeding;
using Microsoft.AspNetCore.Authentication;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>A week's grocery list, and shopping for it together: who gets what, what is in the cart, and live updates.</summary>
public static class ShoppingEndpoints
{
    public sealed record HaveDto(Guid LineId, bool AlreadyHave);
    public sealed record GotDto(Guid LineId, bool Got);
    public sealed record RemovedDto(Guid LineId, bool Removed);
    public sealed record ClaimDto(Guid[]? LineIds, bool Claimed, bool TakeOver = false);

    public static IEndpointRouteBuilder MapShopping(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/plans/{id:guid}/shopping-list").RequireHousehold();

        // The list as the plan is now, or started over.
        group.MapGet("", [SeedWith(Scenario.PlannedWeek)] async (AppDbContext db, SharedShoppingList list, ShoppingListUpdates updates, HttpContext ctx, Guid id, bool? rebuild) =>
        {
            if (await ApiEndpoints.GetOrBuildShoppingListAsync(db, id, rebuild == true) is null) return Results.NotFound();
            if (rebuild == true) updates.Changed(id);
            return Results.Ok(await list.ReadAsync(id, UserId(ctx)));
        });

        // The list, and again each time somebody changes it (server-sent events). It stays open, but not longer than the
        // sign-in it was asked with.
        group.MapGet("/live", async (AppDbContext db, SharedShoppingList list, IHostApplicationLifetime app, HttpContext ctx, Guid id) =>
        {
            if (await ApiEndpoints.GetOrBuildShoppingListAsync(db, id, rebuild: false) is null) return Results.NotFound();
            var signIn = ctx.Features.Get<IAuthenticateResultFeature>()?.AuthenticateResult?.Properties;
            return TypedResults.ServerSentEvents(list.WatchAsync(id, UserId(ctx), signIn?.ExpiresUtc ?? DateTimeOffset.UtcNow.AddHours(1), app.ApplicationStopping));
        });

        // Order: it is at home already, so it doesn't have to be bought.
        group.MapPut("/have", async (SharedShoppingList list, Guid id, HaveDto dto) =>
            await list.SetHaveAsync(id, dto.LineId, dto.AlreadyHave) ? Results.Ok(new { id = dto.LineId, dto.AlreadyHave }) : Results.NotFound());

        // Groceries: this person got it, or it has to be bought after all.
        group.MapPut("/got", async (AppDbContext db, SharedShoppingList list, HttpContext ctx, Guid id, GotDto dto) =>
            await list.SetHaveAsync(id, dto.LineId, dto.Got, (await ApiEndpoints.CurrentMemberAsync(ctx, db))!.Id)
                ? Results.Ok(await list.ReadAsync(id, UserId(ctx))) : Results.NotFound());

        // Groceries: this person will get these, or won't after all.
        group.MapPut("/claims", async (AppDbContext db, SharedShoppingList list, HttpContext ctx, Guid id, ClaimDto dto) =>
        {
            var me = (await ApiEndpoints.CurrentMemberAsync(ctx, db))!.Id;
            var lineIds = dto.LineIds ?? [];
            return await (dto.Claimed ? list.ClaimAsync(id, lineIds, me, dto.TakeOver) : list.ReleaseAsync(id, lineIds, me))
                ? Results.Ok(await list.ReadAsync(id, UserId(ctx))) : Results.NotFound();
        });

        // Groceries: nobody has to buy it this week, or somebody has to after all.
        group.MapPut("/removed", async (AppDbContext db, SharedShoppingList list, HttpContext ctx, Guid id, RemovedDto dto) =>
            await list.SetRemovedAsync(id, dto.LineId, dto.Removed, (await ApiEndpoints.CurrentMemberAsync(ctx, db))!.Id)
                ? Results.Ok(await list.ReadAsync(id, UserId(ctx))) : Results.NotFound());

        return app;
    }

    private static string UserId(HttpContext ctx) => ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!;
}
