using SonkinRecipes.Core;

namespace SonkinRecipes.UI;

/// <summary>How recipes look: the colour behind them, the drawn plate when there is no photo, and the size of long titles.</summary>
public static class Looks
{
    // The first drawing with a word that is in the tag is used, so "Fiskekaker" gives a fish and not a cake.
    static readonly (string Drawing, string[] Words)[] Drawings =
    [
        ("soup", ["suppe", "soup", "gryte", "stew"]),
        ("fish", ["fisk", "fish", "sjømat", "seafood", "laks", "salmon", "torsk", "reke", "shrimp"]),
        ("porridge", ["grøt", "porridge"]),
        ("pasta", ["pasta", "spaghetti", "lasagne", "nudler", "noodle"]),
        ("meat", ["kjøtt", "meat", "kylling", "chicken", "beef", "biff", "svin", "pork", "lammekj"]),
        ("vegetables", ["grønnsak", "grønsak", "vegetable", "vegetar", "vegan", "salat", "salad"]),
        ("breakfast", ["frokost", "frukost", "breakfast", "brunch"]),
        ("dessert", ["dessert"]),
        ("cake", ["kake", "cake"]),
        ("baking", ["bakst", "baking", "gjærbakst", "brød", "bread", "boller"]),
    ];

    /// <summary>The name of the drawing that fits a recipe's tags. The first tag that says something decides.</summary>
    public static string Drawing(IEnumerable<string>? tags) => (tags ?? [])
        .Select(tag => Drawings.FirstOrDefault(d => d.Words.Any(w => tag.Contains(w, StringComparison.CurrentCultureIgnoreCase))).Drawing)
        .FirstOrDefault(drawing => drawing is not null) ?? "other";

    public static string DrawingUrl(string drawing) => $"_content/SonkinRecipes.UI/plates/{drawing}.svg";

    /// <summary>The style for a recipe's colour. A server or draft that has not given it one gets the first.</summary>
    public static string Color(string? color) => $"on {(RecipeColors.All.Contains(color) ? color : RecipeColors.All[0])}";

    /// <summary>The colours in turn, for things that have none of their own.</summary>
    public static string Color(int place) => Color(RecipeColors.All[(place + 2) % RecipeColors.All.Count]);

    /// <summary>The style that makes room for a long title or a long word in it.</summary>
    public static string TitleSize(string title)
    {
        var longest = title.Split([' ', '-']).Max(word => word.Length);
        return longest > 16 || title.Length > 45 ? "small" : longest > 12 || title.Length > 24 ? "medium" : "";
    }
}
