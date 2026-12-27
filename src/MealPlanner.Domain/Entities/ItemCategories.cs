using System.Text.RegularExpressions;

namespace MealPlanner.Domain.Entities;

/// <summary>Finds the part of the store an item is in by its name.</summary>
public static partial class ItemCategories
{
    /// <summary>
    /// How most people walk through a supermarket: the fresh things along the wall first, then the aisles, and what melts last.
    /// A household can change it for each store (see <see cref="GroceryStore.Departments"/>). The web has the same order in zones.ts.
    /// </summary>
    public static readonly IReadOnlyList<ItemCategory> WalkingOrder =
    [
        ItemCategory.Produce, ItemCategory.BreadBakery, ItemCategory.MeatDeli, ItemCategory.PantryDry, ItemCategory.SpicesSeasonings, ItemCategory.Snacks,
        ItemCategory.Beverages, ItemCategory.ToiletriesHousehold, ItemCategory.Other, ItemCategory.Refrigerated, ItemCategory.Frozen,
    ];

    private const string Herb = "(?:basil|thyme|oregano|rosemary|sage|tarragon|marjoram|dill|mint|parsley|cilantro|chives)";

    // Whole words, also as a plural. The match that ends last in the name wins, because what comes last is what the item is:
    // chicken broth is a broth. Of two that end there the longer one wins, so green beans aren't with the beans. A word that can
    // mean two things, such as basil, is not in here.
    private static readonly (ItemCategory Category, Regex Words)[] Rules =
    [
        (ItemCategory.Refrigerated, Words("milk", "buttermilk", "half (?:and|&) half", "cream", "creme fraiche", "creamer", "butter", "margarine", "ghee",
            "yogurt", "kefir", "egg", "egg white", "cheese", "cheddar", "feta", "parmesan", "parmigiano", "pecorino", "mozzarella", "ricotta",
            "mascarpone", "gouda", "gruyere", "provolone", "monterey jack", "pepper jack", "cotija", "queso fresco", "halloumi", "paneer",
            "brie", "burrata", "tofu", "tempeh", "hummus", "dip")),
        (ItemCategory.Frozen, Words("(?<!or )frozen .*", "ice", "ice cream", "popsicle", "cauliflower rice", "riced cauliflower", "fish stick",
            "(?:veggie|vegetable|black bean|plant based) burger", "hash brown", "tater tot", "puff pastry", "phyllo", "edamame")),
        (ItemCategory.Produce, Words($"fresh (?:\\w+ )?{Herb}", $"{Herb} (?:leaf|leaves|sprig|bunch)", "cilantro", "parsley", "mint", "chives",
            "fresh coriander", "fresh herb", "lemongrass", "peppers", "(?:bell|red|green|yellow|orange|sweet|banana|serrano|jalapeno|poblano|anaheim|habanero|shishito|chili|chile|thai|hot) pepper",
            "jalapeno", "poblano", "serrano", "serrano chile", "tomatillo", "lettuce", "romaine", "arugula", "spinach", "kale", "chard",
            "(?:collard|mustard|turnip|beet|salad|mixed|baby|leafy) green", "spring mix", "salad mix", "coleslaw mix", "tomato", "onion", "shallot",
            "scallion", "leek", "garlic", "ginger", "avocado", "lime", "lemon", "(?:lime|lemon) juice", "orange", "grapefruit", "broccoli",
            "broccolini", "cauliflower", "zucchini", "zucchini noodle", "squash", "pumpkin", "cucumber", "carrot", "celery", "mushroom", "potato", "yam", "corn",
            "cabbage", "brussels sprout", "sprout", "bok choy", "asparagus", "green bean", "(?:snap|snow) pea", "radish", "beet", "turnip", "parsnip",
            "fennel", "eggplant", "artichoke", "okra", "jicama", "plantain", "apple", "banana", "berries", "strawberries", "blueberries",
            "raspberries", "blackberries", "cranberries", "grape", "cherries", "mango", "melon", "watermelon", "cantaloupe", "honeydew",
            "pineapple", "peach", "pear", "plum", "nectarine", "pomegranate", "kiwi")),
        (ItemCategory.MeatDeli, Words("chicken", "beef", "\\w*steak", "pork", "bacon", "sausage", "bratwurst", "chorizo", "turkey", "duck", "lamb",
            "veal", "bison", "ham", "prosciutto", "pancetta", "salami", "pepperoni", "meat", "crabmeat", "meatball", "\\w*burger", "hot dog",
            "ribeye", "rib eye", "sirloin", "brisket", "tenderloin", "(?:short|back|spare) rib", "(?:chuck|pot|rump) roast", "breast", "thigh",
            "drumstick", "wing", "fillet", "filet", "\\w*fish", "salmon", "cod", "tilapia", "halibut", "trout", "snapper", "mahi mahi", "tuna",
            "shrimp", "prawn", "scallop", "crab", "lobster", "clam", "mussel", "oyster", "squid", "calamari")),
        (ItemCategory.BreadBakery, Words("\\w*bread", "tortilla", "bun", "bagel", "pita", "naan", "baguette", "ciabatta", "brioche", "croissant",
            "sourdough", "english muffin", "pizza crust", "(?:dinner|hoagie|sandwich|kaiser|crescent|slider|sub|hawaiian) roll")),
        (ItemCategory.PantryDry, Words("(?:canned|jarred|pickled) .*", "rice", "bean", "lentil", "chickpea", "garbanzo", "(?:split|black eyed) pea",
            "pasta", "noodle", "spaghetti", "penne", "macaroni", "linguine", "fettuccine", "rigatoni", "lasagna", "lasagna sheet", "orzo", "couscous", "quinoa", "farro", "barley",
            "bulgur", "polenta", "grits", "oat", "oatmeal", "cereal", "corn flake", "granola", "flour", "starch", "cornstarch", "cornmeal", "yeast",
            "(?:baking|cocoa|protein) powder", "baking soda", "cocoa", "chocolate", "chocolate chip", "vanilla", "extract", "gelatin", "psyllium husk",
            "sugar", "sweetener", "erythritol", "stevia", "monk fruit", "honey", "syrup", "molasses", "agave", "jam", "jelly", "preserves",
            "oil", "shortening", "spray", "vinegar", "cooking wine", "rice wine", "mirin", "broth", "stock", "bouillon", "soup", "soup mix", "sauce", "glaze", "chili crisp",
            "applesauce", "salsa", "paste", "puree", "marinade", "dressing", "ketchup", "mustard", "mayonnaise", "mayo", "relish", "pickle", "olive",
            "caper", "sriracha", "tabasco", "worcestershire", "tamari", "amino", "liquid smoke", "adobo", "chipotle", "chipotle pepper",
            "green chile", "green chili", "roasted red pepper", "(?:crushed|diced|stewed|sun dried|sundried) tomato", "artichoke heart", "hearts of palm", "xanthan gum",
            "anchovy", "anchovy fillet", "anchovies", "(?:clam|pickle) juice", "water chestnut", "bamboo shoot", "nori", "tahini",
            "(?:peanut|almond|cashew|nut|sunflower|cocoa|apple) butter", "(?:coconut|evaporated|condensed|powdered) (?:milk|cream)", "milk powder",
            "coconut", "nut", "almond", "walnut", "pecan", "cashew", "peanut", "pistachio", "hazelnut", "macadamia", "pine nut",
            "(?:chia|flax|hemp|sunflower|pumpkin) seed", "flaxseed", "pepita", "raisin", "prune", "taco shell", "\\w*crumb", "panko", "crouton", "stuffing",
            "dried (?:\\w+ )?(?:mushroom|cranberries|cherries|blueberries|apricot|fruit|fig|mango)")),
        (ItemCategory.SpicesSeasonings, Words($"dried (?:\\w+ )?(?:{Herb}|onion|garlic|herb)(?: leaves| flake)?", "salt", "pepper(?!s)",
            "(?:black|white|cayenne|lemon|crushed red|red pepper|ground red) pepper(?!s)", "peppercorn", "red pepper flake", "chili flake", "cayenne",
            "paprika", "cumin", "oregano", "thyme", "marjoram", "cinnamon", "nutmeg", "coriander", "turmeric", "cardamom", "allspice", "star anise", "whole clove", "saffron", "sumac",
            "zaatar", "garam masala", "masala", "seasoning", "spice", "italian herb", "herbes de provence", "bay leaf", "bay leaves", "cream of tartar",
            "(?:garlic|onion|chili|chile|curry|mustard|ginger|mushroom) powder", "ground (?:ginger|mustard|clove|sage|fennel|rosemary)",
            "(?:celery|fennel|mustard|sesame|poppy|caraway|cumin|coriander) seed")),
        (ItemCategory.Snacks, Words("cracker", "chip", "pretzel", "popcorn", "jerky", "pork rind", "(?:granola|protein|snack) bar", "cookie", "candy")),
        (ItemCategory.Beverages, Words("water", "juice", "soda", "seltzer", "coffee", "coffee bean", "tea", "tea bag", "wine", "beer", "ginger ale", "cider", "lemonade", "kombucha",
            // What a drink takes, so that a bottle for the home bar is with the drinks. Only words that mean nothing else in a kitchen.
            "gin", "vodka", "rum", "whiskey", "whisky", "bourbon", "tequila", "mezcal", "brandy", "cognac", "vermouth", "liqueur", "triple sec",
            "campari", "aperol", "bitters", "tonic", "cola", "prosecco", "champagne")),
        (ItemCategory.ToiletriesHousehold, Words("paper towel", "toilet paper", "napkin", "tissue", "(?:trash|garbage|storage|sandwich|freezer) bag",
            "detergent", "soap", "sponge", "shampoo", "toothpaste", "\\w*foil", "plastic wrap", "(?:parchment|wax) paper", "paper plate", "diaper", "wipe")),
    ];

    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex InBrackets();

    // "Tuna in olive oil", "limes for serving"
    [GeneratedRegex(@"[;:(].*|\s(?:in|with|without|for|from|plus|such as)\s.*")]
    private static partial Regex Details();

    /// <summary>Null when the name doesn't say it.</summary>
    public static ItemCategory? Guess(string name)
    {
        var item = What(name);
        return Rules.Select(r => (r.Category, Found: r.Words.Match(item))).Where(r => r.Found.Success)
            .OrderByDescending(r => r.Found.Index + r.Found.Length).ThenByDescending(r => r.Found.Length)
            .Select(r => (ItemCategory?)r.Category).FirstOrDefault();
    }

    /// <summary>The category an AI wrote for an item. It goes by the name when that isn't one of ours, or says nothing.</summary>
    public static ItemCategory Read(string? written, string name) =>
        Enum.TryParse<ItemCategory>(written, ignoreCase: true, out var category) && Enum.IsDefined(category) && category != ItemCategory.Other
            ? category : Guess(name) ?? ItemCategory.Other;

    /// <summary>Its name on a grocery list. The web app has the same ones (zones.ts).</summary>
    public static string Label(ItemCategory category) => category switch
    {
        ItemCategory.MeatDeli => "Meat & Deli",
        ItemCategory.BreadBakery => "Bread & Bakery",
        ItemCategory.PantryDry => "Pantry",
        ItemCategory.SpicesSeasonings => "Spices & Seasonings",
        ItemCategory.ToiletriesHousehold => "Household",
        _ => category.ToString(),
    };

    /// <summary>The item without how it is cut, packed or used.</summary>
    public static string What(string name)
    {
        var item = InBrackets().Replace(GroceryName.WithoutDetails(name).ToLowerInvariant(), " ").Trim();
        return GroceryName.Plain(Details().Replace(item, "")).Trim();   // last, because it makes "bone-in" two words
    }

    // From right to left, so that a match is the last one in the name. The longest term first, so that it is the longest one there.
    private static Regex Words(params string[] terms) =>
        new($@"\b(?:{string.Join('|', terms.OrderByDescending(t => t.EndsWith(".*")).ThenByDescending(t => t.Length))})(?:s|es)?\b",
            RegexOptions.CultureInvariant | RegexOptions.RightToLeft);
}
