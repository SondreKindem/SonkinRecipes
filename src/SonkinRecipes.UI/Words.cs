using System.Globalization;
using SonkinRecipes.Core;

namespace SonkinRecipes.UI;

/// <summary>Numbers as people say them.</summary>
public static class Words
{
    public static string Found(int recipes) => recipes switch { 0 => "No recipes match", 1 => "1 recipe", _ => $"{recipes} recipes" };

    public static string? Minutes(decimal? minutes)
    {
        if (minutes is not { } total) return null;
        if (total < 60) return $"{total:0.#} min";
        var hours = Math.Floor(total / 60);
        var rest = total - hours * 60;
        return rest == 0 ? $"{hours:0} h" : $"{hours:0} h {rest:0.#} min";
    }

    public static string Servings(decimal servings) => servings == 1 ? "1 serving" : $"{servings:0.##} servings";

    /// <summary>The address of a recipe, with the amounts for this many people.</summary>
    public static string RecipeLink(string id, decimal? servings) =>
        $"recipes/{id}" + (servings is { } count ? $"?servings={count.ToString(CultureInfo.InvariantCulture)}" : "");

    /// <summary>What is worth knowing about a recipe in a list.</summary>
    public static string Details(RecipeSummary recipe) =>
        Minutes(recipe.Minutes) ?? (recipe.DescriptionOnly ? "Description" : recipe.Servings is { } servings ? Servings(servings) : "Ingredients and steps");

    /// <summary>A person's name. Two accounts can have the same one, and then this says which of them has the password.</summary>
    public static string NameOf(WeekPerson person, IEnumerable<WeekPerson> among) =>
        person.HasPassword && among.Any(p => p.Id != person.Id && p.Name == person.Name) ? $"{person.Name} (password account)" : person.Name;

    /// <summary>Such as "Kari's".</summary>
    public static string Whose(WeekPerson person, IEnumerable<WeekPerson> among) => $"{NameOf(person, among)}'s";

    /// <summary>Why there is no shopping list to show.</summary>
    /// <param name="owner">Whose list was asked for. Null for the person's own.</param>
    public static string NoShoppingList(WeekPerson? owner) =>
        owner is null ? "This server is too old for shopping lists. Update it to use them." : "This shopping list is no longer shared with you.";

    public static string Dishes(MenuSummary menu) => menu.Dishes.Count == 0 ? "No dishes yet" : string.Join(", ", menu.Dishes);
}
