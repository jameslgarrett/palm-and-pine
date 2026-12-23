using Aspire.Hosting.ApplicationModel;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Seeding;

namespace MealPlanner.UnitTests;

/// <summary>Which of the things somebody asked for belong on a week's list. The rule is a query, so it needs a real database.</summary>
public sealed class NeededItemTests(EmptyDatabase database) : IClassFixture<EmptyDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The real app's database has a volume, with a household's plans in it. These tests must never open that one.</summary>
    [Fact]
    public void Only_an_empty_database_is_started()
    {
        Assert.Equal(["mealplannerdb", "postgres"], database.Resources.Select(r => r.Name).Order());
        Assert.DoesNotContain(database.Resources, r => r.Annotations.OfType<ContainerMountAnnotation>().Any());
    }

    [Fact]
    public async Task What_someone_needs_is_on_the_list_of_their_own_household_only()
    {
        var (mine, other) = (await database.SeedAsync(Scenario.PlannedWeek), await database.SeedAsync(Scenario.PlannedWeek));

        await using var db = await database.OpenAsync(mine);
        db.NeededItems.Add(new NeededItem { Name = "Milk" });
        await db.SaveChangesAsync(Ct);

        Assert.Equal("Milk", Assert.Single(await db.NeededItemsForListAsync(mine.WeekStart)).Name);
        await using var theirs = await database.OpenAsync(other);
        Assert.Empty(await theirs.NeededItemsForListAsync(other.WeekStart));
    }

    [Fact]
    public async Task What_was_ordered_is_not_on_the_list_again()
    {
        var mine = await database.SeedAsync(Scenario.PlannedWeek);
        await using var db = await database.OpenAsync(mine);
        db.NeededItems.AddRange(new NeededItem { Name = "Milk", Status = NeededItemStatus.Ordered }, new NeededItem { Name = "Eggs" });
        await db.SaveChangesAsync(Ct);

        Assert.Equal("Eggs", Assert.Single(await db.NeededItemsForListAsync(mine.WeekStart)).Name);
    }
}
