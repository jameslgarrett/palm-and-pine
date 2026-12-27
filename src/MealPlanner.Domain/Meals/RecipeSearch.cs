using System.Text.RegularExpressions;
using MealPlanner.Domain.Entities;

namespace MealPlanner.Domain.Meals;

/// <summary>Finds recipes by their name and by what goes into them. Each word has to be in the name or in an ingredient, so "lemon spinach" finds what has both.</summary>
public sealed partial class RecipeSearch
{
    private readonly List<(string Text, Regex InIngredient)> _words;
    private readonly bool _isAboutBroth;

    public RecipeSearch(string query)
    {
        _words = [.. Words().Matches(Plain(query)).Select(w => w.Value).Distinct().Select(w => (w, Pattern(w)))];
        _isAboutBroth = Broth().IsMatch(Plain(query));
    }

    /// <summary>Whether this recipe is one, and which ingredients say so. None when its name says it already. Null: it isn't one.</summary>
    public IReadOnlyList<string>? Find(string name, IEnumerable<string> ingredients)
    {
        var title = Plain(name);
        var others = _words.FindAll(w => !title.Contains(w.Text) && !w.InIngredient.IsMatch(title));
        if (others.Count == 0) return [];

        // Nobody who looks for chicken wants every soup with chicken broth.
        var inside = ingredients.Select(i => (Name: GroceryName.InShort(i) is { Length: > 0 } inShort ? inShort : i, Text: Plain(i)))
            .Where(i => _isAboutBroth || !Broth().IsMatch(i.Text)).ToList();
        if (!others.TrueForAll(w => inside.Exists(i => w.InIngredient.IsMatch(i.Text)))) return null;
        var whole = inside.FindAll(i => others.TrueForAll(w => w.InIngredient.IsMatch(i.Text)));   // sour cream, and not cream cheese too
        return [.. (whole.Count > 0 ? whole : inside.FindAll(i => others.Exists(w => w.InIngredient.IsMatch(i.Text)))).Select(i => i.Name).Distinct()];
    }

    private static string Plain(string text) => GroceryName.Plain(text).ToLowerInvariant();

    /// <summary>A word counts from its beginning, while somebody is still typing. In the plural it is complete: "eggs" are no eggplant.</summary>
    private static Regex Pattern(string word)
    {
        var one = GroceryName.Singular(word);
        return new(one != word ? $@"\b(?:{one}|{word})\b" : word.EndsWith('y') ? $@"\b(?:{word}|{word[..^1]}ies)" : $@"\b{word}", RegexOptions.CultureInvariant);
    }

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex Words();

    [GeneratedRegex(@"\b(?:broths?|stock|bouillon)\b")]
    private static partial Regex Broth();
}
