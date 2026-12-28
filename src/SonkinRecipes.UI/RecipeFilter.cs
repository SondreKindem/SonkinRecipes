namespace SonkinRecipes.UI;

/// <summary>What the recipe list was last narrowed down to, so that the way back from a recipe leads there again.</summary>
public sealed class RecipeFilter
{
    /// <summary>The address of the recipe list as it was last seen.</summary>
    public string LastAddress { get; set; } = "";

    /// <summary>The address of the recipe list with only the recipes that fit all of this.</summary>
    public static string AddressOf(string search, IEnumerable<string> tags, bool descriptions)
    {
        var parts = tags.Select(t => $"tag={Uri.EscapeDataString(t)}").ToList();
        if (search.Trim() != "") parts.Insert(0, $"q={Uri.EscapeDataString(search)}");
        if (descriptions) parts.Add("descriptions=true");
        return parts.Count == 0 ? "" : $"?{string.Join('&', parts)}";
    }

    public static string AddressOf(string tag) => AddressOf("", [tag], false);
}
