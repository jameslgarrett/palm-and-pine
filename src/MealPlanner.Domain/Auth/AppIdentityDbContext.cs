using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.Domain.Auth;

/// <summary>
/// Identity tables live in their own context (separate from AppDbContext) so the tenant
/// query filter and domain migrations stay clean. Same Postgres database, separate history table.
/// </summary>
public sealed class AppIdentityDbContext(DbContextOptions<AppIdentityDbContext> options)
    : IdentityDbContext<AppUser>(options);
