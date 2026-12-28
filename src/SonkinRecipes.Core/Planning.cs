using System.Text.Json.Nodes;

namespace SonkinRecipes.Core;

/// <summary>Dishes served together as one meal, in the <c>menu/1</c> format. Only the title has to be filled in.</summary>
public sealed record Menu
{
    public const string CurrentFormat = "menu/1";

    public string Format { get; set; } = CurrentFormat;
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";

    /// <summary>Markdown.</summary>
    public string? Description { get; set; }

    /// <summary>How many people it is for.</summary>
    public decimal? Servings { get; set; }
    public List<MenuSection>? Sections { get; set; }
    public List<string>? Tags { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }

    /// <summary>Anything without a field of its own. Must be kept even when it is not understood.</summary>
    public JsonObject? Extra { get; set; }

    public IEnumerable<Dish> Dishes() => (Sections ?? []).SelectMany(s => s.Items);
}

public sealed record MenuSection
{
    /// <summary>Such as "Dessert".</summary>
    public string? Name { get; set; }
    public List<Dish> Items { get; set; } = [];
}

/// <summary>A recipe, or only words such as "Ice cream from the shop". Text beside a recipe is shown instead of its title.</summary>
public sealed record Dish
{
    public string? RecipeId { get; set; }
    public string? Text { get; set; }

    /// <summary>Goes before the menu's number for this dish.</summary>
    public decimal? Servings { get; set; }
    public string? Note { get; set; }
}

/// <summary>What is planned for seven days, in the <c>week-plan/1</c> format.</summary>
public sealed record WeekPlan
{
    public const string CurrentFormat = "week-plan/1";

    public string Format { get; set; } = CurrentFormat;
    public string Id { get; set; } = "";

    /// <summary>The first of the seven days, always a Monday.</summary>
    public DateOnly StartDate { get; set; }
    public string? Title { get; set; }

    /// <summary>Markdown.</summary>
    public string? Notes { get; set; }
    public List<PlannedMeal>? Entries { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }

    /// <summary>Null for a week that nobody has planned anything in.</summary>
    public DateTimeOffset? UpdatedAt { get; set; }

    /// <summary>Anything without a field of its own. Must be kept even when it is not understood.</summary>
    public JsonObject? Extra { get; set; }

    /// <summary>The first day of the week that a day is in.</summary>
    public static DateOnly StartOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
}

/// <summary>A recipe, a menu or only words, such as "Leftovers". One meal can have several.</summary>
public sealed record PlannedMeal
{
    /// <summary>Null means some time this week.</summary>
    public DateOnly? Date { get; set; }

    /// <summary>Any text, but usually one of <see cref="Meals"/>.</summary>
    public string? Meal { get; set; }
    public string? RecipeId { get; set; }
    public string? MenuId { get; set; }
    public string? Text { get; set; }

    /// <summary>How many to cook for.</summary>
    public decimal? Servings { get; set; }
    public string? Note { get; set; }

    public bool IsAt(DateOnly? date, string? meal) => Date == date && string.Equals(Meal, meal, StringComparison.OrdinalIgnoreCase);
}

public static class Meals
{
    public const string Lunch = "lunch", Dinner = "dinner";

    /// <summary>The meals that every day has a place for.</summary>
    public static readonly IReadOnlyList<string> Usual = [Lunch, Dinner];
}

/// <param name="Dishes">What the dishes are called, in order.</param>
/// <param name="Recipes">The first few recipes in it, to show pictures of.</param>
public sealed record MenuSummary(string Id, string Title, List<string> Dishes, List<RecipeSummary>? Recipes = null)
{
    public const int MaxRecipes = 3;
}

/// <summary>Who a person plans weeks with.</summary>
/// <param name="People">Everyone else on the server.</param>
/// <param name="Owners">Those of them who have added this person to their own weeks.</param>
public sealed record WeekSharing(List<WeekPerson> People, List<WeekPerson> Owners);

/// <param name="Added">Whether they can see and change this person's weeks.</param>
/// <param name="HasPassword">Tells two accounts with the same name apart, since only the first admin has a password.</param>
public sealed record WeekPerson(string Id, string Name, bool Added, bool HasPassword);
