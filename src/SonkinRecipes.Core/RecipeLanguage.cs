using System.Text.RegularExpressions;

namespace SonkinRecipes.Core;

/// <summary>The language of a recipe, so that screen readers can read it with the right voice.</summary>
public static partial class RecipeLanguage
{
    /// <summary>What the recipe says itself, or else a guess between Norwegian, Swedish and English. Null when it is hard to tell.</summary>
    public static string? Of(Recipe recipe)
    {
        if (recipe.Language is { } said && Code().IsMatch(said)) return said;
        var text = string.Join('\n', new[] { recipe.Title, recipe.Description }
            .Concat((recipe.Ingredients ?? []).SelectMany(g => g.Items).Select(i => i.Text))
            .Concat((recipe.Steps ?? []).SelectMany(g => g.Items).Select(s => s.Text)));

        // "And" is a duck in Norwegian, so one English word is not enough.
        (string Code, int Count, int Least)[] found =
            [("nb", Norwegian().Count(text), 1), ("sv", Swedish().Count(text), 1), ("en", English().Count(text), 2)];
        var best = found.MaxBy(f => f.Count);
        return best.Count >= best.Least && found.All(f => f.Code == best.Code || f.Count * 2 <= best.Count) ? best.Code : null;
    }

    [GeneratedRegex(@"^[a-z]{2,3}([-_][a-z0-9]+)*$", RegexOptions.IgnoreCase)]
    private static partial Regex Code();

    // Only words that the other languages do not share. Danish counts as Norwegian, which is close enough to read aloud.
    [GeneratedRegex(@"\b(?:og|til|ikke|fra|ved|\w*[æø]\w*)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Norwegian();

    [GeneratedRegex(@"\b(?:och|till|inte|från|vid)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Swedish();

    [GeneratedRegex(@"\b(?:and|the|of|with|until|or|into|from)\b", RegexOptions.IgnoreCase)]
    private static partial Regex English();
}
