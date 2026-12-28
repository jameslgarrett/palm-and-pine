using System.Globalization;
using System.Text;
using MealPlanner.ApiService.Endpoints;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.MasterAdmin;

/// <summary>
/// Every household, for the master admin: adding one, its name, its members and their invitations, and taking it out of use.
/// Nothing here deletes a household. Out of use, nobody can open it, and it is all there when it is put back.
/// </summary>
public static class HouseholdAdminEndpoints
{
    private const int LongestName = 100;

    /// <summary><see cref="DbInitializer"/> fills the household with this short name with sample recipes.</summary>
    private const string SampleHousehold = "demo";

    /// <param name="Member">The first person in it. They get an invitation, because without one nobody could ever get in.</param>
    public sealed record NewHouseholdDto(string? Name, string? Member);
    public sealed record NameDto(string? Name);

    public static IEndpointRouteBuilder MapHouseholdAdmin(this IEndpointRouteBuilder app)
    {
        var all = app.MapGroup("/api/admin/households").RequireMasterAdmin();

        all.MapGet("", async (AppDbContext db, UserManager<AppUser> users, CancellationToken ct) =>
        {
            var households = await db.Households.AsNoTracking().OrderBy(h => h.Name).ThenBy(h => h.Id).ToListAsync(ct);
            var members = await db.Members.IgnoreQueryFilters().AsNoTracking().OrderBy(m => m.Name).ThenBy(m => m.Id)
                .Select(m => new { m.Id, m.TenantId, m.Name, m.IdentityUserId }).ToListAsync(ct);
            var accounts = await users.Users.Select(u => new { u.Id, u.Email, u.IsAdmin }).ToDictionaryAsync(u => u.Id, ct);
            var invited = await db.Invitations.IgnoreQueryFilters().Where(i => i.ExpiresAt > DateTimeOffset.UtcNow).ToDictionaryAsync(i => i.MemberId, i => i.ExpiresAt, ct);

            var byHousehold = members.ToLookup(m => m.TenantId);
            return households.Select(h => new
            {
                h.Id, h.Name, h.Subdomain, h.OutOfUseSince,
                members = byHousehold[h.Id].Select(m =>
                {
                    var account = m.IdentityUserId is { } id ? accounts.GetValueOrDefault(id) : null;
                    return new
                    {
                        m.Id, m.Name, accountId = account?.Id, signInEmail = account?.Email, isMasterAdmin = account?.IsAdmin ?? false,
                        invitedUntil = invited.TryGetValue(m.Id, out var until) ? until : (DateTimeOffset?)null,
                    };
                }),
            });
        });

        all.MapPost("", async (AppDbContext db, AuditLog log, UserManager<AppUser> users, TenantContext tenant, HttpContext http, IHostEnvironment env, IConfiguration config, NewHouseholdDto dto, CancellationToken ct) =>
        {
            if (Name(dto.Name) is not { } name) return Results.Problem("Give the household a name.", statusCode: StatusCodes.Status400BadRequest);
            if (Name(dto.Member) is not { } first) return Results.Problem("Say who the first person in it is.", statusCode: StatusCodes.Status400BadRequest);

            var household = new Household { Name = name, Subdomain = await ShortNameAsync(db, name, ct) };
            var member = new HouseholdMember { TenantId = household.Id, Name = first };
            var admin = (await users.GetUserAsync(http.User))!;
            await log.WriteAsync(new() { ActorId = admin.Id, Actor = admin.Email, HouseholdId = household.Id, Household = name, What = "Added a household" }, ct);

            db.Households.Add(household);
            db.Members.Add(member);
            await db.SaveChangesAsync(ct);
            tenant.SetTenant(household.Id);
            return await InvitationEndpoints.InviteAsync(db, http, env, config, member.Id, ct);
        }).NotLogged();   // it writes its own entry, which has the new household's name

        var one = all.MapGroup("/{household}");

        one.MapPut("", async (AppDbContext db, Guid household, NameDto dto, CancellationToken ct) =>
        {
            if (Name(dto.Name) is not { } name) return Results.Problem("Give the household a name.", statusCode: StatusCodes.Status400BadRequest);
            (await db.Households.FirstAsync(h => h.Id == household, ct)).Name = name;   // its short name stays: devices remember that
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).Logged("Renamed a household");

        one.MapPut("/out-of-use", async (AppDbContext db, TimeProvider time, Guid household, CancellationToken ct) =>
        {
            (await db.Households.FirstAsync(h => h.Id == household, ct)).OutOfUseSince ??= time.GetUtcNow();
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).Logged("Took a household out of use");

        one.MapDelete("/out-of-use", async (AppDbContext db, Guid household, CancellationToken ct) =>
        {
            (await db.Households.FirstAsync(h => h.Id == household, ct)).OutOfUseSince = null;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).Logged("Put a household back in use");

        one.MapPost("/members", async (AppDbContext db, Guid household, NameDto dto, CancellationToken ct) =>
        {
            if (Name(dto.Name) is not { } name) return Results.Problem("Give this person a name.", statusCode: StatusCodes.Status400BadRequest);
            var member = new HouseholdMember { TenantId = household, Name = name };
            db.Members.Add(member);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { member.Id });
        }).Logged("Added a member to a household");

        // Also the last one who can sign in, unlike in the household itself: a master admin can always invite somebody again.
        one.MapDelete("/members/{id:guid}", (AppDbContext db, Guid id, CancellationToken ct) => MemberEndpoints.RemoveAsync(db, id, ct))
            .Logged("Removed a member from a household");

        one.MapPost("/members/{id:guid}/invitation", async (AppDbContext db, HttpContext http, IHostEnvironment env, IConfiguration config, Guid household, Guid id, CancellationToken ct) =>
            await db.HouseholdsInUse.AnyAsync(h => h.Id == household, ct) ? await InvitationEndpoints.InviteAsync(db, http, env, config, id, ct)
                : Results.Problem("This household is out of use, so nobody can join it. Put it back in use first.", statusCode: StatusCodes.Status409Conflict))
            .Logged("Invited a member to sign in");

        one.MapDelete("/members/{id:guid}/invitation", (AppDbContext db, Guid id, CancellationToken ct) => InvitationEndpoints.CancelAsync(db, id, ct))
            .Logged("Cancelled an invitation");

        return app;
    }

    private static string? Name(string? typed) => typed?.Trim() is { Length: > 0 and <= LongestName } name ? name : null;

    /// <summary>The name in small letters without accents, as in "garcia-family", with a number when another household has it.</summary>
    private static async Task<string> ShortNameAsync(AppDbContext db, string name, CancellationToken ct)
    {
        var plain = new StringBuilder();
        foreach (var letter in name.Normalize(NormalizationForm.FormD).ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(letter)) plain.Append(letter);
            else if (char.GetUnicodeCategory(letter) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.OtherPunctuation or UnicodeCategory.FinalQuotePunctuation) && plain is { Length: > 0 } && plain[^1] != '-')
                plain.Append('-');
        }
        var wanted = plain.ToString().Trim('-') is { Length: > 0 } some ? some[..Math.Min(some.Length, 40)].Trim('-') : "household";
        var taken = (await db.Households.Where(h => h.Subdomain.StartsWith(wanted)).Select(h => h.Subdomain).ToListAsync(ct)).Append(SampleHousehold).ToHashSet();
        return Enumerable.Range(1, int.MaxValue).Select(n => n == 1 ? wanted : $"{wanted}-{n}").First(free => !taken.Contains(free));
    }
}
