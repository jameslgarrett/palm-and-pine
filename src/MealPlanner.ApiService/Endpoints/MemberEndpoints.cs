using System.Security.Claims;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using MealPlanner.Domain.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>The family members: what each of them eats and drinks, and the days they are away.</summary>
public static class MemberEndpoints
{
    /// <param name="IsOfDrinkingAge">21 or older. Left out, it stays as it is, and so do the notes.</param>
    public sealed record MemberDto(string Name, string? Email, string[] Likes, string[] Dislikes, string[] DietaryRestrictions,
        bool? IsOfDrinkingAge = null, string? DrinkNotes = null);
    public sealed record AwayDto(string Date);

    // The household member tied to the signed-in user in the active tenant (tenant query filter applies).
    internal static async Task<HouseholdMember?> CurrentMemberAsync(HttpContext ctx, AppDbContext db)
    {
        var uid = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
        return uid is null ? null : await MemberOfAccountAsync(db, uid);
    }

    /// <summary>The card of this account in the household that the request is about.</summary>
    internal static Task<HouseholdMember?> MemberOfAccountAsync(AppDbContext db, string account, CancellationToken ct = default) =>
        db.Members.FirstOrDefaultAsync(m => m.IdentityUserId == account, ct);

    /// <summary>Removes somebody from the household that the request is about, with the invitations they made.</summary>
    internal static async Task<IResult> RemoveAsync(AppDbContext db, Guid id, CancellationToken ct)
    {
        if (await db.Members.FindAsync([id], ct) is not { } member) return Results.NotFound();
        if (member.IdentityUserId is { } account)
            db.Invitations.RemoveRange(await db.Invitations.Where(i => i.CreatedByUserId == account).ToListAsync(ct));
        db.Members.Remove(member);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    public static IEndpointRouteBuilder MapMembers(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireHousehold();

        // ---- Family members (per-member preferences + away days) ----
        api.MapGet("/members", async (AppDbContext db, UserManager<AppUser> users) =>
        {
            var members = await db.Members.AsNoTracking().Include(m => m.AwayDays).OrderBy(m => m.Name).ToListAsync();
            var accounts = members.Select(m => m.IdentityUserId).OfType<string>().ToList();
            var emails = await users.Users.Where(u => accounts.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Email);
            var invited = await db.Invitations.Where(i => i.ExpiresAt > DateTimeOffset.UtcNow).ToDictionaryAsync(i => i.MemberId, i => i.ExpiresAt);
            return members.Select(m => new
            {
                m.Id, m.Name, m.Email, m.Likes, m.Dislikes, m.DietaryRestrictions, m.IsOfDrinkingAge, m.DrinkNotes,
                awayDays = m.AwayDays.Select(a => a.Date).OrderBy(d => d),
                signInEmail = m.IdentityUserId is { } account ? emails.GetValueOrDefault(account) : null,   // null: can't sign in
                invitedUntil = invited.TryGetValue(m.Id, out var until) ? until : (DateTimeOffset?)null,
            });
        });

        api.MapPost("/members", async (AppDbContext db, ITenantContext tenant, MemberDto dto) =>
        {
            if (tenant.TenantId is not { } tid) return Results.BadRequest("No tenant resolved.");
            var m = new HouseholdMember
            {
                TenantId = tid, Name = dto.Name, Email = dto.Email,
                Likes = [.. dto.Likes], Dislikes = [.. dto.Dislikes], DietaryRestrictions = [.. dto.DietaryRestrictions],
                IsOfDrinkingAge = dto.IsOfDrinkingAge ?? false, DrinkNotes = GuestWords.Tidy(dto.DrinkNotes, GuestWords.MaxNotesLength),
            };
            db.Members.Add(m);
            await db.SaveChangesAsync();
            return Results.Ok(new { m.Id });
        });

        api.MapPut("/members/{id:guid}", async (AppDbContext db, Guid id, MemberDto dto) =>
        {
            var m = await db.Members.FindAsync(id);
            if (m is null) return Results.NotFound();
            m.Name = dto.Name; m.Email = dto.Email;
            m.Likes = [.. dto.Likes]; m.Dislikes = [.. dto.Dislikes]; m.DietaryRestrictions = [.. dto.DietaryRestrictions];
            m.IsOfDrinkingAge = dto.IsOfDrinkingAge ?? m.IsOfDrinkingAge;
            m.DrinkNotes = dto.DrinkNotes is { } notes ? GuestWords.Tidy(notes, GuestWords.MaxNotesLength) : m.DrinkNotes;
            await db.SaveChangesAsync();
            return Results.Ok();
        });

        api.MapDelete("/members/{id:guid}", async (AppDbContext db, Guid id, CancellationToken ct) =>
        {
            // Only a member can invite, so without this nobody could get in again without a master admin.
            if (await db.Members.AnyAsync(m => m.Id == id && m.IdentityUserId != null, ct) && !await db.Members.AnyAsync(other => other.Id != id && other.IdentityUserId != null, ct))
                return Results.Problem("This is the only person who can sign in to the household.", statusCode: StatusCodes.Status409Conflict);
            return await RemoveAsync(db, id, ct);
        });

        api.MapPost("/members/{id:guid}/away", async (AppDbContext db, ITenantContext tenant, Guid id, AwayDto dto) =>
        {
            if (tenant.TenantId is not { } tid) return Results.BadRequest("No tenant resolved.");
            if (await db.Members.FindAsync(id) is null) return Results.NotFound();
            var date = DateOnly.Parse(dto.Date);
            if (!await db.MemberAwayDays.AnyAsync(a => a.MemberId == id && a.Date == date))
            {
                db.MemberAwayDays.Add(new MemberAwayDay { TenantId = tid, MemberId = id, Date = date });
                await db.SaveChangesAsync();
            }
            return Results.Ok();
        });

        api.MapDelete("/members/{id:guid}/away/{date}", async (AppDbContext db, Guid id, string date) =>
        {
            var d = DateOnly.Parse(date);
            var away = await db.MemberAwayDays.FirstOrDefaultAsync(a => a.MemberId == id && a.Date == d);
            if (away is not null) { db.MemberAwayDays.Remove(away); await db.SaveChangesAsync(); }
            return Results.NoContent();
        });

        return app;
    }
}
