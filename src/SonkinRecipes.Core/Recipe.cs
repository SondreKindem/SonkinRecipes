using System.Text.Json.Nodes;

namespace SonkinRecipes.Core;

/// <summary>
/// A recipe in the <c>recipe/1</c> format. Only <see cref="Title"/> has to be filled in by a person.
/// A value that is unknown is null: never 0, an empty string or a guess.
/// </summary>
public sealed record Recipe
{
    public const string CurrentFormat = "recipe/1";

    public string Format { get; set; } = CurrentFormat;
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";

    /// <summary>Markdown. A short introduction, or the whole recipe when it is only a description.</summary>
    public string? Description { get; set; }
    public List<IngredientGroup>? Ingredients { get; set; }
    public List<StepGroup>? Steps { get; set; }

    /// <summary>How much it makes, as written: "4 servings", "a big pot".</summary>
    public string? Yield { get; set; }
    public decimal? Servings { get; set; }
    public decimal? PrepMinutes { get; set; }
    public decimal? CookMinutes { get; set; }

    /// <summary>Everything, resting included, so it can exceed prep and cook together.</summary>
    public decimal? TotalMinutes { get; set; }
    public List<string>? Tags { get; set; }
    public string? Nutrition { get; set; }

    /// <summary>Markdown. The household's own notes, kept apart from the recipe's words.</summary>
    public string? Notes { get; set; }
    public List<RecipeImage>? Images { get; set; }
    public RecipeSource? Source { get; set; }
    public string? Language { get; set; }

    /// <summary>One of <see cref="RecipeColors"/>, given by the server when the recipe is first saved. It never changes after that.</summary>
    public string? Color { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }

    /// <summary>Anything without a field of its own. Must be kept even when it is not understood.</summary>
    public JsonObject? Extra { get; set; }

    public bool HasStructure() => Ingredients is { Count: > 0 } || Steps is { Count: > 0 };

    /// <summary>The first stored photo, passing over imported screenshots and scans.</summary>
    public RecipeImage? Cover() => Images?.FirstOrDefault(i => i.File is not null && i.Role != ImageRoles.Original);
}

/// <summary>The pale colours that recipes are shown on, so each one can be recognized in lists and plans.</summary>
public static class RecipeColors
{
    public static readonly IReadOnlyList<string> All = ["sky", "butter", "sage", "rhubarb", "plum", "apricot"];

    /// <summary>The colour that has gone unused the longest, so recipes beside each other in a list rarely share one.</summary>
    /// <param name="recent">The colours of the recipes that are there already, newest first.</param>
    public static string Next(IEnumerable<string?> recent)
    {
        var used = recent.Distinct().ToList();
        return All.MaxBy(color => used.IndexOf(color) is >= 0 and var place ? place : int.MaxValue)!;
    }
}

public sealed record IngredientGroup
{
    public string? Name { get; set; }
    public List<Ingredient> Items { get; set; } = [];
}

/// <summary>One ingredient line. The amount, unit and item sit beside the text and never replace it.</summary>
public sealed record Ingredient
{
    public string Text { get; set; } = "";
    public decimal? Amount { get; set; }
    public decimal? AmountMax { get; set; }
    public string? Unit { get; set; }
    public string? Item { get; set; }
}

public sealed record StepGroup
{
    public string? Name { get; set; }
    public List<RecipeStep> Items { get; set; } = [];
}

public sealed record RecipeStep
{
    /// <summary>Markdown, without a step number.</summary>
    public string Text { get; set; } = "";
    public List<string>? ImageIds { get; set; }
}

public static class ImageRoles
{
    public const string Photo = "photo";
    public const string Original = "original";
}

public sealed record RecipeImage
{
    public string Id { get; set; } = "";

    /// <summary>Path of the server's own copy, relative to its image folder.</summary>
    public string? File { get; set; }
    public string? Url { get; set; }
    public string? Role { get; set; }
    public string? Caption { get; set; }
}

public static class SourceKinds
{
    public const string Manual = "manual";
    public const string Website = "website";
    public const string Image = "image";
    public const string Text = "text";
}

public sealed record RecipeSource
{
    public string Kind { get; set; } = SourceKinds.Manual;
    public string? Url { get; set; }
    public string? Name { get; set; }
    public string? Author { get; set; }
    public DateTimeOffset? ImportedAt { get; set; }
    public string? OriginalText { get; set; }
    public JsonNode? OriginalData { get; set; }
    public List<string>? Warnings { get; set; }
}
