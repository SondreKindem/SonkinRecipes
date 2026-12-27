using System.Text.RegularExpressions;

namespace SonkinRecipes.Core;

/// <summary>One line of a text or a picture. Text read from a picture also has a place and a size.</summary>
public sealed record TextLine(string Text)
{
    /// <summary>Height of the letters and left edge, in the same unit. Zero for text without a layout.</summary>
    public double Height { get; init; }
    public double X { get; init; }
    public PhotoArea? Area { get; init; }

    /// <summary>How sure the text recognition is of the characters that hold the amount, from 0 to 1.</summary>
    public double StartScore { get; init; } = 1;
}

/// <summary>Lines that belong together: a paragraph, a list, or one column's piece of a page.</summary>
public sealed record TextBlock(List<TextLine> Lines)
{
    public bool HasLayout => Lines.Count > 0 && Lines[0].Height > 0;
}

/// <summary>A recipe found in text. Lines holds, for each ingredient, the line it came from.</summary>
public sealed record TextRecipe(Recipe Recipe, List<List<TextLine>> Lines);

/// <summary>
/// Sorts plain text into title, ingredients and steps by looking at headings, amounts and step numbers.
/// Text it cannot place goes in the description, so no words are lost.
/// </summary>
public static partial class RecipeText
{
    [GeneratedRegex(@"^\W*(?:ingredienser|ingredients|ingredienserne|(?:dette|det)\s+trenger\s+du|du\s+trenger|what\s+you(?:'|’)?(?:ll)?\s+need|you\s+will\s+need)\b[^.]{0,30}$", RegexOptions.IgnoreCase)]
    public static partial Regex IngredientsHeading();

    [GeneratedRegex(@"^\W*(?:slik\s+gjør\s+du(?:\s+det)?|slik\s+lager\s+du|fremgangsmåte|framgangsmåte|fremgangsmåde|gjør\s+slik|tilberedning|instructions?|method|directions?|preparation|steps|how\s+to\s+make)\b[^.]{0,30}$", RegexOptions.IgnoreCase)]
    public static partial Regex StepsHeading();

    [GeneratedRegex(@"^\s*(?<n>\d{1,2})\s*[.)]\s*(?=\p{L})")]
    private static partial Regex StepNumber();

    /// <summary>Text recognition often loses the full stop after a step number.</summary>
    [GeneratedRegex(@"^\s*(?<n>\d{1,2})\s*[.):]?\s*(?=\p{Lu})")]
    private static partial Regex FadedStepNumber();

    [GeneratedRegex(@"\p{Lu}{4,}")]
    private static partial Regex Capitals();

    [GeneratedRegex(@"^\s*(?:[-–—*•·▢☐□▪●]\s+|[•▢☐□▪●])")]
    private static partial Regex Bullet();

    /// <summary>No ingredient starts like this, so the line goes on from the one above.</summary>
    [GeneratedRegex(@"^(?:og|eller|and|or)\s", RegexOptions.IgnoreCase)]
    private static partial Regex GoesOn();

    const int MaxTitle = 100, MaxIngredient = 90;

    /// <summary>Splits text into blocks at empty lines.</summary>
    public static List<TextBlock> Blocks(string text)
    {
        List<TextBlock> blocks = [];
        List<TextLine> lines = [];
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).Append(""))
        {
            if (line != "") lines.Add(new(line));
            else if (lines.Count > 0)
            {
                blocks.Add(new(lines));
                lines = [];
            }
        }
        return blocks;
    }

    public static TextRecipe Read(string text) => Read(Blocks(text));

    public static TextRecipe Read(IReadOnlyList<TextBlock> blocks)
    {
        var (title, titleLines) = FindTitle(blocks);
        var reader = new Reader(blocks, titleLines);
        reader.Run();

        var recipe = new Recipe { Title = title };
        reader.Facts.AddTo(recipe);
        var structured = reader.Ingredients.Sum(g => g.Lines.Count) >= 2;
        if (structured || reader.StepsFound)
        {
            recipe.Description = string.Join("\n\n", reader.Loose);
            recipe.Ingredients = reader.Ingredients.Select(g => new IngredientGroup
            {
                Name = g.Name, Items = g.Lines.Select(l => IngredientParser.Parse(l.Text)).ToList(),
            }).ToList();
            recipe.Steps = reader.Steps.Select(g => new StepGroup
            {
                Name = g.Name, Items = g.Items.Select(s => new RecipeStep { Text = s }).ToList(),
            }).ToList();
        }
        else
        {
            recipe.Description = string.Join("\n\n", blocks
                .Select(b => Paragraph(b.Lines.Where(l => !titleLines.Contains(l)).ToList())).Where(p => p != ""));
        }
        RecipeRules.Normalize(recipe);
        return new(recipe, recipe.Ingredients is null ? [] : reader.Ingredients.Select(g => g.Lines).ToList());
    }

    static (string Title, HashSet<TextLine> Lines) FindTitle(IReadOnlyList<TextBlock> blocks)
    {
        var used = new HashSet<TextLine>(ReferenceEqualityComparer.Instance);
        var all = blocks.SelectMany(b => b.Lines).ToList();
        if (all.Count == 0) return ("", used);

        if (blocks[0].HasLayout)
        {
            // On a page or a screenshot the title is the largest text, wherever it stands.
            var heights = all.Select(l => l.Height).Order().ToList();
            var largest = all.Where(l => l.Text.Count(char.IsLetter) >= 3).MaxBy(l => l.Height);
            if (largest is not null && largest.Height >= heights[heights.Count / 2] * 1.35)
            {
                var block = blocks.First(b => b.Lines.Any(l => ReferenceEquals(l, largest)));
                var parts = block.Lines.Where(l => l.Height >= largest.Height * .7).ToList();
                used.UnionWith(parts);
                return (Cut(Calm(string.Join(' ', parts.Select(l => l.Text)))), used);
            }
        }

        // Text with Markdown headings says itself which line is the title.
        if (all.FirstOrDefault(l => l.Text.StartsWith("# ")) is { } top && !IsHeading(top.Text))
        {
            used.Add(top);
            return (Cut(Calm(top.Text.Trim('#', '*', ' ').TrimEnd(':'))), used);
        }

        var first = all[0];
        if (first.Text.Length > MaxTitle || first.Text.EndsWith('.') || IsHeading(first.Text) || LooksLikeIngredient(first.Text)) return ("", used);
        used.Add(first);
        return (first.Text.Trim('#', '*', ' ').TrimEnd(':'), used);

        static string Cut(string text) => text.Length <= RecipeRules.MaxTitleLength ? text : text[..RecipeRules.MaxTitleLength];
    }

    static bool IsHeading(string text) => IngredientsHeading().IsMatch(text) || StepsHeading().IsMatch(text);

    static string WithoutBullet(string text) => Bullet().Replace(text, "");

    static bool LooksLikeIngredient(string text)
    {
        text = WithoutBullet(text);
        if (text.Length > MaxIngredient || StepNumber().IsMatch(text)) return false;
        var read = IngredientParser.Parse(text);
        // "3-5 minutes on each side" is a time, and "44 // Everyday food" the foot of a page.
        return read.Amount is not null && read.Item is { Length: > 0 } food && char.IsLetter(food[0])
            && new RecipeFacts().Take(text) == text && !(text.EndsWith('.') && text.Length > 40);
    }

    static bool LooksLikeGroupName(string text) =>
        text.Length <= 45 && text.Any(char.IsLetter) && !LooksLikeIngredient(text)
        && (text.EndsWith(':') || text.StartsWith('#') || (text.Count(char.IsLetter) >= 4 && text == text.ToUpperInvariant()) || (text.StartsWith("**") && text.EndsWith("**")));

    static string GroupName(string text) => Calm(text.Trim('*', '#', ' ').TrimEnd(':', ' '));

    /// <summary>"MAISPLETTER med friskt tilbehør" is how a page looks, not how the dish is spelled.</summary>
    static string Calm(string text)
    {
        if (!Capitals().IsMatch(text)) return text;
        text = text == text.ToUpperInvariant() ? text.ToLowerInvariant() : Capitals().Replace(text, m => m.Value.ToLowerInvariant());
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    /// <summary>Lines of a picture break anywhere, so they are joined. Lines somebody wrote are kept apart.</summary>
    static string Paragraph(IReadOnlyList<TextLine> lines)
    {
        if (lines.Count == 0) return "";
        if (lines[0].Height <= 0) return string.Join('\n', lines.Select(l => l.Text));
        return lines.Skip(1).Aggregate(lines[0].Text, (text, line) => Continue(text, line.Text));
    }

    static string Continue(string text, string next) =>
        text.Length > 2 && text[^1] == '-' && char.IsLetter(text[^2]) && char.IsLower(next[0]) ? text[..^1] + next : $"{text} {next}";

    sealed class Reader(IReadOnlyList<TextBlock> blocks, HashSet<TextLine> skip)
    {
        enum Place { Loose, Ingredients, Steps }

        Place _place = Place.Loose;
        bool _numbered;
        int _lastNumber;

        public RecipeFacts Facts { get; } = new();
        public List<(string? Name, List<TextLine> Lines)> Ingredients { get; } = [];
        public List<(string? Name, List<string> Items)> Steps { get; } = [];
        public List<string> Loose { get; } = [];
        public bool StepsFound => Steps.Sum(g => g.Items.Count) >= 1;

        public void Run()
        {
            for (var i = 0; i < blocks.Count; i++)
            {
                var lines = blocks[i].Lines.Where(l => !skip.Contains(l)).ToList();
                if (lines.Count > 0) Block(lines, i);
            }
            Ingredients.RemoveAll(g => g.Lines.Count == 0);
            Steps.RemoveAll(g => g.Items.Count == 0);
        }

        void Block(List<TextLine> lines, int index)
        {
            Enter(lines, index);
            List<TextLine> loose = [];
            var left = lines.Min(l => l.X);
            var newStep = true;

            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                var text = line.Text;
                if (IngredientsHeading().IsMatch(text))
                {
                    Facts.Take(text);
                    _place = Place.Ingredients;
                    continue;
                }
                if (StepsHeading().IsMatch(text))
                {
                    (_place, _numbered, newStep) = (Place.Steps, false, true);
                    continue;
                }
                if (_place != Place.Steps && Facts.TakeWhole(text)) continue;

                if (StepNumber().Match(text) is { Success: true } number)
                {
                    var n = int.Parse(number.Groups["n"].Value);
                    // A list of steps counts upwards, and starts again for the next part.
                    if (n == 1 || n == _lastNumber + 1 || _place == Place.Steps)
                    {
                        (_place, _numbered, _lastNumber, newStep) = (Place.Steps, true, n, false);
                        AddStep(text[number.Length..]);
                        continue;
                    }
                }
                if (_place == Place.Steps && _numbered && line.Height > 0
                    && FadedStepNumber().Match(text) is { Success: true } faded && int.Parse(faded.Groups["n"].Value) == _lastNumber + 1)
                {
                    _lastNumber++;
                    AddStep(text[faded.Length..]);
                    continue;
                }
                if (_place == Place.Loose && LooksLikeIngredient(text)
                    && ((i > 0 && LooksLikeIngredient(lines[i - 1].Text)) || (i + 1 < lines.Count && LooksLikeIngredient(lines[i + 1].Text))))
                    _place = Place.Ingredients;

                switch (_place)
                {
                    case Place.Ingredients when LooksLikeGroupName(text):
                        Ingredients.Add((GroupName(text), []));
                        break;
                    case Place.Ingredients:
                        if (Ingredients.Count == 0) Ingredients.Add((null, []));
                        var items = Ingredients[^1].Lines;
                        // A line that starts further in goes on from the one above.
                        if (i > 0 && items.Count > 0 && !LooksLikeIngredient(text)
                            && ((line.Height > 0 && line.X > left + line.Height * .6) || GoesOn().IsMatch(WithoutBullet(text))))
                            items[^1] = items[^1] with { Text = Continue(items[^1].Text, WithoutBullet(text)), Area = line.Area is null ? items[^1].Area : items[^1].Area?.Join(line.Area) };
                        else items.Add(line with { Text = WithoutBullet(text) });
                        break;
                    case Place.Steps:
                        if (LooksLikeGroupName(text) && i + 1 < lines.Count && !_numbered) Steps.Add((GroupName(text), []));
                        else if (_numbered || (line.Height > 0 && !newStep)) ContinueStep(text, line.Height > 0);
                        else AddStep(WithoutBullet(text));
                        newStep = false;
                        break;
                    default:
                        // A heading right above ingredients names their part of the list.
                        if (LooksLikeGroupName(text) && i + 1 < lines.Count && LooksLikeIngredient(lines[i + 1].Text)) Ingredients.Add((GroupName(text), []));
                        else loose.Add(line);
                        break;
                }
            }
            if (Paragraph(loose) is { Length: > 0 } paragraph) Loose.Add(paragraph);
        }

        /// <summary>Decides whether a new block carries on with what the one before it was about.</summary>
        void Enter(List<TextLine> lines, int index)
        {
            var amounts = lines.Count(l => LooksLikeIngredient(l.Text));
            var mostlyAmounts = amounts >= 2 && amounts * 2 >= lines.Count;
            var named = lines.Count > 1 && LooksLikeGroupName(lines[0].Text);
            if (_place != Place.Steps && !mostlyAmounts && HoldsNumberedSteps(lines))
            {
                (_place, _numbered, _lastNumber) = (Place.Steps, true, 0);
                if (!FadedStepNumber().IsMatch(lines[0].Text))
                {
                    // The first number was not seen, but the second one was.
                    _lastNumber = 1;
                    AddStep("");
                }
                return;
            }
            switch (_place)
            {
                case Place.Ingredients:
                    var isList = amounts > 0 || (named && lines.Average(l => l.Text.Length) < 45) || lines.All(l => Bullet().IsMatch(l.Text));
                    if (!isList && !(lines.Count == 1 && LooksLikeGroupName(lines[0].Text))) _place = Place.Loose;
                    break;
                case Place.Steps when mostlyAmounts:
                    _place = Place.Ingredients;
                    break;
                case Place.Steps when _numbered && !StepNumber().IsMatch(lines[0].Text) && !NumberFollows(index):
                    _place = Place.Loose;
                    break;
                // Text in a picture has no blank lines to go by, so stray blocks after the steps are not steps.
                case Place.Loose when mostlyAmounts:
                    _place = Place.Ingredients;
                    break;
            }
        }

        /// <summary>A column of long lines in a picture where "2." starts one of them, or "2" and further down "3".</summary>
        static bool HoldsNumberedSteps(List<TextLine> lines)
        {
            if (lines.Count < 3 || lines[0].Height <= 0 || lines.Average(l => l.Text.Length) <= 25) return false;
            if (lines.Any(l => StepNumber().Match(l.Text) is { Success: true } m && int.Parse(m.Groups["n"].Value) is 1 or 2)) return true;
            var faded = lines.Select(l => FadedStepNumber().Match(l.Text)).Where(m => m.Success).Select(m => int.Parse(m.Groups["n"].Value)).ToList();
            return faded is [1 or 2, ..] && faded.Count > 1 && faded[1] == faded[0] + 1;
        }

        bool NumberFollows(int index) => blocks.Skip(index).SelectMany(b => b.Lines)
            .Any(l => StepNumber().Match(l.Text) is { Success: true } m && int.Parse(m.Groups["n"].Value) == _lastNumber + 1);

        void AddStep(string text)
        {
            if (Steps.Count == 0) Steps.Add((null, []));
            Steps[^1].Items.Add(text.Trim());
        }

        void ContinueStep(string text, bool sameSentence)
        {
            if (Steps.Count == 0 || Steps[^1].Items.Count == 0) AddStep(text);
            else if (Steps[^1].Items[^1] == "") Steps[^1].Items[^1] = text;
            else Steps[^1].Items[^1] = sameSentence ? Continue(Steps[^1].Items[^1], text) : $"{Steps[^1].Items[^1]}\n{text}";
        }
    }
}
