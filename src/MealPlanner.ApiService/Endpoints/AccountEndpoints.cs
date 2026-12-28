using System.Security.Claims;
using MealPlanner.ApiService.MasterAdmin;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using MealPlanner.Domain.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>The signed-in person's own account, which works without a household.</summary>
public static class AccountEndpoints
{
    public sealed record PhotoDto(string? Photo);
    /// <param name="IsOfDrinkingAge">21 or older, for their own card under Family Members. Left out, it stays as it is, and so do the notes.</param>
    /// <param name="Likes">What they like to eat, for the same card. Left out, it stays as it is, and so do the other two lists.</param>
    public sealed record MeUpdateDto(string? FirstName, string? LastName, string? Email, bool? IsOfDrinkingAge = null, string? DrinkNotes = null,
        string[]? Likes = null, string[]? Dislikes = null, string[]? DietaryRestrictions = null);

    /// <summary>
    /// What Your Profile shows of the signed-in person's own card: whether they are 21, and their drink notes. It is the card
    /// in this household, the one Family Members shows. Null: no household, so no card.
    /// </summary>
    private static object? OwnDrinks(HouseholdMember? card) => card is null ? null : new { card.IsOfDrinkingAge, card.DrinkNotes };

    /// <summary>The same for what they eat: the three lists of that card, which the planner goes by on the days they are home.</summary>
    private static object? OwnFood(HouseholdMember? card) => card is null ? null : new { card.Likes, card.Dislikes, card.DietaryRestrictions };

    /// <summary>A list as somebody typed it, without the empty places. Left out, it stays as it is.</summary>
    private static List<string> Typed(string[]? words, List<string> asItIs) =>
        words is null ? asItIs : [.. words.Select(w => (w ?? "").Trim()).Where(w => w.Length > 0)];

    public static IEndpointRouteBuilder MapAccount(this IEndpointRouteBuilder app)
    {
        var account = app.MapGroup("/api").RequireAuthorization();

        account.MapGet("/me", async (ITenantContext tenant, HttpContext ctx, UserManager<AppUser> users, AppDbContext db) =>
        {
            var userId = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var user = userId is null ? null : await users.FindByIdAsync(userId);
            var card = await MemberEndpoints.CurrentMemberAsync(ctx, db);
            return Results.Ok(new
            {
                tenantId = tenant.TenantId,
                authenticated = ctx.User.Identity?.IsAuthenticated ?? false,
                email = user?.Email ?? ctx.User.Identity?.Name,
                photo = user?.PhotoBase64,
                isAdmin = user?.IsAdmin ?? false,
                firstName = user?.FirstName,
                lastName = user?.LastName,
                drinks = OwnDrinks(card),
                food = OwnFood(card),
                // Theirs too, but nobody can open them now. Someone who has no other one hears why the app is empty.
                outOfUse = userId is null ? [] : await db.Households.Where(h => h.OutOfUseSince != null
                    && db.Members.IgnoreQueryFilters().Any(m => m.TenantId == h.Id && m.IdentityUserId == userId)).OrderBy(h => h.Name).Select(h => h.Name).ToListAsync(),
            });
        });

        // Update the signed-in user's own profile: name + email, and what they eat and drink.
        account.MapPut("/me", async (HttpContext ctx, UserManager<AppUser> users, AppDbContext db, AuditContext audit, MeUpdateDto dto) =>
        {
            var userId = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userId is null) return Results.Unauthorized();
            var user = await users.FindByIdAsync(userId);
            if (user is null) return Results.NotFound();

            // The email is what they sign in with. Looked at first, so nothing else is saved either.
            var newEmail = dto.Email?.Trim();
            var hasNewEmail = !string.IsNullOrWhiteSpace(newEmail) && !string.Equals(newEmail, user.Email, StringComparison.OrdinalIgnoreCase);
            if (hasNewEmail && audit is { IsAsSomebodyElse: true, Entry: { } entry }) return SignedInAs.NotTheOwner(entry);

            user.FirstName = string.IsNullOrWhiteSpace(dto.FirstName) ? null : dto.FirstName.Trim();
            user.LastName = string.IsNullOrWhiteSpace(dto.LastName) ? null : dto.LastName.Trim();
            var updateResult = await users.UpdateAsync(user);
            if (!updateResult.Succeeded) return Results.BadRequest(updateResult.Errors.Select(e => e.Description));

            // Kept in one place: their own card, where the rest of the household sees it, the week is planned from and the
            // drinks are chosen from.
            var card = await MemberEndpoints.CurrentMemberAsync(ctx, db);
            if (card is not null)
            {
                card.IsOfDrinkingAge = dto.IsOfDrinkingAge ?? card.IsOfDrinkingAge;
                card.DrinkNotes = dto.DrinkNotes is { } notes ? GuestWords.Tidy(notes, GuestWords.MaxNotesLength) : card.DrinkNotes;
                (card.Likes, card.Dislikes, card.DietaryRestrictions) =
                    (Typed(dto.Likes, card.Likes), Typed(dto.Dislikes, card.Dislikes), Typed(dto.DietaryRestrictions, card.DietaryRestrictions));
                await db.SaveChangesAsync();   // nothing, when everything was left out
            }

            if (hasNewEmail)
            {
                var setEmail = await users.SetEmailAsync(user, newEmail);
                if (!setEmail.Succeeded) return Results.BadRequest(setEmail.Errors.Select(e => e.Description));
                await users.SetUserNameAsync(user, newEmail);   // username == email in this app
                await users.UpdateAsync(user);
            }
            return Results.Ok(new { user.FirstName, user.LastName, user.Email, drinks = OwnDrinks(card), food = OwnFood(card) });
        });

        account.MapPut("/me/photo", async (HttpContext ctx, UserManager<AppUser> users, PhotoDto dto) =>
        {
            var userId = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userId is null) return Results.Unauthorized();
            var user = await users.FindByIdAsync(userId);
            if (user is null) return Results.NotFound();
            var (photo, problem) = dto.Photo is null ? (null, null) : ProfilePhoto.Ready(dto.Photo);
            if (problem is not null) return Results.Problem(problem, statusCode: StatusCodes.Status400BadRequest);
            user.PhotoBase64 = photo;
            await users.UpdateAsync(user);
            return Results.Ok();
        });

        // Households the signed-in user belongs to (for the tenant switcher).
        account.MapGet("/my-tenants", async (AppDbContext db, ITenantContext tenant, HttpContext ctx) =>
        {
            var userId = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userId is null) return Results.Ok(Array.Empty<object>());

            var tenantIds = await db.Members.IgnoreQueryFilters()
                .Where(m => m.IdentityUserId == userId).Select(m => m.TenantId).Distinct().ToListAsync();

            var households = await db.Households.IgnoreQueryFilters()
                .Where(h => tenantIds.Contains(h.Id) && h.OutOfUseSince == null)
                .OrderBy(h => h.Name)
                .Select(h => new { h.Id, h.Name, h.Subdomain, isActive = tenant.TenantId == h.Id })
                .ToListAsync();

            return Results.Ok(households);
        });

        return app;
    }
}
