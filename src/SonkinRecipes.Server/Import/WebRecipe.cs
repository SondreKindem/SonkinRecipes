using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using SonkinRecipes.Core;

namespace SonkinRecipes.Server.Import;

/// <summary>
/// Finds the recipe on a web page. The embedded recipe data comes first, then marked-up lines, then the rows
/// under headings such as "Ingredienser". A page with none of these is kept as text.
/// </summary>
public static partial class WebRecipe
{
    /// <param name="Images">Addresses that may be a photo of the dish, best first.</param>
    /// <param name="Text">The words on the page, for a page whose recipe has to be found some other way.</param>
    public sealed record Result(Recipe Recipe, List<Uri> Images, string Text);

    const int EnoughLetters = 200, MaxText = 40_000;

    [GeneratedRegex(@"^\W*(?:tips?|råd|notes?|nb|merk)\b.{0,20}$", RegexOptions.IgnoreCase)]
    private static partial Regex TipHeading();

    public static Result Read(IHtmlDocument page, Uri address)
    {
        var images = new List<string>();
        var recipe = new Recipe();
        if (SchemaRecipe.Find(page) is { } embedded)
        {
            recipe = embedded.Recipe;
            images.AddRange(embedded.Images);
            recipe.Ingredients = recipe.Ingredients?.SelectMany(SplitAtNames).ToList();
            RecipeRules.Normalize(recipe);
        }

        // Google only asks sites for a name and a picture, so embedded data can lack the rest.
        var onPage = FromMarkup(page) ?? FromHeadings(page, recipe.Title is { Length: > 0 } known ? known : TitleOf(page));
        if (onPage is not null)
        {
            RecipeRules.Normalize(onPage);
            // Embedded data has one flat list. The page itself often says which part each line belongs to.
            if (recipe.Ingredients is null || (onPage.Ingredients is { Count: > 1 } && SameLines(recipe, onPage))) recipe.Ingredients = onPage.Ingredients;
            recipe.Steps ??= onPage.Steps;
            recipe.Description ??= onPage.Description;
            recipe.Servings ??= onPage.Servings;
            recipe.PrepMinutes ??= onPage.PrepMinutes;
            recipe.CookMinutes ??= onPage.CookMinutes;
            recipe.TotalMinutes ??= onPage.TotalMinutes;
        }

        var body = MainPart(page);
        var text = body is null ? "" : PageText.Of(body);
        if (text.Length > MaxText) text = text[..MaxText];
        if (!recipe.HasStructure())
        {
            // A page that needs a login or runs on scripts has next to no words of its own.
            if (text.Count(char.IsLetter) < EnoughLetters) throw PageFetcher.NotReadable();
            var read = RecipeText.Read(Regex.Replace(text, "\n", "\n\n")).Recipe;
            if (read is { Ingredients: not null, Steps: not null })
            {
                (recipe.Ingredients, recipe.Steps) = (read.Ingredients, read.Steps);
                recipe.Servings ??= read.Servings;
                recipe.TotalMinutes ??= read.TotalMinutes;
            }
            else recipe.Description = text.Replace("\n", "\n\n");
        }

        if (recipe.Title == "") recipe.Title = TitleOf(page);
        recipe.Description ??= Meta(page, "og:description") ?? Meta(page, "description");
        recipe.Language ??= page.DocumentElement.GetAttribute("lang");
        recipe.Source ??= new();
        recipe.Source.Kind = SourceKinds.Website;
        recipe.Source.Url = address.AbsoluteUri;
        recipe.Source.Name = Meta(page, "og:site_name") ?? recipe.Source.Name ?? Regex.Replace(address.Host, "^www\\.", "");
        if (recipe.Source.OriginalData is null) recipe.Source.OriginalText = text;
        RecipeRules.Normalize(recipe);

        if (Meta(page, "og:image") is { } shared) images.Add(shared);
        images.AddRange(PicturesIn(body));
        var addresses = images.Select(i => Uri.TryCreate(new Uri(page.BaseUri is { Length: > 0 } home && RecipeRules.IsWebAddress(home) ? home : address.AbsoluteUri), i, out var full) ? full : null)
            .OfType<Uri>().Where(u => u.Scheme is "http" or "https").Distinct().ToList();
        return new(recipe, addresses, text);
    }

    /// <summary>Some sites put the name of a part, such as "Filling:", in the list itself.</summary>
    static IEnumerable<IngredientGroup> SplitAtNames(IngredientGroup group)
    {
        var part = new IngredientGroup { Name = group.Name };
        foreach (var line in group.Items)
        {
            if (line.Amount is null && line.Text.TrimEnd() is { Length: < 50 } text && text.EndsWith(':'))
            {
                yield return part;
                part = new() { Name = char.ToUpperInvariant(text[0]) + text[1..].TrimEnd(':', ' ') };
            }
            else part.Items.Add(line);
        }
        yield return part;
    }

    static bool SameLines(Recipe a, Recipe b)
    {
        return Letters(a) == Letters(b);

        static string Letters(Recipe r) => string.Concat((r.Ingredients ?? []).SelectMany(g => g.Items).SelectMany(i => i.Text).Where(char.IsLetterOrDigit)).ToLowerInvariant();
    }

    static string TitleOf(IDocument page)
    {
        var heading = page.QuerySelectorAll("h1").Where(h => !PageText.IsHidden(h)).Select(PageText.OneLine).FirstOrDefault(t => t != "");
        var title = heading ?? Meta(page, "og:title") ?? Regex.Replace(page.Title ?? "", @"\s+[|–—-]\s+[^|–—-]*$", "");
        // A copied part of a page has neither, but usually starts with the recipe's name.
        if (title == "") title = page.QuerySelectorAll("h2, h3").Select(PageText.OneLine)
            .FirstOrDefault(t => t != "" && !RecipeText.IngredientsHeading().IsMatch(t) && !RecipeText.StepsHeading().IsMatch(t)) ?? "";
        return title.Length <= RecipeRules.MaxTitleLength ? title : title[..RecipeRules.MaxTitleLength];
    }

    static string? Meta(IDocument page, string name) => page.QuerySelectorAll("meta")
        .Where(m => name.Equals(m.GetAttribute("property") ?? m.GetAttribute("name"), StringComparison.OrdinalIgnoreCase))
        .Select(m => m.GetAttribute("content")?.Trim()).FirstOrDefault(c => !string.IsNullOrEmpty(c));

    static IElement? MainPart(IDocument page)
    {
        var parts = page.QuerySelectorAll("main, article, [role=main], [itemtype$='schema.org/Recipe']").Where(e => !PageText.IsHidden(e))
            .Select(e => (Element: e, Length: PageText.Of(e).Length)).ToList();
        // A page of teasers has many articles, and the real one is the longest.
        return parts.Where(p => p.Length > EnoughLetters).OrderByDescending(p => p.Length).Select(p => p.Element).FirstOrDefault() ?? page.Body;
    }

    static IEnumerable<string> PicturesIn(IElement? part) => (part?.QuerySelectorAll("img") ?? Enumerable.Empty<IElement>())
        .Where(i => !i.Ancestors<IElement>().Any(PageText.IsAround))
        .Select(i => Largest(i.GetAttribute("srcset") ?? i.GetAttribute("data-srcset")) ?? i.GetAttribute("data-src") ?? i.GetAttribute("src"))
        .OfType<string>().Where(s => s != "" && !s.StartsWith("data:") && !s.Contains(".svg")).Take(2);

    static string? Largest(string? srcset) => srcset?.Split(", ", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Select(c => c.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        .MaxBy(c => c.Length > 1 && double.TryParse(c[1].TrimEnd('w', 'x'), System.Globalization.CultureInfo.InvariantCulture, out var size) ? size : 0)?[0];

    /// <summary>The older way to embed a recipe: attributes on the visible lines.</summary>
    static Recipe? FromMarkup(IDocument page)
    {
        var lines = page.QuerySelectorAll("[itemprop=recipeIngredient], [itemprop=ingredients]").Select(PageText.OneLine).Where(t => t != "").ToList();
        if (lines.Count == 0) return null;
        var steps = page.QuerySelectorAll("[itemprop=recipeInstructions]")
            .SelectMany(e => PageText.Of(e).Split('\n')).Where(t => t != "" && !RecipeText.StepsHeading().IsMatch(t)).ToList();
        return new()
        {
            Ingredients = [new() { Items = lines.Select(IngredientParser.Parse).ToList() }],
            Steps = [new() { Items = steps.Select(s => new RecipeStep { Text = s }).ToList() }],
        };
    }

    static Recipe? FromHeadings(IDocument page, string title)
    {
        var all = page.Body?.QuerySelectorAll("*").Where(e => !PageText.IsHidden(e) && !e.Ancestors<IElement>().Any(PageText.IsHidden)).ToList() ?? [];
        // The heading that closes the list is searched for after it, since menus and tips repeat the words.
        var first = all.FindIndex(e => IsHeadingLike(e) && RecipeText.IngredientsHeading().IsMatch(PageText.OneLine(e)));
        var second = all.FindIndex(e => IsHeadingLike(e) && RecipeText.StepsHeading().IsMatch(PageText.OneLine(e)));
        if (first < 0 && second < 0) return null;
        var top = all.FindIndex(e => e.LocalName == "h1");
        var foremost = first;
        (first, second) = FullestList(all, first, second);

        var facts = new RecipeFacts();
        List<string> tips = [];
        var recipe = new Recipe();
        if (first >= 0)
        {
            var range = Range(all, first, second);
            recipe.Ingredients = Groups(range, title, tips)
                .Select(g => new IngredientGroup { Name = g.Name, Items = g.Lines.Select(IngredientParser.Parse).ToList() }).ToList();
            // "Antall porsjoner" and its number are often in boxes of their own.
            var inside = string.Join(' ', range.Where(e => e.Children.Length == 0).Select(PageText.OneLine));
            facts.Take(inside.Length > 400 ? inside[..400] : inside);
        }
        if (second >= 0)
        {
            recipe.Steps = Groups(Range(all, second, first), title, tips)
                .Select(g => new StepGroup { Name = g.Name, Items = g.Lines.Select(l => new RecipeStep { Text = l }).ToList() }).ToList();
        }
        // Only servings can be trusted inside the list, where "10 min" may belong to an ingredient.
        recipe.Servings = facts.Servings;

        var start = first >= 0 && second >= 0 ? Math.Min(first, second) : Math.Max(first, second);
        var near = new RecipeFacts();
        List<IElement> used = [];
        foreach (var e in all.Take(start).Skip(Math.Max(top, 0)).Where(e => e.Children.All(c => c.LocalName is "span" or "b" or "strong" or "time" or "svg" or "i")))
        {
            // The "10 minutes" inside "Prep time 10 minutes" is not one more time.
            if (used.Any(u => u.Contains(e))) continue;
            // Steps that are talked through before the recipe have times that are not the recipe's.
            if (first != foremost && (e.LocalName == "li" || e.Ancestors<IElement>().Any(a => a.LocalName == "li"))) continue;
            var line = PageText.OneLine(e);
            if (line.Length <= 60 && near.Take(line) != line) used.Add(e);
        }
        near.AddTo(recipe);

        if (tips.Count > 0)
            recipe.Description = string.Join("\n\n", new[] { Meta(page, "og:description") ?? Meta(page, "description") }.OfType<string>().Concat(tips));
        RecipeRules.Normalize(recipe);
        return recipe.HasStructure() ? recipe : null;
    }

    /// <summary>
    /// Blogs often talk through the ingredients before the recipe itself, under the same heading. The list with
    /// the most amounts is the real one, and its steps come after it.
    /// </summary>
    static (int First, int Second) FullestList(List<IElement> all, int first, int second)
    {
        List<int> lists = [], steps = [];
        for (var i = 0; i < all.Count; i++)
        {
            if (!IsHeadingLike(all[i])) continue;
            var text = PageText.OneLine(all[i]);
            if (RecipeText.IngredientsHeading().IsMatch(text)) lists.Add(i);
            else if (RecipeText.StepsHeading().IsMatch(text)) steps.Add(i);
        }
        if (lists.Count < 2) return (first, second);

        // The first one wins when there is nothing between them.
        var best = lists.MaxBy(list => Rows(Range(all, list, lists.Concat(steps).Where(i => i > list && !all[list].Contains(all[i])).DefaultIfEmpty(-1).Min()))
            .Count(row => IngredientParser.Parse(LineOf(row)).Amount is not null));
        if (best == first) return (first, second);
        return (best, steps.Where(i => i > best).DefaultIfEmpty(second).First());
    }

    /// <summary>Some recipes have a box to tick in front of each line.</summary>
    static string LineOf(IElement row) => PageText.OneLine(row).TrimStart('▢', '☐', '□', ' ');

    static int Level(IElement e) => e.LocalName is ['h', >= '1' and <= '6'] ? e.LocalName[1] - '0' : 7;

    static bool IsHeadingLike(IElement e)
    {
        if (e.Ancestors<IElement>().Any(a => PageText.IsAround(a) && a.LocalName is "nav" or "footer")) return false;
        if (Level(e) < 7 || e.LocalName is "dt" or "legend" || e.GetAttribute("role") == "heading") return true;
        var strong = e.LocalName is "strong" or "b" || (e.LocalName is "p" or "div" && Regex.IsMatch(e.ClassName ?? "", @"\b(?:bold|title|heading|header)\b", RegexOptions.IgnoreCase));
        // Bold words in the middle of a sentence are not a heading.
        return strong && e.TextContent.Length < 80 && (e.LocalName is "p" or "div" || e.ParentElement is null || PageText.OneLine(e.ParentElement).Length - e.TextContent.Trim().Length < 3);
    }

    /// <summary>Everything from a heading to the next one of the same rank, or to the other half of the recipe.</summary>
    static List<IElement> Range(List<IElement> all, int heading, int other)
    {
        var level = Level(all[heading]);
        var end = all.FindIndex(heading + 1, e => Level(e) <= level && Level(e) < 7);
        if (end < 0) end = all.Count;
        if (other > heading) end = Math.Min(end, other);
        return all[(heading + 1)..end].Where(e => !all[heading].Contains(e)).ToList();
    }

    static List<(string? Name, List<string> Lines)> Groups(List<IElement> range, string title, List<string> tips)
    {
        var rows = Rows(range);
        List<(string? Name, List<string> Lines)> groups = [(null, [])];
        var inTip = false;
        foreach (var e in range)
        {
            if (rows.Contains(e))
            {
                var line = LineOf(e);
                if (line != "") groups[^1].Lines.Add(line);
                inTip = false;
            }
            else if (rows.Any(r => r.Contains(e))) continue;
            else if (IsHeadingLike(e))
            {
                var name = PageText.OneLine(e).TrimEnd(':', ' ');
                inTip = TipHeading().IsMatch(name);
                if (inTip) tips.Add($"**{name}**");
                else if (name != "") groups.Add((name.Equals(title, StringComparison.OrdinalIgnoreCase) ? null : name, []));
            }
            else if (inTip && e.LocalName is "p" or "li" && PageText.OneLine(e) is { Length: > 0 } tip) tips.Add(tip);
        }
        return groups.Where(g => g.Lines.Count > 0).ToList();
    }

    /// <summary>The rows are list items, or else the boxes that repeat the most, or else paragraphs.</summary>
    static HashSet<IElement> Rows(List<IElement> range)
    {
        var usable = range.Where(e => !e.Ancestors<IElement>().Any(PageText.IsAround) && PageText.OneLine(e) != "").ToList();
        var items = usable.Where(e => e.LocalName == "li" && !e.Children.Any(c => c.LocalName is "ul" or "ol")).ToList();
        if (items.Count < 2)
        {
            items = usable.Where(e => e.LocalName is "div" or "p" or "tr" && !string.IsNullOrWhiteSpace(e.ClassName) && !IsHeadingLike(e))
                .GroupBy(e => (e.LocalName, e.ClassName)).Where(g => g.Count() > 1)
                .OrderByDescending(g => g.Count()).FirstOrDefault()?.ToList() ?? [];
        }
        if (items.Count < 2) items = usable.Where(e => e.LocalName == "p" && !IsHeadingLike(e)).ToList();
        return [.. items];
    }
}
