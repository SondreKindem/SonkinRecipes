using System.Globalization;
using SonkinRecipes.Core;

namespace SonkinRecipes.UI;

/// <summary>
/// A recipe while it is being edited: every field is text, exactly as typed.
/// Whatever the form does not show is carried over untouched when saving.
/// </summary>
public sealed class RecipeDraft
{
    readonly Recipe _original;
    string? _textBeforeSwitch, _textAfterSwitch;

    public RecipeDraft(Recipe recipe)
    {
        _original = recipe;
        Title = recipe.Title;
        Description = recipe.Description ?? "";
        Yield = recipe.Yield ?? "";
        Servings = Text(recipe.Servings);
        PrepMinutes = Text(recipe.PrepMinutes);
        CookMinutes = Text(recipe.CookMinutes);
        TotalMinutes = Text(recipe.TotalMinutes);
        Tags = [.. recipe.Tags ?? []];
        Nutrition = recipe.Nutrition ?? "";
        Notes = recipe.Notes ?? "";
        SourceName = recipe.Source?.Name ?? "";
        SourceAuthor = recipe.Source?.Author ?? "";
        SourceUrl = recipe.Source?.Url ?? "";
        Ingredients = (recipe.Ingredients ?? []).Select(g => new Group<IngredientLine>(g.Name, g.Items.Select(i => new IngredientLine(i)))).ToList();
        Steps = (recipe.Steps ?? []).Select(g => new Group<StepLine>(g.Name, g.Items.Select(s => new StepLine(s)))).ToList();
        if (Ingredients.Count == 0) Ingredients.Add(new(null, [new()]));
        if (Steps.Count == 0) Steps.Add(new(null, [new()]));
        DescriptionOnly = !recipe.HasStructure() && recipe.Description is not null;
    }

    public string Title { get; set; }
    public string Description { get; set; }
    public string Yield { get; set; }
    public string Servings { get; set; }
    public string PrepMinutes { get; set; }
    public string CookMinutes { get; set; }
    public string TotalMinutes { get; set; }
    public List<string> Tags { get; }

    /// <summary>A tag that is being typed. It counts as a tag when saving, so that it is not lost.</summary>
    public string TagText { get; set; } = "";
    public string Nutrition { get; set; }
    public string Notes { get; set; }
    public string SourceName { get; set; }
    public string SourceAuthor { get; set; }
    public string SourceUrl { get; set; }
    public List<Group<IngredientLine>> Ingredients { get; }
    public List<Group<StepLine>> Steps { get; }
    public bool DescriptionOnly { get; private set; }

    /// <summary>Whether someone has tried to save it, so that the form can show what is wrong.</summary>
    public bool Checked { get; private set; }

    /// <summary>Whether a field for a number has one, or is empty.</summary>
    public static bool IsNumber(string text) => string.IsNullOrWhiteSpace(text) || Parse(text) is not null;

    static decimal? Parse(string text) =>
        decimal.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null;

    /// <summary>Details that the form tucks away are shown from the start when some are filled in.</summary>
    public bool HasDetails => _original.Notes is not null || _original.PrepMinutes is not null || _original.CookMinutes is not null
        || _original.Yield is not null || _original.Nutrition is not null || (_original.HasStructure() && _original.Description is not null)
        || _original.Source is { Url: not null } or { Name: not null } or { Author: not null };

    /// <summary>
    /// Moves ingredients and steps into the description, so none of the words are lost.
    /// Switching back undoes this, unless the text was changed in between.
    /// </summary>
    public void KeepAsDescription()
    {
        if (DescriptionOnly) return;
        DescriptionOnly = true;
        _textBeforeSwitch = Description;
        Description = string.Join("\n\n", new[] { Description.Trim() }
            .Concat(Ingredients.Select(g => Block(g.Name, g.Items.Select(i => i.Read()?.Text), "- ")))
            .Concat(Steps.Select(g => Block(g.Name, g.Items.Select(s => s.Text.Trim()), "")))
            .Where(t => t != ""));
        _textAfterSwitch = Description;

        static string Block(string name, IEnumerable<string?> lines, string mark)
        {
            var kept = lines.Where(l => !string.IsNullOrEmpty(l)).Select(l => mark + l).ToList();
            if (kept.Count == 0) return "";
            var text = string.Join(mark == "" ? "\n\n" : "\n", kept);
            return name.Trim() == "" ? text : $"**{name.Trim()}**\n\n{text}";
        }
    }

    public void KeepAsIngredientsAndSteps()
    {
        if (!DescriptionOnly) return;
        DescriptionOnly = false;
        if (_textBeforeSwitch is not null && Description == _textAfterSwitch) Description = _textBeforeSwitch;
    }

    /// <summary>Turns what was typed into tags. One that is <paramref name="known"/> gets the spelling already in use.</summary>
    public void AddTypedTags(IReadOnlyCollection<string>? known)
    {
        foreach (var typed in TagText.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var tag = known?.FirstOrDefault(k => string.Equals(k, typed, StringComparison.CurrentCultureIgnoreCase)) ?? typed;
            if (!TagList.Contains(Tags, tag)) Tags.Add(tag);
        }
        TagText = "";
    }

    /// <summary>The words that say what the recipe is and how it is made.</summary>
    public RecipeWords Words => DescriptionOnly ? new(Title, Description) : new(Title, Description,
        string.Join('\n', Ingredients.SelectMany(g => g.Items).Select(i => i.Name)),
        string.Join('\n', Steps.SelectMany(g => g.Items).Select(s => s.Text)));

    /// <summary>Builds the recipe to save, or says what needs fixing first.</summary>
    public (Recipe Recipe, List<string> Errors) Build()
    {
        Checked = true;
        List<string> errors = [];
        var source = (_original.Source ?? new RecipeSource()) with { Name = SourceName, Author = SourceAuthor, Url = SourceUrl };
        var recipe = _original with
        {
            Title = Title,
            Description = Description,
            Yield = Yield,
            Servings = Number(Servings, "Servings"),
            PrepMinutes = Number(PrepMinutes, "Preparation minutes"),
            CookMinutes = Number(CookMinutes, "Cooking minutes"),
            TotalMinutes = Number(TotalMinutes, "Total minutes"),
            Tags = [.. Tags, .. TagText.Split(',')],
            Nutrition = Nutrition,
            Notes = Notes,
            Source = source,
            Ingredients = DescriptionOnly ? null : Ingredients.Select(g => new IngredientGroup
            {
                Name = g.Name,
                Items = g.Items.Select(i => i.Read()).OfType<Ingredient>().ToList(),
            }).ToList(),
            Steps = DescriptionOnly ? null : Steps.Select(g => new StepGroup { Name = g.Name, Items = g.Items.Select(s => s.Read()).ToList() }).ToList(),
        };
        RecipeRules.Normalize(recipe);
        errors.AddRange(RecipeRules.Validate(recipe));
        return (recipe, errors);

        decimal? Number(string text, string what)
        {
            if (!IsNumber(text)) errors.Add($"{what} must be a number.");
            return Parse(text);
        }
    }

    static string Text(decimal? value) => value?.ToString("0.####", CultureInfo.CurrentCulture) ?? "";

    public sealed class Group<T>(string? name, IEnumerable<T> items)
    {
        public string Name { get; set; } = name ?? "";
        public List<T> Items { get; } = items.ToList();
    }

    public sealed class IngredientLine
    {
        readonly Ingredient? _original;
        readonly IngredientParts _originalParts;

        public IngredientLine() { }

        public IngredientLine(Ingredient ingredient)
        {
            _original = ingredient;
            _originalParts = IngredientParser.Split(ingredient);
            (Amount, Unit, Name) = _originalParts;
        }

        public string Amount { get; set; } = "";
        public string Unit { get; set; } = "";
        public string Name { get; set; } = "";

        public bool IsUntouched => _original is not null && new IngredientParts(Amount, Unit, Name) == _originalParts;

        /// <summary>The line as an ingredient. An untouched line stays exactly as it was.</summary>
        public Ingredient? Read()
        {
            if (IsUntouched) return _original;
            var read = IngredientParser.Join(new(Amount, Unit, Name));
            return read.Text == "" ? null : read;
        }
    }

    public sealed class StepLine
    {
        readonly RecipeStep? _original;

        public StepLine() { }

        public StepLine(RecipeStep step)
        {
            _original = step;
            Text = step.Text;
        }

        public string Text { get; set; } = "";

        public RecipeStep Read() => (_original ?? new RecipeStep()) with { Text = Text };
    }
}
