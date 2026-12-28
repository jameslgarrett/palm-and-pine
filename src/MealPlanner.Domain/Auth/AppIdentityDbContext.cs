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
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<NotificationDevice>().HasIndex(d => d.Address).IsUnique();
        builder.Entity<NotificationDevice>().HasOne<AppUser>().WithMany().HasForeignKey(d => d.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<NotificationKey>().Property(k => k.Id).ValueGeneratedNever();
        builder.Entity<PasswordLink>().HasKey(l => l.UserId);
        builder.Entity<PasswordLink>().HasIndex(l => l.TokenHash).IsUnique();
        builder.Entity<PasswordLink>().HasOne<AppUser>().WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);

        // The log refers to nothing outside itself: what it says must stay when an account or a household is gone.
        builder.Entity<AuditEntry>(e =>
        {
            e.Property(a => a.Id).ValueGeneratedNever();
            e.HasIndex(a => a.SessionId);
            e.HasMany(a => a.Changes).WithOne().HasForeignKey(c => c.EntryId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<AuditChange>(e =>
        {
            e.ToTable("AuditChanges");
            e.Property(c => c.Id).ValueGeneratedNever();
            e.Property(c => c.Before).HasColumnType("jsonb");
            e.Property(c => c.After).HasColumnType("jsonb");
        });
    }
}
