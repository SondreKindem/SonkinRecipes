namespace SonkinRecipes.Core;

/// <summary>The field rules of the <c>recipe/1</c> format.</summary>
public static class RecipeRules
{
    public const int MaxTitleLength = 300;

    /// <summary>Trims text and removes empty values, so that a missing value is always null.</summary>
    public static void Normalize(Recipe r)
    {
        r.Format = Recipe.CurrentFormat;
        r.Title = r.Title?.Trim() ?? "";
        r.Description = Clean(r.Description);
        r.Yield = Clean(r.Yield);
        r.Nutrition = Clean(r.Nutrition);
        r.Notes = Clean(r.Notes);
        r.Language = Clean(r.Language);
        r.Tags = CleanList(r.Tags);

        // JSON from other programs can hold null where the format has a list.
        r.Ingredients?.RemoveAll(g => g is null);
        foreach (var group in r.Ingredients ?? [])
        {
            group.Items ??= [];
            group.Items.RemoveAll(i => i is null);
            group.Name = Clean(group.Name);
            foreach (var i in group.Items)
            {
                i.Text = i.Text?.Trim() ?? "";
                i.Unit = Clean(i.Unit);
                i.Item = Clean(i.Item);
            }
            group.Items.RemoveAll(i => i.Text == "");
        }
        r.Ingredients?.RemoveAll(g => g.Items.Count == 0);
        if (r.Ingredients is { Count: 0 }) r.Ingredients = null;

        r.Steps?.RemoveAll(g => g is null);
        foreach (var group in r.Steps ?? [])
        {
            group.Items ??= [];
            group.Items.RemoveAll(s => s is null);
            group.Name = Clean(group.Name);
            foreach (var s in group.Items)
            {
                s.Text = s.Text?.Trim() ?? "";
                s.ImageIds = CleanList(s.ImageIds);
            }
            group.Items.RemoveAll(s => s.Text == "");
        }
        r.Steps?.RemoveAll(g => g.Items.Count == 0);
        if (r.Steps is { Count: 0 }) r.Steps = null;

        r.Images?.RemoveAll(i => i is null);
        foreach (var image in r.Images ?? [])
        {
            image.File = Clean(image.File);
            image.Url = Clean(image.Url);
            image.Role = Clean(image.Role);
            image.Caption = Clean(image.Caption);
        }
        if (r.Images is { Count: 0 }) r.Images = null;

        if (r.Source is { } source)
        {
            source.Url = Clean(source.Url);
            source.Name = Clean(source.Name);
            source.Author = Clean(source.Author);
            source.Warnings = CleanList(source.Warnings);
            if (source.OriginalText == "") source.OriginalText = null;
        }
        if (r.Extra is { Count: 0 }) r.Extra = null;
    }

    /// <summary>Returns what is wrong with a normalized recipe, in words a person can act on.</summary>
    public static List<string> Validate(Recipe r)
    {
        List<string> errors = [];
        if (r.Title == "") errors.Add("Give the recipe a title.");
        if (r.Title.Length > MaxTitleLength) errors.Add($"The title can be at most {MaxTitleLength} characters.");

        Positive(r.Servings, "Servings");
        Positive(r.PrepMinutes, "Preparation minutes");
        Positive(r.CookMinutes, "Cooking minutes");
        Positive(r.TotalMinutes, "Total minutes");

        foreach (var i in (r.Ingredients ?? []).SelectMany(g => g.Items))
        {
            Positive(i.Amount, $"The amount in “{i.Text}”");
            if (i.AmountMax is not null && i.Amount is null)
                errors.Add($"“{i.Text}” has an upper amount but no amount.");
            if (i.AmountMax < i.Amount)
                errors.Add($"The amounts in “{i.Text}” are in the wrong order.");
            if (i.Unit is not null && i.Amount is null)
                errors.Add($"“{i.Text}” has a unit but no amount.");
        }

        var imageIds = new HashSet<string>();
        foreach (var image in r.Images ?? [])
        {
            if (string.IsNullOrWhiteSpace(image.Id) || !imageIds.Add(image.Id))
                errors.Add("Every image needs an id of its own.");
            if (image.File is null && image.Url is null)
                errors.Add("Every image needs a file or a web address.");
            if (image.Url is not null && !IsWebAddress(image.Url))
                errors.Add("An image address must start with http:// or https://.");
            if (image.Role is not (null or ImageRoles.Photo or ImageRoles.Original))
                errors.Add("An image can only be a photo or an original.");
        }
        if ((r.Steps ?? []).SelectMany(g => g.Items).SelectMany(s => s.ImageIds ?? []).Any(id => !imageIds.Contains(id)))
            errors.Add("A step points to an image that is not in the recipe.");

        if (r.Source is { } source)
        {
            if (source.Kind is not (SourceKinds.Manual or SourceKinds.Website or SourceKinds.Image or SourceKinds.Text))
                errors.Add("The source kind must be manual, website, image or text.");
            if (source.Url is not null && !IsWebAddress(source.Url))
                errors.Add("The source link must start with http:// or https://.");
        }
        return errors;

        void Positive(decimal? value, string what)
        {
            if (value <= 0) errors.Add($"{what} must be above 0.");
        }
    }

    public static bool IsWebAddress(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https");

    internal static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static List<string>? CleanList(List<string>? values)
    {
        var kept = values?.Select(Clean).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return kept is { Count: > 0 } ? kept : null;
    }
}
