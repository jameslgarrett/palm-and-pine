using System.Linq;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MealPlanner.Domain.Data.Migrations;

/// <summary>
/// The protein of planned recipes, and of those from Claude Desktop, used to come from the name and the ingredients together, so
/// pork chops with chicken stock were saved as chicken. This corrects the recipes that still have what that rule picked. Any other
/// protein was chosen by somebody, and stays. So does everything in a recipe that somebody typed in or changed (Origin 1): the
/// form showed them its protein.
/// </summary>
public partial class _20261227004026_CorrectPlannedProteins : Migration
{
    // The rules as they were when this was written. Don't change them along with ProteinClassifier: this is about the past.
    private static readonly (string Label, string Terms)[] Proteins =
    [
        ("Seafood", "shrimp|scallop|crab|crabmeat|lobster|clam|mussel|oyster|calamari|squid"),
        ("Fish", @"salmon|cod|tuna|tilapia|halibut|trout|mahi|snapper|\w*fish|anchovy|anchovies|sardine"),
        ("Chicken", "chicken|poultry"),
        ("Turkey", "turkey"),
        ("Pork", "pork|bacon|ham|sausage|chorizo|prosciutto"),
        ("Beef", @"beef|\w*steak|brisket|carne|meatball|\w*burger"),
        ("Lamb", "lamb"),
        ("Egg", "egg"),
        ("Tofu", "tofu|tempeh"),
    ];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Burgers and meatballs are beef, unless another meat is ground for them.
        migrationBuilder.Sql($"""
            WITH texts AS (
                SELECT r."Id", r."Name" AS name, concat_ws(E'\n', r."Name", string_agg(i."Name", E'\n' ORDER BY i."Order")) AS everything
                FROM "Recipes" r LEFT JOIN "RecipeIngredients" i ON i."RecipeId" = r."Id"
                GROUP BY r."Id"
            ), found AS (
                SELECT "Id", {Match("everything")} AS before, {Match("name")} AS now,
                    CASE WHEN everything !~* '\ybeefs?\y' THEN initcap(substring(lower(everything) FROM '\yground (chicken|turkey|pork|lamb)\y')) END AS ground
                FROM texts
            )
            UPDATE "Recipes" r
            SET "PrimaryProtein" = CASE WHEN now = 'Beef' THEN coalesce(ground, now) ELSE now END
            FROM found
            WHERE found."Id" = r."Id" AND r."Origin" <> 1 AND r."PrimaryProtein" = before AND now IS NOT NULL;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Nothing to undo: the wrong proteins are not worth getting back.
    }

    // The first protein that matches, or nothing. \y is the start or end of a word in Postgres.
    private static string Match(string text) =>
        $"CASE {string.Join(' ', Proteins.Select(p => $@"WHEN {text} ~* '\y({p.Terms})(s|es)?\y' THEN '{p.Label}'"))} END";
}
