using System.Text.RegularExpressions;
using MealPlanner.Domain.Entities;

namespace MealPlanner.Domain.Meals;

/// <summary>
/// Something a person doesn't eat, as they typed it ("Shellfish", "peanut allergy", "vegetarian"), and how to find it among the
/// ingredients of a recipe. It goes by names only, so it can miss what an ingredient doesn't say about itself.
/// </summary>
public sealed partial class AvoidedFood
{
    // Everything in here is compared word by word, without plurals. A star stands for any beginning: *bread is flatbread too.
    // Not: names that only sound like it. Hidden: what usually has it inside, which matters to somebody who can't eat it, and
    // is no reason to bother somebody who just doesn't like it. FreeOf: other words for it, as in "nut-free" for peanuts.
    private sealed record Kind(string Called, string Has = "", string Not = "", string Hidden = "", string Includes = "", bool OfAnimals = false, bool InVeganFoodToo = true, string FreeOf = "");

    private const string PlantMilk = "almond, oat, soy, coconut, rice, cashew, hemp, macadamia, pea, nut, plant, non dairy, dairy free";

    private static readonly Kind[] Kinds =
    [
        new("shellfish, crustacean, mollusk, shell fish", "shellfish, shrimp, prawn, crab, crabmeat, lobster, langoustine, crawfish, crayfish, clam, mussel, oyster, scallop, squid, calamari, octopus, cockle, abalone",
            Not: "oyster mushroom, oyster cracker, crab apple", Hidden: "surimi, seafood, bouillabaisse, cioppino", OfAnimals: true),
        new("shrimp, prawn", "shrimp, prawn", OfAnimals: true),
        new("fish, finned fish", "*fish, salmon, lox, cod, tilapia, halibut, trout, snapper, mahi mahi, mahi, tuna, ahi, anchovy, sardine, haddock, sea bass, bass, mackerel, herring, pollock, flounder, sole, grouper, branzino, barramundi, eel, caviar, roe",
            Not: "shellfish, crawfish, crayfish, cuttlefish", Hidden: "fish sauce, worcestershire, worcestershire sauce, caesar dressing, bonito, dashi, surimi, seafood", OfAnimals: true),
        new("seafood", "seafood", Includes: "fish, shellfish"),
        new("peanut, groundnut", "peanut", Hidden: "satay, mixed nut, chopped nut", FreeOf: "nut"),
        new("tree nut", "almond, walnut, pecan, cashew, pistachio, hazelnut, macadamia, pine nut, brazil nut, chestnut, mixed nut, nut, praline, marzipan, frangipane",
            Not: "water chestnut, tiger nut", Hidden: "pesto, nutella, amaretto, amaretti, granola, baklava", FreeOf: "nut"),
        new("nut, all nut", Includes: "peanut, tree nut"),
        new("dairy, milk, lactose, casein, milk product, cow milk", "dairy, milk, buttermilk, half and half, cream, *cream, creme fraiche, creamer, butter, ghee, yogurt, yoghurt, kefir, whey, casein, custard, dulce de leche",
            Not: $"{{{PlantMilk}}} milk, {{{PlantMilk}}} cream, {{{PlantMilk}}} creamer, {{{PlantMilk}}} yogurt, {{{PlantMilk}}} butter, {{{PlantMilk}}} cheese, cream of coconut, cream of tartar, "
                + "peanut butter, sunflower butter, seed butter, cocoa butter, apple butter, sunflower seed butter, butter lettuce, butter bean, butter squash",
            Hidden: "ranch, ranch dressing, alfredo, alfredo sauce, bechamel, pesto, milk chocolate, white chocolate, caesar dressing", Includes: "cheese", InVeganFoodToo: false),
        new("cheese", "cheese, *cheese, cheddar, feta, parmesan, parmigiano, parmigiano reggiano, pecorino, mozzarella, ricotta, mascarpone, gouda, gruyere, provolone, monterey jack, pepper jack, colby jack, swiss, asiago, romano, cotija, queso, queso fresco, halloumi, paneer, brie, burrata, camembert, gorgonzola, manchego, havarti, fontina, munster",
            Not: $"{{{PlantMilk}}} cheese, swiss chard", Hidden: "alfredo sauce, pesto", InVeganFoodToo: false, FreeOf: "dairy, lactose, milk"),
        new("butter", "butter, ghee", Not: "peanut butter, almond butter, cashew butter, nut butter, seed butter, sunflower butter, cocoa butter, apple butter, butter lettuce, butter bean, butter squash", InVeganFoodToo: false),
        new("egg", "egg, egg white, egg yolk, yolk, eggnog", Hidden: "mayonnaise, mayo, aioli, meringue, hollandaise, custard, tartar sauce, brioche, challah, ladyfinger, caesar dressing", InVeganFoodToo: false),
        new("gluten, wheat, celiac, coeliac, celiac disease", "gluten, wheat, flour, semolina, matzo, *bread, *crumb, panko, pasta, spaghetti, penne, macaroni, linguine, fettuccine, rigatoni, lasagna, ziti, rotini, farfalle, fusilli, tagliatelle, pappardelle, ravioli, tortellini, gnocchi, orzo, noodle, ramen, udon, couscous, bulgur, barley, rye, farro, spelt, seitan, freekeh, tortilla, wrap, bun, roll, bagel, pita, naan, baguette, ciabatta, brioche, challah, croissant, sourdough, muffin, cracker, crouton, stuffing, puff pastry, pastry, phyllo, pie crust, pizza crust, pizza dough, dough, wonton, malt, beer",
            Not: "{almond, coconut, rice, corn, chickpea, oat, tapioca, cassava, buckwheat, potato, masa, sorghum, millet, quinoa, lupin} flour, corn tortilla, {rice, glass, zucchini, shirataki, kelp, sweet potato, mung bean, bean thread, konjac, palmini, cellophane} noodle, {rice, chickpea, lentil, corn, quinoa, palmini, hearts of palm} {pasta, spaghetti, penne, macaroni, linguine}, buckwheat, tortilla chip, corn chip, rice cracker, rice wrap, spaghetti squash, lettuce wrap, plastic wrap, coconut wrap, egg white wrap, sweetbread, beer vinegar, ginger beer, root beer, malted milk",
            Hidden: "soy sauce, teriyaki, teriyaki sauce, hoisin, hoisin sauce, oyster sauce, cream of mushroom soup, imitation crab, surimi"),
        new("soy, soya, soybean", "soy, soya, soybean, tofu, tempeh, edamame, miso, tamari, natto", Hidden: "teriyaki, teriyaki sauce, hoisin, hoisin sauce, ponzu, gochujang, worcestershire sauce, vegan sausage"),
        new("sesame, sesame seed", "sesame, tahini, halva, gomasio", Hidden: "hummus, zaatar, everything bagel, everything seasoning, furikake, baba ganoush"),
        new("pork, pig", "pork, bacon, ham, prosciutto, pancetta, guanciale, carnitas, chorizo, bratwurst, salami, pepperoni, capicola, soppressata, mortadella, lard, spare rib, baby back rib",
            Not: "{chicken, turkey, beef, lamb, duck, salmon, tuna, coconut, mushroom} {bacon, ham, chorizo, bratwurst, salami, pepperoni}", Hidden: "sausage, andouille, kielbasa, hot dog, meatball, gelatin", OfAnimals: true),
        new("beef", "beef, *steak, brisket, ribeye, rib eye, sirloin, chuck roast, pot roast, short rib, veal, pastrami, corned beef, bresaola, bison",
            Not: "beefsteak tomato, {cauliflower, cabbage, mushroom, portobello, tuna, salmon, swordfish, halibut, pork, ham, turkey, lamb, tofu, eggplant} steak", Hidden: "hot dog, meatball, meatloaf, gelatin", OfAnimals: true),
        new("lamb, mutton", "lamb, mutton", Not: "lamb lettuce", Hidden: "merguez, gyro", OfAnimals: true),
        new("red meat", "venison, elk, goat, liver", Not: "goat cheese, goat milk", Includes: "pork, beef, lamb", OfAnimals: true),
        new("chicken", "chicken, rotisserie", Hidden: "chicken broth, chicken stock, chicken bouillon, schmaltz", OfAnimals: true),
        new("poultry", "turkey, duck, goose, quail, cornish hen, hen, drumstick", Includes: "chicken", OfAnimals: true),
        new("meat, animal", "meat, *meat, meatball, meatloaf, sausage, andouille, kielbasa, hot dog, frankfurter, burger, *burger, rabbit, pate, bone broth, tallow",
            Not: "{black bean, bean, mushroom, salmon, tuna, crab, shrimp, fish} burger, *burger bun, hot dog bun, crabmeat, crab meat, coconut meat, meat thermometer", Hidden: "gelatin", Includes: "red meat, poultry", OfAnimals: true),
        new("honey", "honey", Not: "honeydew, honeycrisp apple", InVeganFoodToo: false),
        new("vegetarian, veggie, plant eater", Includes: "meat, fish, shellfish"),
        new("vegan, plant based, animal product", Includes: "meat, fish, shellfish, dairy, egg, honey"),
        new("pescatarian, pescetarian", Includes: "meat"),
        new("alcohol, booze", "wine, beer, vodka, rum, bourbon, whiskey, whisky, brandy, sherry, marsala, vermouth, sake, tequila, mezcal, cognac, liqueur, champagne, prosecco, kahlua, gin, port, mirin, kirsch, limoncello, triple sec, hard cider, amaretto, stout, lager",
            Not: "wine vinegar, red wine vinegar, white wine vinegar, rice wine vinegar, sherry vinegar, champagne vinegar, beer vinegar, ginger beer, root beer, rum extract, brandy extract, {non alcoholic, alcohol free, nonalcoholic} {beer, wine, gin}, port salut, beer can"),
        new("halal", Includes: "pork, alcohol"),
        new("kosher", Includes: "pork, shellfish"),
        new("spicy, hot, spice, heat, spicy thing, hot pepper", "jalapeno, serrano, habanero, cayenne, chipotle, sriracha, tabasco, hot sauce, chili flake, chile flake, red pepper flake, red chili flake, chili crisp, chili oil, gochujang, gochugaru, sambal, harissa, thai chili, thai chile, scotch bonnet, ghost pepper, hot pepper, hot paprika, buffalo sauce, spicy, wasabi, horseradish"),
        new("mushroom, fungus, fungi", "mushroom, portobello, shiitake, cremini, chanterelle, porcini, morel, truffle", Not: "chocolate truffle", Hidden: "cream of mushroom soup"),
        new("nightshade", "tomato, potato, eggplant, bell pepper, paprika, cayenne, jalapeno, chili, chile", Not: "sweet potato"),
        // "Pepper" on its own is the black one, which nobody means.
        new("bell pepper, sweet pepper, capsicum", "{bell, red, green, yellow, orange, sweet, mini} pepper, capsicum", Not: "red pepper flake, crushed red pepper, ground red pepper, green peppercorn, hot red pepper"),
        new("pepper", "{banana, chili, chile, hot, cubanelle, shishito, poblano} pepper, poblano, jalapeno, serrano, habanero, anaheim, shishito, pepperoncini", Not: "hot pepper sauce, hot pepper flake", Includes: "bell pepper"),
        new("bean", "bean, garbanzo", Not: "green bean, string bean, vanilla bean, coffee bean, cocoa bean, jelly bean, bean sprout, bean thread"),
        new("legume, pulse", "lentil, chickpea, pea, split pea", Includes: "bean, peanut, soy"),
        new("rice", "rice, risotto, arborio", Not: "{cauliflower, broccoli, hearts of palm} rice, rice {vinegar, wine, flour, paper, noodle, bran, cracker, milk}", Hidden: "rice flour, rice noodle, rice paper"),
        new("potato", "potato, tater tot, hash brown, french fry", Not: "sweet potato"),
        new("onion", "onion, shallot, scallion, leek, green onion", Hidden: "onion powder"),
        new("olive", "olive, tapenade", Not: "olive oil"),
        new("coconut", "coconut", Not: "coconut amino"),
        new("corn", "corn, polenta, grits, hominy, masa, cornmeal, *corn", Not: "peppercorn, acorn squash", Hidden: "cornstarch, corn starch, corn syrup, corn tortilla, tortilla chip"),
        new("citrus", "lemon, lime, orange, grapefruit, tangerine, clementine, yuzu", Not: "lemongrass, lemon balm"),
        new("coriander, cilantro", "cilantro, coriander", Not: "ground coriander, coriander seed, coriander powder"),
    ];

    private static readonly Dictionary<string, Kind> ByName =
        Kinds.SelectMany(kind => List(kind.Called).Select(name => (Name: Words(name), kind))).ToDictionary(k => k.Name, k => k.kind);

    private static readonly Dictionary<string, (Regex? Has, Regex? Not, Regex? Hidden)> Patterns =
        ByName.ToDictionary(k => k.Key, k => (Any(k.Value.Has), Any(k.Value.Not), Any(k.Value.Hidden)));

    /// <summary>Made without the animal in its name: a veggie burger, vegan mayo.</summary>
    [GeneratedRegex(@"\b(?:vegan|vegetarian|veggie|vegetable (?:broth|stock|bouillon|burger|patty|sausage|or)|plant based|meatless|meat free|impossible|beyond|mock|imitation meat)\b")]
    private static partial Regex OfPlants();

    [GeneratedRegex(@"\b(?:vegan|plant based|eggless|non dairy)\b")]
    private static partial Regex Vegan();

    // "low sodium", "raw fish", "keto": a name on a list of ingredients doesn't tell.
    [GeneratedRegex(@"\b(?:raw|undercooked|uncooked|rare|low|lower|high|less|reduced|too much|excess|keto|ketogenic|paleo|whole ?30|diabetic|diabetes|sodium|carb|carbs|calorie|calories|fat|cholesterol|fodmap|processed|organic|leftovers?)\b")]
    private static partial Regex CantBeTold();

    [GeneratedRegex(@"\b(?:no|not|never|nothing|any|all|anything|everything|with|very|really|severe|severely|mild|mildly|strict|strictly|allergy|allergies|allergic|intolerant|intolerance|sensitive|sensitivity|avoid|avoids|hate|hates|dislike|dislikes|without|free|cant|cannot|doesnt|dont|does|do|eat|eats|have|has|like|likes|i|im|am|is|are|a|an|the|to|of|products?|foods?|diet|disease|please|ok|okay|only a little)\b")]
    private static partial Regex Filler();

    [GeneratedRegex(@"\b(?:except(?: for)?|but not|but|apart from|other than|unless)\b")]
    private static partial Regex Except();

    [GeneratedRegex(@"\s*(?:[,;/&+]|\band\b|\bor\b|\bnor\b)\s*")]
    private static partial Regex Between();

    [GeneratedRegex(@"\b(?:mac(?:aroni)? and cheese|half and half)\b")]
    private static partial Regex OneDish();

    [GeneratedRegex(@"\([^)]*\)|[^\p{L}\d\s,;/&+]")]
    private static partial Regex Marks();

    private readonly List<string> _kinds;   // names in ByName, with everything they include
    private readonly List<Regex> _words;    // for what is no kind of its own, such as "beets"
    private readonly AvoidedFood? _butNot;

    private AvoidedFood(string typed, List<string> kinds, List<Regex> words, AvoidedFood? butNot) => (Typed, _kinds, _words, _butNot) = (typed, kinds, words, butNot);

    public string Typed { get; }

    /// <summary>Null when a list of ingredients can't tell, as with "low sodium".</summary>
    public static AvoidedFood? Read(string typed)
    {
        var text = Marks().Replace(GroceryName.Plain(typed.ToLowerInvariant()), " ");
        if (Except().Match(text) is { Success: true, Index: > 0 } except)
            return Read(typed, text[..except.Index], butNot: Read(typed, text[(except.Index + except.Length)..], butNot: null));
        return Read(typed, text, butNot: null);
    }

    private static AvoidedFood? Read(string typed, string text, AvoidedFood? butNot)
    {
        var (kinds, words) = (new List<string>(), new List<Regex>());
        foreach (var part in OneDish().IsMatch(text) ? [text] : Between().Split(text))
        {
            if (CantBeTold().IsMatch(part)) continue;
            var name = Words(Filler().Replace(part, " "));
            if (ByName.ContainsKey(name)) Add(name);
            else if (name.Length > 2) words.Add(new($@"\b{Regex.Escape(name)}\b", RegexOptions.CultureInvariant));
        }
        return kinds.Count + words.Count == 0 ? null : new(typed.Trim(), kinds, words, butNot);

        void Add(string name)
        {
            if (kinds.Contains(name)) return;
            kinds.Add(name);
            foreach (var other in List(ByName[name].Includes)) Add(Words(other));
        }
    }

    /// <param name="hiddenToo">Also what usually has it inside, such as the egg in mayonnaise: for somebody who can't eat it.</param>
    public bool IsIn(string ingredient, bool hiddenToo)
    {
        var name = Words(ingredient);
        if (_butNot?.IsIn(ingredient, hiddenToo: false) is true) return false;
        return _words.Exists(w => w.IsMatch(name) && !IsFree(name, w)) || _kinds.Exists(k =>
        {
            var (kind, (has, not, hidden)) = (ByName[k], Patterns[k]);
            if (kind.OfAnimals && OfPlants().IsMatch(name) || !kind.InVeganFoodToo && Vegan().IsMatch(name)) return false;
            if (List(kind.Called).Concat(List(kind.FreeOf)).Any(called => name.Contains(Words(called) + " free"))) return false;   // gluten-free pasta
            var rest = not?.Replace(name, "|") ?? name;
            // What only has it inside comes first: "chicken broth" is that, although it says chicken.
            if (hidden?.IsMatch(rest) is true) return hiddenToo || has?.IsMatch(hidden.Replace(rest, "|")) is true;
            return has?.IsMatch(rest) is true;
        });
    }

    private static bool IsFree(string name, Regex word) => word.Match(name) is { Success: true } m && name[(m.Index + m.Length)..].StartsWith(" free");

    /// <summary>"{almond, oat} milk, ghee" is almond milk, oat milk and ghee.</summary>
    private static IEnumerable<string> List(string names) => Groups().Split(names).Select(n => n.Trim()).Where(n => n.Length > 0).SelectMany(Each);

    private static IEnumerable<string> Each(string name)
    {
        if (Braces().Match(name) is not { Success: true } braces) return [name];
        return braces.Groups[1].Value.Split(',').SelectMany(one => Each(name[..braces.Index] + one.Trim() + name[(braces.Index + braces.Length)..]));
    }

    [GeneratedRegex(@",(?![^{]*\})")]
    private static partial Regex Groups();

    [GeneratedRegex(@"\{([^}]*)\}")]
    private static partial Regex Braces();

    private static Regex? Any(string names) => List(names).ToList() is { Count: > 0 } all
        ? new($@"\b(?:{string.Join('|', all.OrderByDescending(n => n.Length).Select(n => n.StartsWith('*') ? @"\w*" + Words(n) : Regex.Escape(Words(n))))})\b", RegexOptions.CultureInvariant)
        : null;

    [GeneratedRegex(@"[^a-z]+")]
    private static partial Regex Other();

    /// <summary>Plain words without plurals, always in the same way, so that both sides of a comparison are.</summary>
    private static string Words(string text) =>
        string.Join(' ', Other().Split(GroceryName.Plain(text.ToLowerInvariant())).Where(w => w.Length > 0).Select(One));

    private static string One(string word) => word switch
    {
        [.., 'i', 'e', 's'] when word.Length > 4 => word[..^3] + "y",
        [.., 'o', 'e', 's'] or [.., 'x', 'e', 's'] or [.., 'c', 'h', 'e', 's'] or [.., 's', 'h', 'e', 's'] or [.., 's', 's', 'e', 's'] when word.Length > 4 => word[..^2],
        [.., 's', 's'] or [.., 'u', 's'] or [.., 'i', 's'] => word,
        [.., 's'] when word.Length > 3 => word[..^1],
        _ => word,
    };
}
