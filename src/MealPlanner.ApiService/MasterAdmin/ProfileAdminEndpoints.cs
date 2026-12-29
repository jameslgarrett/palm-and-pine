using MealPlanner.ApiService.Endpoints;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.MasterAdmin;

/// <summary>
/// The profile of every account, for the master admin: also of somebody in no household, and of another master admin. It is what
/// its owner changes under Your Profile, and the same code saves it. How they sign in is not in here, and neither is what is for
/// them to decide (where they are a dinner guest) or belongs to one device (notifications).
/// </summary>
public static class ProfileAdminEndpoints
{
    public static IEndpointRouteBuilder MapProfileAdmin(this IEndpointRouteBuilder app)
    {
        var all = app.MapGroup("/api/admin/accounts").RequireMasterAdmin();

        all.MapGet("", async (AppDbContext db, UserManager<AppUser> users, CancellationToken ct) =>
        {
            var accounts = await users.Users.AsNoTracking().OrderBy(u => u.Email).Select(u => new { u.Id, u.Email, u.FirstName, u.LastName, u.PhotoBase64, u.IsAdmin }).ToListAsync(ct);
            var households = (await Memberships(db).ToListAsync(ct)).ToLookup(m => m.Account, m => m.Household);
            return accounts.Select(u => new
            {
                u.Id, u.Email, u.FirstName, u.LastName, photo = u.PhotoBase64, isMasterAdmin = u.IsAdmin,
                households = households[u.Id].Select(h => new { h.Id, h.Name, h.OutOfUseSince }),
            });
        });

        // The account alone. What they eat, what they drink and their reminders are on a card in each of their households.
        var one = all.MapGroup("/{account}");
        one.MapGet("", (AppDbContext db, UserManager<AppUser> users, string account, CancellationToken ct) => ShowAsync(db, users, account, null, ct));
        one.MapPut("", (AppDbContext db, UserManager<AppUser> users, string account, AccountEndpoints.MeUpdateDto dto) => SaveAsync(db, users, account, null, dto))
            .Logged("Changed somebody’s profile");

        one.MapPut("/photo", async (UserManager<AppUser> users, string account, AccountEndpoints.PhotoDto dto) =>
            await AccountEndpoints.SavePhotoAsync(users, (await users.FindByIdAsync(account))!, dto.Photo ?? "")).Logged("Changed somebody’s profile photo");
        one.MapDelete("/photo", async (UserManager<AppUser> users, string account) =>
            await AccountEndpoints.SavePhotoAsync(users, (await users.FindByIdAsync(account))!, null)).Logged("Removed somebody’s profile photo");

        var there = one.MapGroup("/households/{household}");
        there.MapGet("", async (AppDbContext db, UserManager<AppUser> users, string account, string household, CancellationToken ct) =>
            await MemberEndpoints.MemberOfAccountAsync(db, account, ct) is { } card ? await ShowAsync(db, users, account, card, ct) : Results.NotFound());
        there.MapPut("", async (AppDbContext db, UserManager<AppUser> users, string account, string household, AccountEndpoints.MeUpdateDto dto, CancellationToken ct) =>
            await MemberEndpoints.MemberOfAccountAsync(db, account, ct) is { } card ? await SaveAsync(db, users, account, card, dto) : Results.NotFound())
            .Logged("Changed somebody’s profile");

        there.MapGet("/reminders", async (AppDbContext db, string account, string household, CancellationToken ct) =>
            await ReminderEndpoints.ShowAsync(db, await MemberEndpoints.MemberOfAccountAsync(db, account, ct), ct));
        there.MapPut("/reminders", async (AppDbContext db, string account, string household, ReminderEndpoints.Reminders wish, CancellationToken ct) =>
            await ReminderEndpoints.SaveAsync(db, await MemberEndpoints.MemberOfAccountAsync(db, account, ct), wish, ct))
            .Logged("Changed somebody’s reminders");

        return app;
    }

    private sealed class Membership
    {
        public required string Account { get; init; }
        public required Household Household { get; init; }
    }

    /// <summary>Who is in which household, also in one that is out of use.</summary>
    private static IQueryable<Membership> Memberships(AppDbContext db) =>
        db.Members.IgnoreQueryFilters().AsNoTracking().Where(m => m.IdentityUserId != null)
            .Join(db.Households.AsNoTracking(), m => m.TenantId, h => h.Id, (m, h) => new Membership { Account = m.IdentityUserId!, Household = h })
            .OrderBy(m => m.Household.Name);

    // RequireMasterAdmin has looked the account up already, so it is there.
    private static async Task<IResult> ShowAsync(AppDbContext db, UserManager<AppUser> users, string account, HouseholdMember? card, CancellationToken ct)
    {
        var user = (await users.FindByIdAsync(account))!;
        var households = await Memberships(db).Where(m => m.Account == account).ToListAsync(ct);
        return Results.Ok(new
        {
            user.Id, photo = user.PhotoBase64, isMasterAdmin = user.IsAdmin,
            households = households.Select(m => new { m.Household.Id, m.Household.Name, m.Household.OutOfUseSince }),
            profile = AccountEndpoints.Shown(user, card),
        });
    }

    private static async Task<IResult> SaveAsync(AppDbContext db, UserManager<AppUser> users, string account, HouseholdMember? card, AccountEndpoints.MeUpdateDto dto)
    {
        var user = (await users.FindByIdAsync(account))!;
        return AccountEndpoints.ChangesEmail(user, dto)
            ? Results.Problem($"Only {user.Email} can change the email they sign in with.", statusCode: StatusCodes.Status403Forbidden)
            : await AccountEndpoints.SaveAsync(users, db, user, card, dto);
    }
}
