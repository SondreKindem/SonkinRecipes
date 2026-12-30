using System.Globalization;
using System.Text.RegularExpressions;

namespace SonkinRecipes.Core;

/// <summary>Everything one person has to buy, in the <c>shopping-list/1</c> format.</summary>
public sealed record ShoppingList
{
    public const string CurrentFormat = "shopping-list/1";

    public string Format { get; set; } = CurrentFormat;
    public List<ShoppingItem> Items { get; set; } = [];
}

/// <summary>
/// One ingredient of one recipe, or something a person wrote. The same food from several recipes stays apart here,
/// and is only added up when it is shown, so the list always knows what each part is for.
/// </summary>
public sealed partial record ShoppingItem
{
    public string Id { get; set; } = "";

    /// <summary>What to buy, without the amount. A line whose amount cannot be read is here whole.</summary>
    public string Name { get; set; } = "";
    public decimal? Amount { get; set; }
    public decimal? AmountMax { get; set; }
    public string? Unit { get; set; }
    public bool Done { get; set; }
    public string? RecipeId { get; set; }

    /// <summary>What the recipe was called when this was added.</summary>
    public string? RecipeTitle { get; set; }
    public string? Language { get; set; }

    /// <summary>Reads a line that a person wrote, such as "2 l milk".</summary>
    public static ShoppingItem Parse(string line) => From(IngredientParser.Parse(line));

    /// <param name="factor">What the amounts are multiplied by, for another number of servings.</param>
    public static ShoppingItem From(Ingredient ingredient, decimal factor = 1, Recipe? recipe = null)
    {
        var item = new ShoppingItem { RecipeId = recipe?.Id, RecipeTitle = recipe?.Title, Language = recipe is null ? null : RecipeLanguage.Of(recipe) };
        var parts = IngredientParser.Split(ingredient);
        if (parts.Amount == "" || parts.Name == "") return item with { Name = ingredient.Text };
        // Only half of "1 lb 4 oz beef" would be multiplied, and "1 cup/240 ml flour" says the same twice.
        if (UnitConverter.HasSecondAmount(ingredient)) return item with { Name = factor == 1 ? ingredient.Text : $"{factor.ToString("0.##", CultureInfo.CurrentCulture)} × {ingredient.Text}" };
        return item with { Name = parts.Name, Unit = parts.Unit == "" ? null : parts.Unit, Amount = ingredient.Amount * factor, AmountMax = ingredient.AmountMax * factor };
    }

    /// <summary>Everything in a recipe that has a list of ingredients.</summary>
    public static IEnumerable<ShoppingItem> From(Recipe recipe, decimal? servings)
    {
        var factor = servings is { } wanted && recipe.Servings is { } usual ? wanted / usual : 1;
        return (recipe.Ingredients ?? []).SelectMany(g => g.Items).Where(i => i.Text != "").Select(i => From(i, factor, recipe));
    }

    /// <summary>The food without how it is prepared: "onions, finely chopped" is "onions".</summary>
    public string Food
    {
        get
        {
            var end = Name.IndexOfAny([',', '(', ';']);
            var food = end > 0 ? Name[..end].Trim() : Name;
            return ForWhat().Replace(food, "");
        }
    }

    /// <summary>The same for two items that are the same food, so "Onion" and "onions" are bought together.</summary>
    public string FoodKey
    {
        get
        {
            var key = Food.ToLowerInvariant();
            return key.Length <= 3 || key.EndsWith("ss") ? key
                : key.EndsWith("ies") ? $"{key[..^3]}y"
                : key.EndsWith("oes") ? key[..^2]
                : key.EndsWith('s') ? key[..^1]
                : key;
        }
    }

    [GeneratedRegex(@"\s+(?:to taste|to serve|for (?:serving|frying|garnish)|etter smak|til (?:servering|steking|pynt))$", RegexOptions.IgnoreCase)]
    private static partial Regex ForWhat();
}

/// <summary>The same food from one or more recipes, shown as one thing to buy.</summary>
public sealed record ShoppingRow(string Key, bool Done, List<ShoppingItem> Items)
{
    /// <summary>In the order they were added. What is still to buy is never put together with what is bought.</summary>
    public static List<ShoppingRow> Combine(IEnumerable<ShoppingItem> items) =>
        items.GroupBy(i => (i.FoodKey, i.Done)).Select(g => new ShoppingRow(g.Key.FoodKey, g.Key.Done, g.ToList())).ToList();

    public string Name
    {
        get
        {
            var name = Items.Any(i => !i.Name.Equals(Items[0].Name, StringComparison.OrdinalIgnoreCase)) ? Items[0].Food : Items[0].Name;
            return char.ToUpper(name[0], CultureInfo.CurrentCulture) + name[1..];
        }
    }

    /// <summary>What the food is for, each recipe once.</summary>
    public List<string> Recipes => Items.Select(i => i.RecipeTitle).OfType<string>().Distinct().ToList();

    /// <summary>All of it added up, such as "3 dl" or "200 g + 1 can". Empty when no amount is known.</summary>
    public string Amount(UnitSystem system)
    {
        var known = Items.Where(i => i.Amount is not null).ToList();
        if (known.Count == 0) return "";
        return UnitConverter.Sum(known, system) + (known.Count < Items.Count ? " + more" : "");
    }
}

public sealed record ShoppingTick(List<string> Ids, bool Done);

public sealed record ShoppingRemoval(List<string> Ids);

public static class ShoppingRules
{
    public const int MaxItems = 1000, MaxNameLength = 300;

    /// <summary>Trims text and removes what is empty.</summary>
    public static void Normalize(List<ShoppingItem> items)
    {
        // JSON from other programs can hold null where the format has a value.
        items.RemoveAll(i => string.IsNullOrWhiteSpace(i?.Name));
        foreach (var item in items)
        {
            item.Name = item.Name.Trim();
            item.Unit = RecipeRules.Clean(item.Unit);
            item.RecipeId = RecipeRules.Clean(item.RecipeId);
            item.RecipeTitle = RecipeRules.Clean(item.RecipeTitle);
            item.Language = RecipeRules.Clean(item.Language);
        }
    }

    public static List<string> Validate(List<ShoppingItem> items)
    {
        List<string> errors = [];
        if (items.Any(i => i.Name.Length > MaxNameLength || i.Unit?.Length > MaxNameLength || i.RecipeTitle?.Length > RecipeRules.MaxTitleLength))
            errors.Add($"Each thing on the list can be at most {MaxNameLength} characters.");
        if (items.Any(i => i.Amount <= 0 || i.AmountMax < i.Amount || (i.Amount is null && i.AmountMax is not null))) errors.Add("Amounts must be above 0.");
        return errors;
    }
}
