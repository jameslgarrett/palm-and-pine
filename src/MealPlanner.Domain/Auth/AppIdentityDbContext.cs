using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.Domain.Auth;

/// <summary>
/// Identity tables live in their own context (separate from AppDbContext) so the tenant
/// query filter and domain migrations stay clean. Same Postgres database, separate history table.
/// </summary>
public sealed class AppIdentityDbContext(DbContextOptions<AppIdentityDbContext> options)
    : IdentityDbContext<AppUser>(options)
{
    public DbSet<NotificationDevice> NotificationDevices => Set<NotificationDevice>();
    public DbSet<NotificationKey> NotificationKeys => Set<NotificationKey>();
    public DbSet<PasswordLink> PasswordLinks => Set<PasswordLink>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<NotificationDevice>().HasIndex(d => d.Address).IsUnique();
        builder.Entity<NotificationDevice>().HasOne<AppUser>().WithMany().HasForeignKey(d => d.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<NotificationKey>().Property(k => k.Id).ValueGeneratedNever();
        builder.Entity<PasswordLink>().HasKey(l => l.UserId);
        builder.Entity<PasswordLink>().HasIndex(l => l.TokenHash).IsUnique();
        builder.Entity<PasswordLink>().HasOne<AppUser>().WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
