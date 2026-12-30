namespace SonkinRecipes.UI;

/// <summary>A recipe whose ingredients can go on the shopping list.</summary>
/// <param name="Servings">How many to buy for. Null for what the recipe is for.</param>
/// <param name="Day">The day it is planned for, such as "Mon", when it comes from a week.</param>
/// <param name="Skipped">Whether it starts switched off, because its day has passed.</param>
public sealed record ShoppingDish(string RecipeId, decimal? Servings, string? Day = null, bool Skipped = false);
