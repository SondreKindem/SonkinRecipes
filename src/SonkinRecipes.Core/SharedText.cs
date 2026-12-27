using System.Text.RegularExpressions;

namespace SonkinRecipes.Core;

/// <summary>Works out what another app shared. Browsers often put the page's title beside the link.</summary>
public static partial class SharedText
{
    const int LongestTitle = 300;

    /// <summary>The link that was shared, or null when the text is worth reading itself.</summary>
    public static string? LinkIn(string? text)
    {
        if (text is null || Link().Match(text) is not { Success: true } found) return null;
        // A caption or message this long holds the recipe, and a link in it is only a source.
        if (text.Length - found.Length > LongestTitle) return null;
        return found.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '"', '\'', '»', '”');
    }

    [GeneratedRegex(@"https?://\S+", RegexOptions.IgnoreCase)]
    private static partial Regex Link();
}
