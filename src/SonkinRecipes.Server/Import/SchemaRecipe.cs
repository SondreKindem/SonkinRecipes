using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using SonkinRecipes.Core;

namespace SonkinRecipes.Server.Import;

/// <summary>Reads the schema.org recipe that many sites embed for search engines, in any of its shapes.</summary>
public static partial class SchemaRecipe
{
    const int MaxTags = 10, MaxKeptData = 60_000;

    static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    [GeneratedRegex(@"[\u0000-\u001F]+")]
    private static partial Regex ControlCharacters();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^\s*(?:(?:step|trinn)\s*)?\d{1,2}\s*[.):]\s+(?=\p{L})", RegexOptions.IgnoreCase)]
    private static partial Regex StepNumber();

    public static (Recipe Recipe, List<string> Images)? Find(IDocument page)
    {
        var nodes = page.QuerySelectorAll("script[type='application/ld+json' i]").Select(s => Parse(s.TextContent)).OfType<JsonNode>().ToList();
        var all = nodes.SelectMany(Objects).ToList();
        var best = all.Where(o => IsType(o, "Recipe")).MaxBy(o => Texts(o["recipeIngredient"] ?? o["ingredients"]).Count());
        return best is null ? null : Read(best, all);
    }

    static JsonNode? Parse(string text)
    {
        // Some sites put raw line breaks inside strings, which JSON does not allow.
        foreach (var attempt in new[] { text, ControlCharacters().Replace(text, " ") })
        {
            try
            {
                return JsonNode.Parse(attempt, documentOptions: Lenient);
            }
            catch (JsonException)
            {
            }
        }
        return null;
    }

    static IEnumerable<JsonObject> Objects(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Objects(p.Value)).Prepend(o),
        JsonArray a => a.SelectMany(Objects),
        _ => [],
    };

    static bool IsType(JsonNode? node, string type) => node is JsonObject o
        && Strings(o["@type"]).Any(t => t.Equals(type, StringComparison.OrdinalIgnoreCase) || t.EndsWith("/" + type, StringComparison.OrdinalIgnoreCase));

    static (Recipe, List<string>) Read(JsonObject data, List<JsonObject> all)
    {
        var yields = Texts(data["recipeYield"] ?? data["yield"]).ToList();
        var recipe = new Recipe
        {
            Title = Text(data["name"]) ?? Text(data["headline"]) ?? "",
            Description = Text(data["description"]),
            Language = Text(data["inLanguage"]),
            PrepMinutes = Minutes(data["prepTime"]),
            CookMinutes = Minutes(data["cookTime"]),
            TotalMinutes = Minutes(data["totalTime"]),
            Servings = yields.Select(Servings).FirstOrDefault(s => s is not null),
            // "4" and "4 servings" say no more than the number does.
            Yield = yields.Where(y => Servings(y) is null).MaxBy(y => y.Length),
            Ingredients = [new() { Items = Texts(data["recipeIngredient"] ?? data["ingredients"]).Select(IngredientParser.Parse).ToList() }],
            Steps = Steps(data["recipeInstructions"]),
            Tags = Tags(data),
            Nutrition = Nutrition(data["nutrition"] as JsonObject),
            Source = new()
            {
                Kind = SourceKinds.Website,
                Author = Names(data["author"], all),
                Name = Names(data["publisher"], all),
                OriginalData = Kept(data),
            },
        };
        return (recipe, Images(data["image"], all).ToList());
    }

    static List<StepGroup> Steps(JsonNode? node)
    {
        List<StepGroup> groups = [new()];
        Add(node);
        return groups;

        void Add(JsonNode? n)
        {
            switch (n)
            {
                case JsonArray list:
                    foreach (var item in list) Add(item);
                    break;
                case JsonObject o when IsType(o, "HowToSection"):
                    groups.Add(new() { Name = Text(o["name"])?.TrimEnd(':') });
                    Add(o["itemListElement"] ?? o["steps"]);
                    groups.Add(new());
                    break;
                case JsonObject o when (o["text"] ?? o["name"] ?? o["description"]) is not null && o["itemListElement"] is not JsonArray { Count: > 1 }:
                    Add(o["text"] ?? o["description"] ?? o["name"]);
                    break;
                case JsonObject o:
                    Add(o["itemListElement"] ?? o["item"]);
                    break;
                case JsonValue v when v.TryGetValue<string>(out var text):
                    groups[^1].Items.AddRange(Lines(text).Select(l => new RecipeStep { Text = StepNumber().Replace(l, "") }));
                    break;
            }
        }
    }

    static List<string>? Tags(JsonObject data)
    {
        var tags = Strings(data["recipeCategory"]).Concat(Strings(data["recipeCuisine"])).SelectMany(Split).ToList();
        tags.AddRange(Strings(data["suitableForDiet"]).Select(d => d[(d.LastIndexOf('/') + 1)..].Replace("Diet", "").ToLowerInvariant()));
        // A long list of keywords is there for search engines, not for people.
        var keywords = Strings(data["keywords"]).SelectMany(Split).ToList();
        if (keywords.Count <= MaxTags) tags.AddRange(keywords);
        return tags.Select(Plain).Where(t => t.Length is > 0 and <= 40).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxTags).ToList();

        static string[] Split(string text) => text.Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    }

    static string? Nutrition(JsonObject? data)
    {
        if (data is null) return null;
        (string Key, string Label)[] parts =
            [("calories", ""), ("proteinContent", " protein"), ("fatContent", " fat"), ("carbohydrateContent", " carbohydrates"), ("servingSize", "")];
        var found = parts.Select(p => (Value: Text(data[p.Key]), p.Key, p.Label)).Where(p => p.Value is not null && p.Value.Any(char.IsDigit) && p.Value.TrimStart('0', ' ', '.') is not ("" or "g" or "kcal"))
            .Select(p => p.Key == "servingSize" ? $"per {p.Value}" : p.Value!.All(c => char.IsDigit(c) || c is '.' or ',') ? $"{p.Value} {(p.Key == "calories" ? "kcal" : "g")}{p.Label}" : p.Value + p.Label);
        return string.Join(", ", found) is { Length: > 0 } text ? text : null;
    }

    static IEnumerable<string> Images(JsonNode? node, List<JsonObject> all) => node switch
    {
        JsonArray list => list.SelectMany(n => Images(n, all)),
        JsonObject o when Resolve(o, all) is var image => Strings(image["url"]).Concat(Strings(image["contentUrl"])).Take(1),
        _ => Strings(node),
    };

    static string? Names(JsonNode? node, List<JsonObject> all)
    {
        var names = (node is JsonArray list ? list.AsEnumerable() : [node])
            .Select(n => n is JsonObject o ? Text(Resolve(o, all)["name"]) : Text(n))
            .Where(n => n is not null && !RecipeRules.IsWebAddress(n)).Distinct();
        return string.Join(", ", names) is { Length: > 0 } text ? text : null;
    }

    /// <summary>An object that is only {"@id": …} stands for a fuller one elsewhere on the page.</summary>
    static JsonObject Resolve(JsonObject o, List<JsonObject> all) =>
        o.Count == 1 && Strings(o["@id"]).FirstOrDefault() is { } id
            ? all.FirstOrDefault(other => other.Count > 1 && Strings(other["@id"]).Contains(id)) ?? o
            : o;

    static JsonNode Kept(JsonObject data)
    {
        var copy = data.DeepClone().AsObject();
        // Hundreds of comments would make every recipe list slow to read.
        if (copy.ToJsonString().Length > MaxKeptData)
            foreach (var name in new[] { "review", "reviews", "comment", "video" }) copy.Remove(name);
        return copy;
    }

    static decimal? Servings(string text)
    {
        if (decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)) return number > 0 ? number : null;
        var facts = new RecipeFacts();
        return facts.TakeWhole(text) ? facts.Servings : null;
    }

    static decimal? Minutes(JsonNode? node)
    {
        if (Text(node) is not { } text) return null;
        try
        {
            var minutes = (decimal)XmlConvert.ToTimeSpan(text.ToUpperInvariant()).TotalMinutes;
            return minutes > 0 ? minutes : null;
        }
        catch (Exception e) when (e is FormatException or OverflowException)
        {
            var facts = new RecipeFacts();
            return facts.TakeWhole(text) ? facts.Total : null;
        }
    }

    static IEnumerable<string> Strings(JsonNode? node) => node switch
    {
        JsonArray list => list.SelectMany(Strings),
        JsonValue value => value.TryGetValue<string>(out var text) ? [text] : [value.ToJsonString()],
        _ => [],
    };

    /// <summary>Each text in a list, or in the parts of an ItemList. Amounts given as separate data are put back into a line.</summary>
    static IEnumerable<string> Texts(JsonNode? node) => node switch
    {
        JsonArray list => list.SelectMany(Texts),
        JsonObject o when o["itemListElement"] is { } items => Texts(items),
        JsonObject o when o["item"] is { } item => Texts(item),
        JsonObject o => string.Join(' ', new[] { Text(o["value"]), Text(o["unitText"]), Text(o["name"]) ?? Text(o["text"]) }.OfType<string>()) is { Length: > 0 } text ? [text] : [],
        JsonValue => Strings(node).SelectMany(Lines),
        _ => [],
    };

    static string? Text(JsonNode? node) => Strings(node).Select(Plain).FirstOrDefault(t => t != "");

    /// <summary>Text can hold HTML, sometimes escaped twice.</summary>
    static IEnumerable<string> Lines(string text)
    {
        text = WebUtility.HtmlDecode(text);
        if (text.Contains('<')) text = PageText.Of(new HtmlParser().ParseDocument(text).Body!);
        return WebUtility.HtmlDecode(text).Split('\n').Select(l => Spaces().Replace(l, " ").Trim()).Where(l => l != "");
    }

    static string Plain(string text) => string.Join(' ', Lines(text));
}
