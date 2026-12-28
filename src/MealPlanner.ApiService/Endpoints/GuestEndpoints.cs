using System.Security.Claims;
using MealPlanner.ApiService.MasterAdmin;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>
/// The people a household has over for dinner. The household keeps the list and says which evenings each one comes. A guest
/// gets a link of their own, which shows them their invitation and lets them say what they eat, without an account. A guest
/// who has an account can connect it, and then brings the preferences they keep in their own household.
/// </summary>
public static class GuestEndpoints
{
    private static readonly TimeSpan LinkLifetime = TimeSpan.FromDays(30);

    /// <param name="IsOfDrinkingAge">21 or older. Left out, it stays as it is, and so do the notes.</param>
    public sealed record GuestDto(string? Name, string[]? Likes, string[]? Dislikes, string[]? DietaryRestrictions,
        bool? IsOfDrinkingAge = null, string? DrinkNotes = null);
    public sealed record DinnerDto(string? Date);

    /// <summary>The secret from the link goes in the body, because addresses end up in logs.</summary>
    public sealed record LinkDto(string? Token);
    public sealed record LinkPreferencesDto(string? Token, string[]? Likes, string[]? Dislikes, string[]? DietaryRestrictions,
        bool? IsOfDrinkingAge = null, string? DrinkNotes = null);

    public static IEndpointRouteBuilder MapGuests(this IEndpointRouteBuilder app)
    {
        var guests = app.MapGroup("/api/guests").RequireHousehold();

        guests.MapGet("", async (AppDbContext db, IConfiguration cfg, CancellationToken ct) =>
        {
            var today = KitchenClock.Today(cfg[KitchenClock.Setting]);
            var all = await db.Guests.AsNoTracking().Include(g => g.Dinners).OrderBy(g => g.Name).ThenBy(g => g.Id).ToListAsync(ct);
            var counts = await db.GuestPreferencesAsync(all, ct);
            return all.Select(g => new
            {
                g.Id, g.Name, g.Likes, g.Dislikes, g.DietaryRestrictions, g.IsOfDrinkingAge, g.DrinkNotes,
                // What their own account says, which is what counts. The account itself is theirs, so nothing else of it is shown.
                ownProfile = counts[g.Id] is { FromAccount: true } own ? Shown(own) : null,
                connected = g.IdentityUserId is not null,
                dinners = g.Dinners.Where(d => d.Date >= today).Select(d => d.Date).Order(),
                invitedUntil = g.LinkExpiresAt > DateTimeOffset.UtcNow ? g.LinkExpiresAt : null,
            });
        });

        // Who is at the table on each evening, for the week's page.
        guests.MapGet("/at-dinner", async (AppDbContext db, DateOnly? from, DateOnly? to, CancellationToken ct) =>
            from is { } first && to is { } last
                ? Results.Ok((await db.DinnerGuestsAsync(first, last, ct: ct)).GroupBy(g => g.Date).Select(day => new { date = day.Key, names = day.Select(g => g.Name) }))
                : Results.BadRequest("Say from which day to which day."));

        guests.MapPost("", async (AppDbContext db, GuestDto dto, CancellationToken ct) =>
        {
            if (GuestWords.Tidy(dto.Name, GuestWords.MaxNameLength) is not { Length: > 0 } name) return Results.BadRequest("Name the guest.");
            var guest = new Guest { Name = name };
            Fill(guest, dto.Likes, dto.Dislikes, dto.DietaryRestrictions, dto.IsOfDrinkingAge, dto.DrinkNotes);
            db.Guests.Add(guest);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { guest.Id });
        });

        guests.MapPut("/{id:guid}", async (AppDbContext db, Guid id, GuestDto dto, CancellationToken ct) =>
        {
            if (await db.Guests.FirstOrDefaultAsync(g => g.Id == id, ct) is not { } guest) return Results.NotFound();
            if (GuestWords.Tidy(dto.Name, GuestWords.MaxNameLength) is not { Length: > 0 } name) return Results.BadRequest("Name the guest.");
            guest.Name = name;
            Fill(guest, dto.Likes, dto.Dislikes, dto.DietaryRestrictions, dto.IsOfDrinkingAge, dto.DrinkNotes);
            await db.SaveChangesAsync(ct);
            return Results.Ok();
        });

        guests.MapDelete("/{id:guid}", async (AppDbContext db, Guid id, CancellationToken ct) =>
            await db.Guests.Where(g => g.Id == id).ExecuteDeleteAsync(ct) > 0 ? Results.NoContent() : Results.NotFound());   // their evenings go with them

        guests.MapPost("/{id:guid}/dinners", async (AppDbContext db, Guid id, DinnerDto dto, CancellationToken ct) =>
        {
            if (!DateOnly.TryParse(dto.Date, out var date)) return Results.BadRequest("Bad date.");
            if (!await db.Guests.AnyAsync(g => g.Id == id, ct)) return Results.NotFound();
            if (!await db.GuestDinners.AnyAsync(d => d.GuestId == id && d.Date == date, ct))
            {
                db.GuestDinners.Add(new GuestDinner { GuestId = id, Date = date });
                await db.SaveChangesAsync(ct);
            }
            return Results.Ok();
        });

        guests.MapDelete("/{id:guid}/dinners/{date}", async (AppDbContext db, Guid id, DateOnly date, CancellationToken ct) =>
        {
            await db.GuestDinners.Where(d => d.GuestId == id && d.Date == date).ExecuteDeleteAsync(ct);
            return Results.NoContent();
        });

        // Make the guest's link. If there was one already, it stops working.
        guests.MapPost("/{id:guid}/link", async (AppDbContext db, IHostEnvironment env, IConfiguration config, Guid id, CancellationToken ct) =>
        {
            if (await db.Guests.FirstOrDefaultAsync(g => g.Id == id, ct) is not { } guest) return Results.NotFound();
            var token = SecretToken.New();
            (guest.LinkTokenHash, guest.LinkExpiresAt) = (SecretToken.Hash(token), DateTimeOffset.UtcNow + LinkLifetime);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { token, expiresAt = guest.LinkExpiresAt, lanHost = SecretLinks.LanHost(env), remoteAddress = SecretLinks.RemoteAddress(config) });
        }).OnlyTheOwner("make a link for a guest");

        guests.MapDelete("/{id:guid}/link", async (AppDbContext db, Guid id, CancellationToken ct) =>
        {
            if (await db.Guests.FirstOrDefaultAsync(g => g.Id == id, ct) is not { } guest) return Results.NotFound();
            (guest.LinkTokenHash, guest.LinkExpiresAt) = (null, null);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        // For whoever has a guest's link. No sign-in: the link is the key, and it opens this one guest's invitation only.
        var link = app.MapGroup("/api/guest-link");

        link.MapPost("/open", async (AppDbContext db, HttpContext ctx, IConfiguration cfg, LinkDto dto, CancellationToken ct) =>
            await FindAsync(db, dto.Token, ct) is { } guest ? Results.Ok(await InvitationAsync(db, guest, ctx, cfg, ct)) : NoLongerWorks());

        link.MapPut("/preferences", async (AppDbContext db, HttpContext ctx, IConfiguration cfg, LinkPreferencesDto dto, CancellationToken ct) =>
        {
            if (await FindAsync(db, dto.Token, ct) is not { } guest) return NoLongerWorks();
            Fill(guest, dto.Likes, dto.Dislikes, dto.DietaryRestrictions, dto.IsOfDrinkingAge, dto.DrinkNotes);
            await db.SaveChangesAsync(ct);
            return Results.Ok(await InvitationAsync(db, guest, ctx, cfg, ct));
        });

        // A guest who has an account brings what they keep about themselves at home. Only they can decide that.
        link.MapPost("/connect", async (AppDbContext db, HttpContext ctx, IConfiguration cfg, LinkDto dto, CancellationToken ct) =>
        {
            if (await FindAsync(db, dto.Token, ct) is not { } guest) return NoLongerWorks();
            var account = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!;
            if (await db.Members.IgnoreQueryFilters().AnyAsync(m => m.TenantId == guest.TenantId && m.IdentityUserId == account, ct))
                return Results.Problem("This account lives in this household, so it is no guest there.", statusCode: StatusCodes.Status409Conflict);
            guest.IdentityUserId = account;
            await db.SaveChangesAsync(ct);
            return Results.Ok(await InvitationAsync(db, guest, ctx, cfg, ct));
        }).RequireAuthorization().OnlyTheOwner("decide where their profile is used");

        link.MapPost("/disconnect", async (AppDbContext db, HttpContext ctx, IConfiguration cfg, LinkDto dto, CancellationToken ct) =>
        {
            if (await FindAsync(db, dto.Token, ct) is not { } guest) return NoLongerWorks();
            if (guest.IdentityUserId != ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)) return Results.Forbid();
            guest.IdentityUserId = null;
            await db.SaveChangesAsync(ct);
            return Results.Ok(await InvitationAsync(db, guest, ctx, cfg, ct));
        }).RequireAuthorization().OnlyTheOwner("decide where their profile is used");

        // Where somebody's own profile is used. A link ends after a while, and being able to stop this must not end with it.
        var guestOf = app.MapGroup("/api/me/guest-of").RequireAuthorization();

        guestOf.MapGet("", async (AppDbContext db, HttpContext ctx, CancellationToken ct) =>
        {
            var account = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!;
            return await db.Guests.IgnoreQueryFilters().Where(g => g.IdentityUserId == account)
                .Join(db.HouseholdsInUse, g => g.TenantId, h => h.Id, (g, h) => new { g.Id, household = h.Name }).OrderBy(g => g.household).ToListAsync(ct);
        });

        guestOf.MapDelete("/{id:guid}", async (AppDbContext db, HttpContext ctx, Guid id, CancellationToken ct) =>
        {
            var account = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!;
            return await db.Guests.IgnoreQueryFilters().Where(g => g.Id == id && g.IdentityUserId == account)
                .ExecuteUpdateAsync(g => g.SetProperty(x => x.IdentityUserId, (string?)null), ct) > 0 ? Results.NoContent() : Results.NotFound();
        }).OnlyTheOwner("decide where their profile is used");

        return app;
    }

    private static void Fill(Guest guest, string[]? likes, string[]? dislikes, string[]? dietaryRestrictions, bool? isOfDrinkingAge, string? drinkNotes)
    {
        (guest.Likes, guest.Dislikes, guest.DietaryRestrictions) = (GuestWords.Tidy(likes), GuestWords.Tidy(dislikes), GuestWords.Tidy(dietaryRestrictions));
        guest.IsOfDrinkingAge = isOfDrinkingAge ?? guest.IsOfDrinkingAge;
        if (drinkNotes is not null) guest.DrinkNotes = GuestWords.Tidy(drinkNotes, GuestWords.MaxNotesLength);
    }

    /// <summary>What a household and the guest see of what an account brings. Nothing else of that account is shown.</summary>
    private static object Shown(GuestPreferences own) =>
        new { own.Likes, own.Dislikes, own.DietaryRestrictions, own.IsOfDrinkingAge, own.DrinkNotes };

    /// <summary>The guest behind a link that works. Looks in every household, because whoever has the link is in none of them.</summary>
    private static async Task<Guest?> FindAsync(AppDbContext db, string? token, CancellationToken ct)
    {
        if (token?.Length != SecretToken.Length) return null;
        var hash = SecretToken.Hash(token);
        return await db.Guests.IgnoreQueryFilters().Include(g => g.Dinners)
            .FirstOrDefaultAsync(g => g.LinkTokenHash == hash && g.LinkExpiresAt > DateTimeOffset.UtcNow
                && db.HouseholdsInUse.Any(h => h.Id == g.TenantId), ct);
    }

    /// <summary>What a guest sees of the household: its name, the evenings they are expected, and what it knows about them.</summary>
    private static async Task<object> InvitationAsync(AppDbContext db, Guest guest, HttpContext ctx, IConfiguration cfg, CancellationToken ct)
    {
        var today = KitchenClock.Today(cfg[KitchenClock.Setting]);
        var counts = (await db.GuestPreferencesAsync([guest], ct))[guest.Id];
        return new
        {
            household = await db.Households.AsNoTracking().Where(h => h.Id == guest.TenantId).Select(h => h.Name).FirstAsync(ct),
            guest.Name,
            dinners = guest.Dinners.Where(d => d.Date >= today).Select(d => d.Date).Order(),
            guest.Likes, guest.Dislikes, guest.DietaryRestrictions, guest.IsOfDrinkingAge, guest.DrinkNotes,
            ownProfile = counts.FromAccount ? Shown(counts) : null,
            connected = guest.IdentityUserId is not null,
            // Whether the account that is signed in here is the one that is connected. Never whose account it is.
            connectedToYou = guest.IdentityUserId is { } account && account == ctx.User.FindFirstValue(ClaimTypes.NameIdentifier),
        };
    }

    /// <summary>The same answer for an expired, cancelled, replaced or made-up link, so it gives nothing away.</summary>
    private static IResult NoLongerWorks() =>
        Results.Problem("This link no longer works.", statusCode: StatusCodes.Status404NotFound);
}
