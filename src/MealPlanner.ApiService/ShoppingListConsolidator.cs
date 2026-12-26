using System.Globalization;
using System.Text.RegularExpressions;
using MealPlanner.Domain.Entities;

namespace MealPlanner.ApiService;

/// <summary>Merges duplicate ingredients across a week into one shopping line each, summing compatible quantities.</summary>
public static partial class ShoppingListConsolidator
{
    /// <param name="Times">How often the amount is needed, in halves: a recipe for two is cooked 1.5 times for three people.</param>
    public sealed record RawItem(string Name, string? Amount, ItemCategory Category, Store Store, double Times = 1);

    /// <summary>Common items most kitchens keep on hand — auto-marked "have" unless the household overrides.</summary>
    public static readonly string[] DefaultPantry =
    [
        "salt", "kosher salt", "pepper", "black pepper", "olive oil", "vegetable oil", "canola oil", "cooking spray",
        "garlic powder", "onion powder", "paprika", "cumin", "chili powder", "oregano", "basil", "thyme", "cinnamon",
        "red pepper flakes", "bay leaf", "sugar", "brown sugar", "baking powder", "baking soda",
        "soy sauce", "vinegar", "honey",
    ];

    /// <summary>True if the ingredient name matches a pantry staple as a whole word (you likely already have it).</summary>
    public static bool IsPantry(string name, IEnumerable<string> pantry)
    {
        var n = NormalizeName(name);
        if (n.Length == 0) return false;
        foreach (var p in pantry)
        {
            var pn = NormalizeName(p);
            if (pn.Length < 3) continue;
            if (n == pn || Regex.IsMatch(n, $@"\b{Regex.Escape(pn)}\b")) return true;   // whole-word, not "ice" in "rice"
        }
        return false;
    }

    [GeneratedRegex(@"^\s*(\d+\s+\d+/\d+|\d+/\d+|\d+(?:\.\d+)?)\s*([a-zA-Z.]+)?")]
    private static partial Regex QtyRx();

    // "2-3 sprigs", "2 x 400g tins", "1 (14-ounce) can", "1/4 cup plus 1 tablespoon": more than a number and its unit.
    // Reading only the first number would shorten them to "2", "2 x", "1" and "1/4 cup".
    [GeneratedRegex(@"\d\s*(?:-|–|to|or|x|×)\s*\d|\d\s*\(|\bplus\b|\+", RegexOptions.IgnoreCase)]
    private static partial Regex SeveralPartsRx();

    public static List<ShoppingListLine> Consolidate(IEnumerable<RawItem> items, bool storeBrand)
    {
        // Group by store + normalized name so "Garlic, minced" and "garlic cloves" collapse together.
        return items
            .GroupBy(i => (i.Store, Key: NormalizeName(i.Name)))
            .Select(g =>
            {
                var first = g.First();
                var display = DisplayName(first.Name);
                var amounts = g.Where(x => !string.IsNullOrWhiteSpace(x.Amount)).Select(x => (x.Amount!.Trim(), x.Times)).ToList();
                var modelCat = g.Select(x => x.Category).FirstOrDefault(c => c != ItemCategory.Other, first.Category);
                return new ShoppingListLine
                {
                    Name = display,
                    Amount = MergeAmounts(amounts, g.Sum(x => WholeTimes(x.Times))),
                    Category = Categorize(display) ?? modelCat,   // fix "everything in Other" → real store zones
                    Store = first.Store,
                    IsStoreBrand = storeBrand,
                };
            })
            .ToList();
    }

    /// <summary>
    /// Puts an item somebody asked for on a finished list, as they typed it, and returns the new line. When the list
    /// already has the item there is no new line: it only has to be bought after all, even if it is a pantry staple.
    /// </summary>
    public static ShoppingListLine? AddRequested(List<ShoppingListLine> lines, string text, bool storeBrand)
    {
        if (Find(lines, text) is { } existing)
        {
            existing.BuyAgain();
            existing.OnlyNeededItems = false;
            return null;
        }
        var line = NewLine(text, ItemCategory.Other, storeBrand);
        lines.Add(line);
        return line;
    }

    /// <summary>Does the same for an item from a shortcut, and returns the line it is on, new or not.</summary>
    public static ShoppingListLine AddNeeded(List<ShoppingListLine> lines, NeededItem item, bool storeBrand)
    {
        // Every photo is of something else, although all of them are named "(photo)".
        var line = item.Source == NeededItemSource.CameraPhoto ? null : Find(lines, item.Name);
        if (line is null)
        {
            line = NewLine(item.Name, item.Category, storeBrand);
            line.OnlyNeededItems = true;
            lines.Add(line);
        }
        line.BuyAgain();
        return line;
    }

    /// <summary>
    /// Making the list again must not undo what people are doing in the store. An item keeps its id, so that a tick which is
    /// still on its way finds it, and it keeps who is getting it and who got it. Somebody has to get it again only when the
    /// plan now needs more of it, or when it is in <paramref name="askedAgain"/>.
    /// </summary>
    public static void KeepShopping(List<ShoppingListLine> lines, IEnumerable<ShoppingListLine> before, ISet<ShoppingListLine> askedAgain)
    {
        foreach (var old in before)
        {
            if (lines.Find(l => l.Name == old.Name && l.Store == old.Store) is not { } line) continue;
            line.Id = old.Id;
            if (old.GotByMemberId is not null && (NeedsMore(old.Amount, line.Amount) || askedAgain.Contains(line))) continue;
            line.ClaimedByMemberId = old.ClaimedByMemberId;
            if (old.GotByMemberId is { } member) (line.AlreadyHave, line.GotByMemberId) = (true, member);
        }
    }

    /// <summary>
    /// Changes the lines of a list into what the plan needs now, and leaves alone what people did with them. An item that is
    /// checked off has to be bought again only when the plan needs more of it, or when it is in <paramref name="askedAgain"/>.
    /// </summary>
    /// <param name="wanted">The lines that a new list would have.</param>
    /// <param name="known">Wanted lines of which the caller knows already which line of the list they are.</param>
    /// <param name="stays">Whether a line stays on the list although nothing needs it any more.</param>
    /// <returns>For every wanted line the one on the list, which is itself when it is new, and the lines to take off the list.</returns>
    public static (Dictionary<ShoppingListLine, ShoppingListLine> OnList, List<ShoppingListLine> Gone) Follow(
        IEnumerable<ShoppingListLine> lines, List<ShoppingListLine> wanted, IReadOnlyDictionary<ShoppingListLine, ShoppingListLine> known,
        ISet<ShoppingListLine> askedAgain, Func<ShoppingListLine, bool> stays)
    {
        var onList = known.ToDictionary();
        var left = lines.Except(known.Values).ToList();
        // The same name first. But the name can change with the recipe that comes first ("Tomato", "Fresh tomatoes"), and the
        // store with the amount.
        foreach (var isSame in (Func<ShoppingListLine, ShoppingListLine, bool>[])
            [(a, b) => a.Store == b.Store && a.Name == b.Name, (a, b) => a.Store == b.Store && IsSameThing(a, b), IsSameThing])
            foreach (var line in wanted.Where(w => !onList.ContainsKey(w) && w.Name != Photo))
                if (left.Find(l => isSame(l, line)) is { } old)
                {
                    onList[line] = old;
                    left.Remove(old);
                }

        foreach (var (now, line) in onList)
        {
            var checkedOff = line.AlreadyHave && !now.AlreadyHave;   // by a person, not because it is a pantry staple
            if (askedAgain.Contains(now) || (checkedOff && NeedsMore(line.Amount, now.Amount)))
            {
                line.BuyAgain();
                checkedOff = false;
            }
            (line.Name, line.Category) = (now.Name, now.Category);
            (line.IsStoreBrand, line.OnlyNeededItems) = (now.IsStoreBrand, now.OnlyNeededItems);
            // What was bought stays what it was. Otherwise a gallon of milk would turn into the cup that is needed now, and
            // have to be bought again when the plan is changed back.
            if (!checkedOff) (line.Amount, line.Store) = (now.Amount, now.Store);
        }
        foreach (var line in wanted) onList.TryAdd(line, line);
        return (onList, left.FindAll(l => !stays(l)));
    }

    /// <summary>The name of every item that was sent as a photo, whatever is in it.</summary>
    private const string Photo = "(photo)";

    private static bool IsSameThing(ShoppingListLine a, ShoppingListLine b) =>
        NormalizeName(a.Name) is { Length: > 0 } name && name == NormalizeName(b.Name);

    /// <summary>
    /// Whether what was bought for the first amount is not enough for the second one. Amounts that can't be compared count as
    /// more, because an item too many on the list is better than one that is missing in the kitchen.
    /// </summary>
    public static bool NeedsMore(string? before, string? now)
    {
        if (string.IsNullOrWhiteSpace(now) || now == before) return false;
        var had = Parts(before);
        return !Parts(now).TrueForAll(part => had.Exists(h => Covers(h, part)));
    }

    /// <summary>Takes apart what <see cref="MergeAmounts"/> made: "2 × 2-3 sprigs + 1 tbsp" is twice "2-3 sprigs" and once "1 tbsp".</summary>
    private static List<(double Times, string Each)> Parts(string? amount) =>
    [
        .. (amount ?? "").Split(" + ", StringSplitOptions.RemoveEmptyEntries).Select(part =>
            part.Split(" × ", 2) is [var times, var each] && double.TryParse(times, CultureInfo.InvariantCulture, out var n) ? (n, each)
            : part[0] == 'x' && double.TryParse(part[1..], CultureInfo.InvariantCulture, out n) ? (n, "")
            : (1, part)),
    ];

    private static bool Covers((double Times, string Each) had, (double Times, string Each) needed)
    {
        if (Parse(had.Each) is { } h && Parse(needed.Each) is { } n && (h.unit == n.unit || (Family(h.unit) == Family(n.unit) && Family(h.unit) != "other")))
            return had.Times * h.qty * BaseFactor(h.unit) + 0.001 >= needed.Times * n.qty * BaseFactor(n.unit);
        return had.Each == needed.Each && had.Times >= needed.Times;
    }

    private static ShoppingListLine? Find(List<ShoppingListLine> lines, string text) =>
        lines.Find(l => string.Equals(l.Name, text.Trim(), StringComparison.OrdinalIgnoreCase));

    private static ShoppingListLine NewLine(string text, ItemCategory category, bool storeBrand)
    {
        var name = text.Trim();
        return new()
        {
            Name = char.ToUpperInvariant(name[0]) + name[1..],
            Category = Categorize(name) ?? category,
            IsStoreBrand = storeBrand,
        };
    }

    // Keyword → store zone, checked in order (more specific first). Returns null when unsure (keep model's category).
    private static readonly (ItemCategory Cat, string[] Words)[] ZoneRules =
    [
        // Household goods first so "shampoo" doesn't count as ham.
        (ItemCategory.ToiletriesHousehold, ["paper towel", "toilet paper", "napkin", "tissue", "trash bag", "detergent", "dish soap", "hand soap", "shampoo", "toothpaste", "aluminum foil", "plastic wrap"]),
        // Seasonings first so "garlic powder"/"onion powder"/"black pepper" don't fall into Produce.
        (ItemCategory.SpicesSeasonings, ["salt", "black pepper", "white pepper", "cayenne", "paprika", "cumin", "oregano", "thyme", "cinnamon", "chili powder", "garlic powder", "onion powder", "seasoning", "red pepper flakes", "bay leaf", "nutmeg", "coriander", "italian seasoning"]),
        (ItemCategory.Refrigerated, ["milk", "cheese", "cheddar", "feta", "parmesan", "mozzarella", "yogurt", "butter", "cream", "sour cream", "egg", "ghee"]),
        (ItemCategory.BreadBakery, ["tortilla", "bread", "bun", "bagel", "pita", "naan", "dinner roll"]),
        (ItemCategory.MeatDeli, ["chicken", "beef", "steak", "pork", "bacon", "sausage", "turkey", "ground ", "salmon", "cod", "tilapia", "shrimp", "scallop", "tuna", "fish", "ham", "ribeye", "tenderloin", "fillet"]),
        (ItemCategory.Produce, ["bell pepper", "jalapeno", "poblano", "lettuce", "romaine", "spinach", "kale", "tomato", "onion", "shallot", "scallion", "avocado", "cilantro", "parsley", "lime", "lemon", "broccoli", "cauliflower", "zucchini", "cucumber", "carrot", "celery", "mushroom", "garlic", "ginger", "potato", "corn", "cabbage", "asparagus", "green bean", "fresh basil"]),
        (ItemCategory.Frozen, ["frozen"]),
        (ItemCategory.Beverages, ["orange juice", "apple juice", "soda", "sparkling water", "coffee", "tea bag"]),
        (ItemCategory.PantryDry, ["rice", "bean", "pasta", "quinoa", "oil", "vinegar", "broth", "stock", "canned", "sauce", "salsa", "honey", "sugar", "olive", "tomato paste", "coconut milk", "chips"]),
    ];

    internal static ItemCategory? Categorize(string name)
    {
        var n = name.ToLowerInvariant();
        foreach (var (cat, words) in ZoneRules)
            if (words.Any(n.Contains))
                return cat;
        return null;
    }

    // Prep/quality words that don't change what you buy — stripped so variants merge into one line.
    private static readonly HashSet<string> Modifiers =
    [
        "extra", "virgin", "fresh", "ground", "boneless", "skinless", "shredded", "chopped", "diced", "minced",
        "sliced", "finely", "roughly", "peeled", "deveined", "large", "medium", "small", "organic", "raw", "whole",
        "ripe", "lean", "cold", "packed", "halved", "cubed", "grated", "crushed", "drained", "undrained", "thinly",
        "thick", "thin", "cooked", "uncooked", "of", "the", "a", "for",
    ];

    private static string Singular(string w)
    {
        if (w.EndsWith("ies") && w.Length > 4) return w[..^3] + "y";   // berries -> berry
        if (w.EndsWith("oes") && w.Length > 4) return w[..^2];          // tomatoes -> tomato
        if (w.EndsWith("ss")) return w;                                 // glass stays
        if (w.EndsWith("s") && w.Length > 3) return w[..^1];            // beans -> bean, breasts -> breast
        return w;
    }

    private static string NormalizeName(string name)
    {
        var n = name.Trim().ToLowerInvariant();
        var comma = n.IndexOf(',');
        if (comma > 0) n = n[..comma];                       // "garlic, minced" -> "garlic"
        n = Regex.Replace(n, @"\(.*?\)", " ");               // drop parentheticals
        n = Regex.Replace(n, @"[^a-z\s-]", " ");             // drop numbers/punctuation
        var words = n.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(w => !Modifiers.Contains(w))
            .Select(Singular)
            .Where(w => w.Length > 0);
        return string.Join(' ', words);
    }

    private static string DisplayName(string name)
    {
        var n = name.Trim();
        var comma = n.IndexOf(',');
        if (comma > 0) n = n[..comma].Trim();
        return n.Length == 0 ? name.Trim() : char.ToUpperInvariant(n[0]) + n[1..];
    }

    /// <summary>What is sold whole can't be bought one and a half times.</summary>
    private static int WholeTimes(double times) => (int)Math.Ceiling(times);

    private static string? MergeAmounts(List<(string Text, double Times)> amounts, int occurrences)
    {
        if (amounts.Count == 0) return occurrences > 1 ? $"x{occurrences}" : null;

        var parsed = amounts.Select(a => Parse(a.Text) is { } p ? (qty: p.qty * a.Times, p.unit) : ((double qty, string unit)?)null).ToList();
        if (parsed.All(p => p is not null))
        {
            var families = parsed.Select(p => Family(p!.Value.unit)).Distinct().ToList();
            var units = parsed.Select(p => p!.Value.unit).Distinct().ToList();
            // Same measure family (all volume / all weight) → convert to a base unit, sum, express cleanly. What is all in
            // quarts stays in quarts: nobody buys milk by the cup.
            if (families.Count == 1 && families[0] is "vol" or "weight" && units is not ["pint" or "quart" or "gallon" or "l"])
            {
                return Format(families[0], parsed.Sum(p => p!.Value.qty * BaseFactor(p!.Value.unit)));
            }
            // Same exact unit (counts like cloves/cans, or unitless) → plain sum.
            if (units.Count == 1)
            {
                var total = parsed.Sum(p => p!.Value.qty);
                return Count(amounts.Exists(a => a.Times != 1) ? Math.Ceiling(total) : total, units[0]);
            }
        }

        // Mixed families / unparseable → list the distinct amounts, and how often each is needed.
        var distinct = amounts.GroupBy(a => a.Text).Select(g => Several(g.Key, g.Sum(a => a.Times))).ToList();
        var joined = string.Join(" + ", distinct.Take(4));
        if (distinct.Count > 4) joined += " + …";
        return joined;
    }

    /// <summary>One amount that several meals need, on its own: 1.5 times "2 cups" is "3 cups", and twice "2-3 sprigs" is "2 × 2-3 sprigs".</summary>
    private static string Several(string amount, double times)
    {
        if (times == 1 || !char.IsDigit(amount[0])) return amount;
        if (times != Math.Floor(times) && Parse(amount) is { } p)
            return Family(p.unit) is "other" ? Count(Math.Ceiling(p.qty * times), p.unit) : Format(Family(p.unit), p.qty * times * BaseFactor(p.unit));
        return WholeTimes(times) is > 1 and var n ? $"{n} × {amount}" : amount;
    }

    private static string Count(double total, string unit) => unit.Length == 0 ? Fmt(total) : $"{Fmt(total)} {Pluralize(unit, total)}";

    private static string Format(string family, double total) => family == "vol" ? FormatVolume(total) : FormatWeight(total);

    // Categories where buying in bulk at Sam's makes sense; produce/refrigerated stay at Walmart (freshness + delivery).
    private static readonly HashSet<ItemCategory> BulkRoutable =
        [ItemCategory.MeatDeli, ItemCategory.Frozen, ItemCategory.PantryDry, ItemCategory.Other];

    /// <summary>Route bulk items (≥minLb of a weight-priced good) to Sam's — a real Walmart/Sam's split per the household's preference.</summary>
    public static void RouteBulkToSams(List<ShoppingListLine> lines, double minLb = 3.0)
    {
        foreach (var l in lines)
            if (BulkRoutable.Contains(l.Category) && WeightLb(l.Amount) is { } lb && lb >= minLb)
                l.Store = Store.Sams;
    }

    /// <summary>If the amount is a weight, return it in pounds; otherwise null.</summary>
    private static double? WeightLb(string? amount)
    {
        if (string.IsNullOrWhiteSpace(amount)) return null;
        var p = Parse(amount);
        if (p is null || Family(p.Value.unit) != "weight") return null;
        return p.Value.qty * BaseFactor(p.Value.unit) / 453.592;
    }

    private static (double qty, string unit)? Parse(string amount)
    {
        var m = QtyRx().Match(amount);
        if (!m.Success || SeveralPartsRx().IsMatch(amount)) return null;
        var qtyStr = m.Groups[1].Value.Trim();
        double qty;
        if (qtyStr.Contains('/'))
        {
            // "1 1/2" or "1/2"
            var parts = qtyStr.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            double whole = 0;
            var frac = parts[^1].Split('/');
            if (parts.Length == 2) double.TryParse(parts[0], NumberStyles.Any, CultureInfo.InvariantCulture, out whole);
            qty = whole + (double.Parse(frac[0], CultureInfo.InvariantCulture) / double.Parse(frac[1], CultureInfo.InvariantCulture));
        }
        else if (!double.TryParse(qtyStr, NumberStyles.Any, CultureInfo.InvariantCulture, out qty))
        {
            return null;
        }
        return (qty, CanonicalUnit(m.Groups[2].Value.Trim().ToLowerInvariant()));
    }

    // Map unit synonyms to one canonical token so "1 tsp" + "1 teaspoon" + "1 t" all sum.
    private static string CanonicalUnit(string u)
    {
        u = u.TrimEnd('.', 's');   // "tbsp." / "cups" -> "tbsp" / "cup"
        return u switch
        {
            "t" or "tsp" or "teaspoon" => "tsp",
            "tbsp" or "tbs" or "tablespoon" => "tbsp",
            "c" or "cup" => "cup",
            "oz" or "ounce" => "oz",
            "lb" or "lbs" or "pound" => "lb",
            "g" or "gram" => "g",
            "kg" or "kilogram" => "kg",
            "ml" or "milliliter" => "ml",
            "l" or "liter" => "l",
            "qt" or "quart" => "quart",
            "pt" or "pint" => "pint",
            "gal" or "gallon" => "gallon",
            "clove" => "clove",
            "can" => "can",
            "slice" => "slice",
            "stick" => "stick",
            "bunch" => "bunch",
            "pinch" => "pinch",
            _ => u,
        };
    }

    private static readonly HashSet<string> Pluralizable = ["cup", "clove", "can", "slice", "stick", "bunch", "pinch", "pint", "quart", "gallon"];
    private static string Pluralize(string unit, double qty) =>
        qty != 1 && Pluralizable.Contains(unit) ? unit + "s" : unit;

    // Measure families + conversion to a base unit (volume → tsp, weight → g) so mixed units within a family sum.
    private static string Family(string u) => u switch
    {
        "tsp" or "tbsp" or "cup" or "pint" or "quart" or "gallon" or "ml" or "l" => "vol",
        "g" or "kg" or "lb" or "oz" => "weight",
        _ => "other",
    };
    private static double BaseFactor(string u) => u switch
    {
        "tsp" => 1, "tbsp" => 3, "cup" => 48, "pint" => 96, "quart" => 192, "gallon" => 768, "ml" => 0.202884, "l" => 202.884,
        "g" => 1, "kg" => 1000, "lb" => 453.592, "oz" => 28.3495,
        _ => 1,
    };
    private static double Round(double v) => Math.Round(v * 4, MidpointRounding.AwayFromZero) / 4;   // nearest 1/4
    private static string FormatVolume(double tsp)   // base = tsp
    {
        if (tsp >= 48) return $"{Fmt(Round(tsp / 48))} {Pluralize("cup", tsp / 48)}";
        if (tsp >= 3) return $"{Fmt(Round(tsp / 3))} tbsp";
        return $"{Fmt(Round(tsp))} tsp";
    }
    private static string FormatWeight(double g)     // base = g
    {
        if (g >= 453.592) return $"{Fmt(Round(g / 453.592))} lb";
        if (g >= 28.3495) return $"{Fmt(Round(g / 28.3495))} oz";
        return $"{Fmt(Round(g))} g";
    }

    private static string Fmt(double v) => v == Math.Floor(v) ? ((long)v).ToString() : v.ToString("0.##", CultureInfo.InvariantCulture);
}
