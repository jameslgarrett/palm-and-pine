using MealPlanner.Domain.Data;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.UnitTests;

/// <summary>Recipes saved by an earlier version get the right protein when the app is updated, unless somebody chose another.</summary>
public sealed class SavedProteinTests(EmptyDatabase database) : IClassFixture<EmptyDatabase>
{
    private const int ClaudeDesktop = 0, Form = 1, Planned = 2;   // RecipeOrigin.Manual, Custom and WebCaptured

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Proteins_the_old_rule_got_wrong_are_corrected()
    {
        await using var db = await database.OpenAsItWasAsync("ShopTogether");
        await SaveAsync(db, "Classic Hamburgers", "Pork", Planned, "Ground meat", "Buns");
        await SaveAsync(db, "Grilled Eggplant", "Egg", Planned, "Eggplant", "Olive oil");
        await SaveAsync(db, "Veggie Chili", "Egg", Planned, "Kidney beans");
        await SaveAsync(db, "Baked Apples", "Pork", Planned, "Graham crackers");
        await SaveAsync(db, "Pasta Puttanesca", "Vegetarian", Planned, "Anchovies", "Capers");
        await SaveAsync(db, "Hamburger Soup", "Pork", Form, "Chicken broth");                      // the form goes by the name first

        await db.Database.MigrateAsync(Ct);

        Assert.Equal(new()
        {
            ["Classic Hamburgers"] = "Beef", ["Grilled Eggplant"] = "Vegetarian", ["Veggie Chili"] = "Vegetarian",
            ["Baked Apples"] = "Vegetarian", ["Pasta Puttanesca"] = "Fish", ["Hamburger Soup"] = "Beef",
        }, await ProteinsAsync(db));
    }

    [Fact]
    public async Task Proteins_that_were_right_or_chosen_by_somebody_stay()
    {
        await using var db = await database.OpenAsItWasAsync("ShopTogether");
        await SaveAsync(db, "Baked Ham", "Pork", Planned, "Ham", "Honey");
        await SaveAsync(db, "Swordfish Skewers", "Fish", Planned, "Swordfish");
        await SaveAsync(db, "Beef Stew", "Beef", Form, "Beef chuck", "Chicken broth");
        await SaveAsync(db, "Hamburger Helper", "Turkey", Form, "Ground meat");                    // somebody uses turkey for it
        await SaveAsync(db, "Stuffed Eggplant", "Lamb", Planned, "Eggplant");
        await SaveAsync(db, "Hamburger Buns", null, Planned, "Flour");                             // filled in when the app starts

        await db.Database.MigrateAsync(Ct);

        Assert.Equal(new()
        {
            ["Baked Ham"] = "Pork", ["Swordfish Skewers"] = "Fish", ["Beef Stew"] = "Beef", ["Hamburger Helper"] = "Turkey",
            ["Stuffed Eggplant"] = "Lamb", ["Hamburger Buns"] = null,
        }, await ProteinsAsync(db));
    }

    [Fact]
    public async Task What_somebody_picks_after_the_correction_is_never_changed_back()
    {
        await using var db = await database.OpenAsItWasAsync("ShopTogether");
        await SaveAsync(db, "Classic Hamburgers", "Pork", Planned, "Ground meat");
        await db.Database.MigrateAsync(Ct);
        await db.Database.ExecuteSqlAsync($"""UPDATE "Recipes" SET "PrimaryProtein" = 'Pork'""", Ct);

        await db.Database.MigrateAsync(Ct);   // as at every start of the app

        Assert.Equal("Pork", Assert.Single(await ProteinsAsync(db)).Value);
    }

    [Fact]
    public async Task Planned_recipes_get_the_protein_of_their_name()
    {
        await using var db = await database.OpenAsItWasAsync("ShopTogether");
        await SaveAsync(db, "Creamy Mushroom Pork Chops", "Chicken", Planned, "Pork chops", "Chicken stock");
        await SaveAsync(db, "Beef Stew", "Chicken", ClaudeDesktop, "Beef chuck", "Chicken broth");
        await SaveAsync(db, "Lamb Burgers", "Beef", Planned, "Ground lamb", "Buns");

        await db.Database.MigrateAsync(Ct);

        Assert.Equal(new() { ["Creamy Mushroom Pork Chops"] = "Pork", ["Beef Stew"] = "Beef", ["Lamb Burgers"] = "Lamb" }, await ProteinsAsync(db));
    }

    [Fact]
    public async Task Proteins_of_planned_recipes_that_were_right_or_chosen_by_somebody_stay()
    {
        await using var db = await database.OpenAsItWasAsync("ShopTogether");
        await SaveAsync(db, "Weeknight Burgers", "Turkey", Planned, "Ground turkey", "Buns");
        await SaveAsync(db, "Weeknight Stew", "Chicken", Planned, "Chicken thighs", "Bacon");
        await SaveAsync(db, "Pork Dumplings", "Seafood", Planned, "Ground pork", "Chicken stock");    // not what the old rule picked
        await SaveAsync(db, "Garlic Pork Chops", "Chicken", Form, "Pork chops", "Chicken stock");       // somebody saw it in the form
        await SaveAsync(db, "Pork Fried Rice", null, Planned, "Eggs");                                 // filled in when the app starts

        await db.Database.MigrateAsync(Ct);

        Assert.Equal(new()
        {
            ["Weeknight Burgers"] = "Turkey", ["Weeknight Stew"] = "Chicken", ["Pork Dumplings"] = "Seafood",
            ["Garlic Pork Chops"] = "Chicken", ["Pork Fried Rice"] = null,
        }, await ProteinsAsync(db));
    }

    // With SQL, because the tables are those of an earlier version and our classes are not.
    internal static async Task SaveAsync(AppDbContext db, string name, string? protein, int origin, params string[] ingredients)
    {
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "Recipes" ("Id", "TenantId", "Name", "PrimaryProtein", "Origin", "IsLowCarb", "PrepMinutes", "CookMinutes",
                "RequiredAppliances", "Tags", "TimesCooked", "CreatedAt", "UpdatedAt")
            VALUES ({id}, {Guid.NewGuid()}, {name}, {protein}, {origin}, false, 10, 20, 1, ARRAY[]::text[], 0, now(), now())
            """, Ct);
        foreach (var ingredient in ingredients)
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "RecipeIngredients" ("Id", "TenantId", "RecipeId", "Order", "Name", "Category", "Optional", "CreatedAt", "UpdatedAt")
                VALUES ({Guid.NewGuid()}, {Guid.NewGuid()}, {id}, 1, {ingredient}, 0, false, now(), now())
                """, Ct);
    }

    private static async Task<Dictionary<string, string?>> ProteinsAsync(AppDbContext db) =>
        (await db.Database.SqlQuery<Saved>($"""SELECT "Name", "PrimaryProtein" AS "Protein" FROM "Recipes" """).ToListAsync(Ct))
            .ToDictionary(r => r.Name, r => r.Protein);

    private sealed record Saved(string Name, string? Protein);
}
