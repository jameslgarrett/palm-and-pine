using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Domain.Data.Migrations;

/// <summary>
/// Proteins used to be recognized by a part of a word, so a hamburger was saved as pork and an eggplant as egg. This corrects
/// the recipes that still have what the old rule picked. Any other protein was chosen by somebody, and stays. A migration runs
/// once, so what somebody picks after this stays too.
/// </summary>
public partial class _20261223220511_CorrectSavedProteins : Migration
{
    // Both rules as they were when this was written. Don't change them along with ProteinClassifier: this is about the past.
    private static readonly (string Label, string Before, string Now)[] Proteins =
    [
        ("Seafood", "shrimp|scallop|crab|lobster|clam|mussel|oyster|calamari|squid",
                    "shrimp|scallop|crab|crabmeat|lobster|clam|mussel|oyster|calamari|squid"),
        ("Fish", "salmon|cod|tuna|tilapia|halibut|trout|mahi|snapper|fish|anchovy|sardine",
                 @"salmon|cod|tuna|tilapia|halibut|trout|mahi|snapper|\w*fish|anchovy|anchovies|sardine"),
        ("Chicken", "chicken|poultry", "chicken|poultry"),
        ("Turkey", "turkey", "turkey"),
        ("Pork", "pork|bacon|ham|sausage|chorizo|prosciutto", "pork|bacon|ham|sausage|chorizo|prosciutto"),
        ("Beef", "beef|steak|brisket|carne|meatball|burger", @"beef|\w*steak|brisket|carne|meatball|\w*burger"),
        ("Lamb", "lamb", "lamb"),
        ("Egg", "egg", "egg"),
        ("Tofu", "tofu|tempeh", "tofu|tempeh"),
    ];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // A planned recipe's protein comes from its name and ingredients together. The recipe form (Origin 1) goes by the name
        // first. A planned recipe that was changed in the form kept the protein it had, so the other rule counts there as well.
        migrationBuilder.Sql($"""
            WITH texts AS (
                SELECT r."Id", r."Name" AS name, concat_ws(E'\n', r."Name", string_agg(i."Name", E'\n')) AS everything
                FROM "Recipes" r LEFT JOIN "RecipeIngredients" i ON i."RecipeId" = r."Id"
                GROUP BY r."Id"
            ), found AS (
                SELECT "Id",
                    coalesce({Before("name")}, {Before("everything")}, 'Vegetarian') AS form_before,
                    coalesce({Now("name")}, {Now("everything")}, 'Vegetarian') AS form_now,
                    coalesce({Before("everything")}, 'Vegetarian') AS plan_before,
                    coalesce({Now("everything")}, 'Vegetarian') AS plan_now
                FROM texts
            )
            UPDATE "Recipes" r
            SET "PrimaryProtein" = CASE WHEN r."Origin" = 1 AND r."PrimaryProtein" = form_before THEN form_now ELSE plan_now END
            FROM found
            WHERE found."Id" = r."Id"
                AND (r."PrimaryProtein" = plan_before OR (r."Origin" = 1 AND r."PrimaryProtein" = form_before));
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Nothing to undo: the wrong proteins are not worth getting back.
    }

    private static string Before(string text) => Match(text, p => p.Before);

    private static string Now(string text) => Match(text, p => $@"\y({p.Now})(s|es)?\y");

    // The first protein that matches, or nothing. \y is the start or end of a word in Postgres.
    private static string Match(string text, System.Func<(string Label, string Before, string Now), string> terms) =>
        $"CASE {string.Join(' ', System.Linq.Enumerable.Select(Proteins, p => $"WHEN {text} ~* '{terms(p)}' THEN '{p.Label}'"))} END";
}
