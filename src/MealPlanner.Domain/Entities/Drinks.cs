using System.Text.RegularExpressions;

namespace MealPlanner.Domain.Entities;

/// <summary>Where something stands in the home bar. Stored as numbers, so a new shelf goes at the end.</summary>
public enum BarShelf { Other = 0, Spirits, Liqueurs, Wine, Beer, Mixers, Garnishes }

/// <summary>What a drink is. Only <see cref="AlcoholFree"/> is offered to a table where nobody is 21.</summary>
public enum DrinkKind { Wine = 0, Beer, Cocktail, AlcoholFree }

public static class DrinkKinds
{
    /// <summary>Its name on paper and on the kitchen display. The web app has the same ones (drinks.ts).</summary>
    public static string Label(this DrinkKind kind) => kind == DrinkKind.AlcoholFree ? "Alcohol-Free" : kind.ToString();
}

/// <summary>Something the household has to pour or to mix with: a bottle, a mixer, a garnish.</summary>
public sealed class BarItem : TenantEntity
{
    public const int MaxNameLength = 80;

    public required string Name { get; set; }
    public BarShelf Shelf { get; set; }
}

/// <summary>A drink somebody chose to go with a recipe, from what was suggested for it.</summary>
public sealed class DrinkPairing : TenantEntity
{
    public Guid RecipeId { get; set; }
    public Recipe? Recipe { get; set; }
    public DrinkKind Kind { get; set; }
    public required string Name { get; set; }
    public string Why { get; set; } = "";

    /// <summary>What goes into it. For a wine or a beer, that is the bottle.</summary>
    public List<string> Ingredients { get; set; } = [];

    public string? Method { get; set; }
}

/// <summary>Guesses the shelf from a name, so a pasted list sorts itself. Anyone can move an item afterwards.</summary>
public static class BarShelves
{
    // The first shelf with a matching word wins, so the order matters: ginger beer is a mixer and no beer, orange liqueur a
    // liqueur and no garnish, lime juice a mixer. Whole words count, also as a plural, so ginger is no gin.
    private static readonly (BarShelf Shelf, Regex Terms)[] Map =
    [
        (BarShelf.Liqueurs, Words("liqueur", "vermouth", "campari", "aperol", "cointreau", "triple sec", "curacao", "amaretto", "kahlua",
            "baileys", "irish cream", "chartreuse", "st germain", "limoncello", "schnapps", "amaro", "frangelico", "chambord", "drambuie",
            "benedictine", "sambuca", "pimms", "lillet", "fernet", "galliano", "midori", "luxardo", "grand marnier", "creme de \\w+")),
        (BarShelf.Mixers, Words("ginger beer", "ginger ale", "root beer", "juice", "syrup", "bitters", "tonic", "soda", "water", "cola",
            "grenadine", "lemonade", "seltzer", "cream", "coffee", "espresso", "tea", "milk", "nectar", "puree", "agave", "honey", "brine")),
        (BarShelf.Spirits, Words("gin", "vodka", "rum", "whiskey", "whisky", "bourbon", "rye", "scotch", "tequila", "mezcal", "brandy",
            "cognac", "pisco", "cachaca", "absinthe", "soju", "grappa", "calvados", "armagnac")),
        (BarShelf.Beer, Words("beer", "ipa", "lager", "stout", "pilsner", "pils", "ale", "porter", "cider", "hefeweizen", "saison", "kolsch")),
        (BarShelf.Wine, Words("wine", "cabernet", "merlot", "pinot", "chardonnay", "sauvignon", "riesling", "prosecco", "champagne", "cava",
            "rose", "malbec", "zinfandel", "syrah", "shiraz", "chianti", "rioja", "tempranillo", "sangiovese", "moscato", "port", "sherry",
            "sake", "brut", "bordeaux", "burgundy", "grenache", "viognier", "albarino", "chenin", "gruner", "beaujolais")),
        (BarShelf.Garnishes, Words("lime", "lemon", "orange", "grapefruit", "mint", "basil", "rosemary", "olive", "cherry", "cherries", "salt",
            "sugar", "cucumber", "celery", "nutmeg", "cinnamon", "ginger", "egg", "pineapple", "onion", "peel", "zest", "twist")),
    ];

    private static Regex Words(params string[] terms) =>
        new($@"\b({string.Join('|', terms)})(s|es)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Bottles first, and what nobody could name last.</summary>
    public static int Order(BarShelf shelf) => shelf == BarShelf.Other ? int.MaxValue : (int)shelf;

    public static BarShelf Guess(string name)
    {
        var plain = GroceryName.Plain(name);
        return Map.FirstOrDefault(m => m.Terms.IsMatch(plain)).Shelf;   // nothing matched: Other
    }
}
