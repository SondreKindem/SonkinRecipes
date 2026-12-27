namespace SonkinRecipes.UI;

/// <summary>Numbers as people say them.</summary>
public static class Words
{
    public static string? Minutes(decimal? minutes)
    {
        if (minutes is not { } total) return null;
        if (total < 90) return $"{total:0.#} min";
        var hours = Math.Floor(total / 60);
        var rest = total - hours * 60;
        return rest == 0 ? $"{hours:0} h" : $"{hours:0} h {rest:0.#} min";
    }

    public static string Servings(decimal servings) => servings == 1 ? "1 serving" : $"{servings:0.##} servings";
}
