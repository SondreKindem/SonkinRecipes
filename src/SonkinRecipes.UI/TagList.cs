using SonkinRecipes.Core;

namespace SonkinRecipes.UI;

/// <summary>Finding and suggesting tags. A tag can be any words; nothing here limits which ones.</summary>
public static class TagList
{
    static readonly StringComparer Same = StringComparer.CurrentCultureIgnoreCase;

    /// <summary>Shows what tags can be used for, until the household has enough of its own.</summary>
    static readonly string[] Ideas =
    [
        "Chicken", "Slow cooker", "Italian", "Air fryer", "Beef", "Quick", "Vegetarian", "Fish",
        "Pork", "Lamb", "Turkey", "Game", "Seafood", "Vegan",
        "Oven", "Grill", "Pressure cooker", "One pot", "Wok",
        "Norwegian", "Mexican", "Indian", "Chinese", "Thai", "Japanese", "Greek", "French", "Spanish", "American",
        "Breakfast", "Lunch", "Dinner", "Dessert", "Baking", "Soup", "Freezes well", "Weekend",
    ];

    /// <summary>All tags of the recipes with how many have each, the most used first. Capital letters make no difference.</summary>
    /// <param name="among">The recipes that decide how a tag is spelled, so that it looks the same when only some are counted.</param>
    public static List<(string Name, int Count)> Count(IEnumerable<RecipeSummary> recipes, IEnumerable<RecipeSummary>? among = null)
    {
        recipes = recipes.ToList();
        var spellings = (among ?? recipes).SelectMany(r => r.Tags).GroupBy(t => t, Same)
            .ToDictionary(g => g.Key, g => g.GroupBy(t => t).MaxBy(spelling => spelling.Count())!.Key, Same);
        return recipes.SelectMany(r => r.Tags)
            .GroupBy(t => t, Same)
            .Select(g => (Name: spellings.GetValueOrDefault(g.Key, g.Key), Count: g.Count()))
            .OrderByDescending(t => t.Count).ThenBy(t => t.Name, Same)
            .ToList();
    }

    /// <summary>Whether the recipe has every one of the tags.</summary>
    public static bool HasAll(RecipeSummary recipe, IEnumerable<string> tags) => tags.All(t => recipe.Tags.Contains(t, Same));

    public static bool Contains(IEnumerable<string> tags, string tag) => tags.Contains(tag, Same);

    /// <summary>
    /// Tags that the recipe itself speaks for, so that they only have to be accepted: what can be read from its words,
    /// and the household's own tags that it mentions.
    /// </summary>
    /// <param name="known">The tags already in use, the most used first.</param>
    public static List<string> Fitting(RecipeWords recipe, IReadOnlyCollection<string> known) => TagGuess.Read(recipe, known)
        .Concat(known.Where(t => !TagGuess.Knows(t) && HasWordStart(string.Join('\n', recipe.Title, recipe.About, recipe.Ingredients, recipe.Steps), t)))
        .Distinct(Same)
        .ToList();

    /// <summary>Tags to offer while typing or for choosing. With something typed, those with a word that starts with it.</summary>
    /// <param name="known">The tags already in use, the most used first.</param>
    public static List<string> Suggest(string typed, IEnumerable<string> known, IEnumerable<string> chosen, int max = 8)
    {
        typed = typed.Trim();
        return known.Concat(Ideas)
            .Distinct(Same)
            .Except(chosen, Same)
            .Where(t => typed == "" || HasWordStart(t, typed))
            .OrderByDescending(t => typed != "" && t.StartsWith(typed, StringComparison.CurrentCultureIgnoreCase))
            .Take(max)
            .ToList();
    }

    /// <summary>Only the start has to fit, so that "Kylling" is found in "kyllingfilet".</summary>
    static bool HasWordStart(string text, string start)
    {
        for (var at = 0; (at = text.IndexOf(start, at, StringComparison.OrdinalIgnoreCase)) >= 0; at++)
            if (at == 0 || !char.IsLetterOrDigit(text[at - 1])) return true;
        return false;
    }
}
