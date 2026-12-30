using System.Globalization;
using SonkinRecipes.Core;

namespace SonkinRecipes.UI;

/// <summary>A week together with the recipes and menus in it, ready to be shown.</summary>
public sealed class PlannedWeek
{
    static readonly string[] MealOrder = ["breakfast", Core.Meals.Lunch, Core.Meals.Dinner];

    readonly WeekPlan _plan;
    readonly Dictionary<string, RecipeSummary> _recipes;
    readonly Dictionary<string, MenuSummary> _menus;

    PlannedWeek(WeekPlan plan, Dictionary<string, RecipeSummary> recipes, Dictionary<string, MenuSummary> menus)
    {
        (_plan, _recipes, _menus) = (plan, recipes, menus);
        Meals = Entries.Where(e => e.Date is not null).Select(e => e.Meal?.ToLowerInvariant())
            .Union(Core.Meals.Usual)
            .OrderBy(m => Array.IndexOf(MealOrder, m) is >= 0 and var place ? place : MealOrder.Length).ThenBy(m => m)
            .ToList();
    }

    public static async Task<PlannedWeek> Load(RecipeApi api, WeekPlan plan)
    {
        var entries = plan.Entries ?? [];
        var recipes = api.ListByIds(entries.Select(e => e.RecipeId));
        var menus = entries.Any(e => e.MenuId is not null) ? api.ListMenus() : Task.FromResult<List<MenuSummary>>([]);
        return new(plan, await recipes, (await menus).ToDictionary(m => m.Id));
    }

    public DateOnly Start => _plan.StartDate;
    public IEnumerable<DateOnly> Days => Enumerable.Range(0, 7).Select(Start.AddDays);
    public IReadOnlyList<PlannedMeal> Entries => _plan.Entries ?? [];

    /// <summary>The meals that each day has a place for: the usual ones, and any others that are used this week. Null is a dish without a meal.</summary>
    public IReadOnlyList<string?> Meals { get; }

    public IEnumerable<PlannedMeal> At(DateOnly day, string? meal) => Entries.Where(e => e.IsAt(day, meal));

    /// <summary>What is planned for some time this week.</summary>
    public IEnumerable<PlannedMeal> AnyDay => Entries.Where(e => e.Date is null);

    public RecipeSummary? RecipeOf(PlannedMeal entry) => _recipes.GetValueOrDefault(entry.RecipeId ?? "");

    public string TitleOf(PlannedMeal entry) => entry.Text ?? RecipeOf(entry)?.Title ?? _menus.GetValueOrDefault(entry.MenuId ?? "")?.Title ?? "Deleted";

    public string DetailsOf(PlannedMeal entry)
    {
        var recipe = RecipeOf(entry);
        var details = entry.MenuId is not null ? _menus.GetValueOrDefault(entry.MenuId) is { } menu ? Words.Dishes(menu) : null
            : recipe is not null ? Words.Details(recipe)
            : null;
        // Only worth saying when it is not what the recipe is for anyway.
        var servings = recipe is not null && entry.Servings is { } count && count != recipe.Servings ? $"for {count:0.##}" : null;
        return string.Join(", ", new[] { details, servings, entry.Note }.Where(t => !string.IsNullOrEmpty(t)));
    }

    /// <summary>Every recipe in the week, also those inside menus, in the order they will be cooked. In this week, those from before today start switched off.</summary>
    public async Task<List<ShoppingDish>> ToShopFor(RecipeApi api, DateOnly today)
    {
        var menus = (await Task.WhenAll(Entries.Select(e => e.MenuId).OfType<string>().Distinct().Select(api.GetMenu))).OfType<Menu>().ToDictionary(m => m.Id);
        return Entries.OrderBy(e => e.Date ?? DateOnly.MaxValue).ThenBy(e => Meals.ToList().IndexOf(e.Meal?.ToLowerInvariant())).SelectMany(DishesOf).ToList();

        IEnumerable<ShoppingDish> DishesOf(PlannedMeal entry)
        {
            var day = entry.Date is { } date ? DayName(date)[..3] : null;
            var past = entry.Date < today && Start == WeekPlan.StartOf(today);
            if (entry.RecipeId is { } recipe) return [new(recipe, entry.Servings, day, past)];
            return menus.GetValueOrDefault(entry.MenuId ?? "") is not { } menu ? []
                : menu.Dishes().Where(d => d.RecipeId is not null).Select(d => new ShoppingDish(d.RecipeId!, entry.Servings ?? d.Servings ?? menu.Servings, day, past));
        }
    }

    public string Name => $"Week {ISOWeek.GetWeekOfYear(Start.ToDateTime(default))}";
    public string Dates => $"{DayAndMonth(Start)} to {DayAndMonth(Start.AddDays(6))}";

    public static string DayAndMonth(DateOnly day) => day.ToString("d MMMM", CultureInfo.InvariantCulture);
    public static string ShortDate(DateOnly day) => day.ToString("d MMM", CultureInfo.InvariantCulture);
    public static string DayName(DateOnly day) => day.ToString("dddd", CultureInfo.InvariantCulture);
    public static string MealName(string? meal) => string.IsNullOrEmpty(meal) ? "Any time" : char.ToUpperInvariant(meal[0]) + meal[1..];

    /// <summary>The address of the week that a day is in.</summary>
    public static string Link(DateOnly day) => $"week/{WeekPlan.StartOf(day):O}";
}
