using System.Globalization;
using System.Text.RegularExpressions;

namespace SonkinRecipes.Core;

public enum UnitSystem { AsWritten, Metric, Us }

/// <summary>
/// Shows amounts and temperatures in other units. The recipe itself is never changed, so nothing is rounded twice.
/// What cannot be converted with certainty stays as written. Volume never becomes weight, since that depends on the food.
/// </summary>
public static partial class UnitConverter
{
    /// <summary>Size is in millilitres or grams. Spoons have no system, because they are the same size in both.</summary>
    sealed record Measure(bool Weight, decimal Size, UnitSystem? System);

    /// <summary>A unit to convert to, and the amounts it is practical for.</summary>
    sealed record Target(string Unit, decimal Least, decimal Most);

    // US kitchen sizes. A cup is 240 ml on American packages and measuring cups.
    static readonly Dictionary<string, Measure> Measures = Table(
        (new(false, 1, UnitSystem.Metric), "ml milliliter milliliters millilitre millilitres"),
        (new(false, 10, UnitSystem.Metric), "cl centiliter centiliters centilitre centilitres"),
        (new(false, 100, UnitSystem.Metric), "dl deciliter deciliters decilitre decilitres desiliter"),
        (new(false, 1000, UnitSystem.Metric), "l liter litre liters litres"),
        (new(true, .001m, UnitSystem.Metric), "mg milligram milligrams"),
        (new(true, 1, UnitSystem.Metric), "g gram grams gramme grammes"),
        (new(true, 100, UnitSystem.Metric), "hg hektogram"),
        (new(true, 1000, UnitSystem.Metric), "kg kilo kilos kilogram kilograms"),
        (new(false, 1, null), "krm"),
        (new(false, 5, null), "tsp teaspoon teaspoons ts tsk teskje teskjeer"),
        (new(false, 15, null), "tbsp tbs tablespoon tablespoons ss msk spsk spiseskje spiseskjeer"),
        (new(false, 240, UnitSystem.Us), "cup cups"),
        (new(false, 480, UnitSystem.Us), "pint pints"),
        (new(false, 960, UnitSystem.Us), "quart quarts"),
        (new(true, 28.35m, UnitSystem.Us), "oz ounce ounces"),
        (new(true, 453.6m, UnitSystem.Us), "lb lbs pound pounds"));

    static readonly Measure FluidOunce = new(false, 30, UnitSystem.Us);

    static readonly Target[] Volumes =
        [new("ml", 1, 2000), new("dl", .25m, 50), new("l", .1m, 1000), new("tsp", .125m, 24), new("tbsp", .33m, 16), new("fl oz", .5m, 64), new("cup", .125m, 1000)];
    static readonly Target[] Weights = [new("g", 1, 5000), new("kg", .1m, 1000), new("oz", .25m, 64), new("lb", .125m, 1000)];

    static Dictionary<string, Measure> Table(params (Measure Measure, string Names)[] rows) => rows
        .SelectMany(r => r.Names.Split(' ').Select(name => (name, r.Measure)))
        .ToDictionary(p => p.name, p => p.Measure, StringComparer.OrdinalIgnoreCase);

    /// <summary>"1 lb 4 oz", "1 cup/240 ml" and "1 cup plus 2 tbsp" hold a second amount that belongs to the first.</summary>
    [GeneratedRegex(@"^(?:[^\p{L}(]|(?:plus|minus|and|og|or|eller|to|til|pluss)\s+(?:(?:an?|en|et)\s|[\d¼½¾⅓⅔⅛⅜⅝⅞]))", RegexOptions.IgnoreCase)]
    private static partial Regex SecondAmount();

    static Measure? MeasureOf(string unit) => Measures.GetValueOrDefault(unit) ?? (IngredientParser.IsFluidOunce(unit) ? FluidOunce : null);

    static (Measure Measure, decimal Min, decimal Max)? Read(Ingredient i)
    {
        var parts = IngredientParser.Split(i);
        if (parts.Amount == "" || MeasureOf(parts.Unit) is not { } measure || SecondAmount().IsMatch(parts.Name)) return null;
        return (measure, i.Amount!.Value * measure.Size, (i.AmountMax ?? i.Amount.Value) * measure.Size);
    }

    /// <summary>Whether the line goes on with another amount, so that the first one is not the whole truth.</summary>
    public static bool HasSecondAmount(Ingredient i) => IngredientParser.Split(i) is { Amount: not "" } parts && MeasureOf(parts.Unit) is not null && SecondAmount().IsMatch(parts.Name);

    /// <summary>
    /// Adds up amounts of the same food. Volumes go together, weights go together, and so does everything counted in the same unit.
    /// What cannot be added stays beside it, as in "200 g + 1 can".
    /// </summary>
    public static string Sum(IEnumerable<ShoppingItem> items, UnitSystem system) => string.Join(" + ", items
        .Where(i => i.Amount is not null)
        .GroupBy(i => MeasureOf(i.Unit ?? "") is { } measure ? (Measured: true, Kind: measure.Weight ? "weight" : "volume") : (Measured: false, Kind: CountedIn(i)))
        .Select(g => g.Key.Measured ? SumMeasured(g.ToList(), system) : SumOf(g.ToList(), g.Key.Kind == "" ? "" : g.First().Unit!, false, false)));

    /// <summary>"3 stk" is three of something, just like "3".</summary>
    static string CountedIn(ShoppingItem i) => i.Unit is null || i.Unit.Equals("stk", StringComparison.OrdinalIgnoreCase) ? "" : IngredientParser.UnitFor(i.Unit, 1, i.Language).ToLowerInvariant();

    static string SumMeasured(List<ShoppingItem> items, UnitSystem system)
    {
        var measures = items.Select(i => MeasureOf(i.Unit!)!).Distinct().ToList();
        var to = system == UnitSystem.AsWritten ? measures.Select(m => m.System).FirstOrDefault(s => s is not null) : system;
        if (measures is [var only] && (only.System is null || only.System == to)) return SumOf(items, items[0].Unit!, only.System == UnitSystem.Metric, only.Weight);

        decimal min = items.Sum(i => i.Amount!.Value * MeasureOf(i.Unit!)!.Size), max = items.Sum(i => (i.AmountMax ?? i.Amount!.Value) * MeasureOf(i.Unit!)!.Size);
        // Only spoons, of different sizes.
        if (measures.All(m => m.System is null)) to = UnitSystem.Us;
        var unit = Best(measures[0].Weight, to!.Value, min, max);
        if (unit == "cup" && measures.All(m => m.System is null)) unit = "tbsp";
        return Write(min, max, unit, items[0].Language);
    }

    /// <summary>For amounts that all have the same unit, which is kept.</summary>
    static string SumOf(List<ShoppingItem> items, string unit, bool metric, bool weight)
    {
        decimal min = items.Sum(i => i.Amount!.Value), max = items.Sum(i => i.AmountMax ?? i.Amount!.Value);
        string low = Number(min), high = Number(max);
        return $"{(low == high ? low : $"{low}–{high}")} {IngredientParser.UnitFor(unit, max, items[0].Language)}".TrimEnd();

        string Number(decimal value) => (metric ? null : Fraction(value, weight)) ?? Decimal(Math.Round(value, 2) is > 0 and var rounded ? rounded : Math.Round(value, 4));
    }

    /// <summary>Whether choosing between metric and US would change anything in this line.</summary>
    public static bool HasSystem(Ingredient i) => Read(i)?.Measure.System is not null;

    /// <summary>The amount with its unit, or null when it should stay as written.</summary>
    /// <param name="factor">What the amounts are multiplied by, for another number of servings.</param>
    /// <param name="language">The language of the recipe, for the names of the spoons.</param>
    public static string? Convert(Ingredient i, UnitSystem system, decimal factor = 1, string? language = null)
    {
        if (system == UnitSystem.AsWritten || Read(i) is not { Measure.System: { } from } read || from == system) return null;
        decimal min = read.Min * factor, max = read.Max * factor;
        return Write(min, max, Best(read.Measure.Weight, system, min, max), language);
    }

    /// <summary>The amount in one particular unit from <see cref="Choices"/>, or null when that is not possible.</summary>
    public static string? ConvertTo(Ingredient i, string unit, decimal factor = 1, string? language = null) =>
        Read(i) is { } read && MeasureOf(unit) is { } to && to.Weight == read.Measure.Weight
            ? Write(read.Min * factor, read.Max * factor, unit, language) : null;

    /// <summary>The other units that are practical for this amount.</summary>
    public static List<(string Unit, string Text)> Choices(Ingredient i, decimal factor = 1, string? language = null)
    {
        if (Read(i) is not { } read) return [];
        return (read.Measure.Weight ? Weights : Volumes)
            .Where(t => MeasureOf(t.Unit) is { } to && to != read.Measure && read.Min * factor / to.Size >= t.Least && read.Max * factor / to.Size <= t.Most)
            .Select(t => (t.Unit, Write(read.Min * factor, read.Max * factor, t.Unit, language))).ToList();
    }

    static string Best(bool weight, UnitSystem system, decimal min, decimal max)
    {
        if (system == UnitSystem.Metric)
            return weight ? min < 1000 ? "g" : "kg" : min < 100 ? "ml" : min < 1000 ? "dl" : "l";
        if (weight) return min < Measures["lb"].Size ? "oz" : "lb";
        // The largest measure that comes close: 1 dl is not a neat part of a cup, but it is 6½ tablespoons.
        foreach (var (unit, least) in new[] { ("cup", .25m), ("tbsp", 1m) })
        {
            var size = Measures[unit].Size;
            if (min / size >= least && Fraction(min / size) is not null && Fraction(max / size) is not null) return unit;
        }
        return "tsp";
    }

    static string Write(decimal min, decimal max, string unit, string? language)
    {
        var to = MeasureOf(unit)!;
        min /= to.Size;
        max /= to.Size;
        string low = Number(min), high = Number(max);
        var name = (unit, language?.Split('-', '_')[0].ToLowerInvariant()) switch
        {
            ("tsp", "nb" or "no" or "nn") => "ts",
            ("tbsp", "nb" or "no" or "nn") => "ss",
            ("tsp", "sv") => "tsk",
            ("tbsp", "sv") => "msk",
            ("cup", _) when high is not ("1" or "⅛" or "¼" or "⅓" or "⅜" or "½" or "⅝" or "⅔" or "¾" or "⅞") && max > 1 => "cups",
            _ => unit,
        };
        return $"{(low == high ? low : $"{low}–{high}")} {name}";

        string Number(decimal value) => to.System == UnitSystem.Metric ? Decimal(Rounded(value, unit)) : Fraction(value, to.Weight) ?? Decimal(Math.Round(value, value < 1 ? 2 : 1));
    }

    static string Decimal(decimal value) => value.ToString("0.####", CultureInfo.CurrentCulture);

    /// <summary>As exact as a kitchen scale or a measuring jug needs, and never 0.</summary>
    static decimal Rounded(decimal value, string unit)
    {
        var step = unit switch
        {
            "ml" or "g" => value switch { < 1 => .1m, < 10 => .5m, < 50 => 1, < 250 => 5, _ => 10 },
            "dl" => value < 1 ? .05m : .1m,
            _ => .05m,
        };
        var rounded = Math.Round(value / step, MidpointRounding.AwayFromZero) * step;
        return rounded == 0 ? Math.Round(value, 4) : rounded;
    }

    static readonly Dictionary<decimal, string> Signs = new()
    {
        [0] = "", [1 / 8m] = "⅛", [1 / 4m] = "¼", [Third(1)] = "⅓", [3 / 8m] = "⅜", [1 / 2m] = "½", [5 / 8m] = "⅝", [Third(2)] = "⅔", [3 / 4m] = "¾", [7 / 8m] = "⅞",
    };

    static decimal Third(int count) => Math.Round(count / 3m, 6);

    /// <summary>Such as "1½", or null when no ordinary fraction is close. The simple ones are preferred.
    /// Scales show no thirds, so weights have none.</summary>
    static string? Fraction(decimal value, bool weight = false)
    {
        var near = new[] { 1, 2, 3, 4, 8 }.Where(parts => parts != 3 || !weight).Select(parts =>
        {
            var count = Math.Round(value * parts, MidpointRounding.AwayFromZero);
            var whole = Math.Floor(count / parts);
            var rest = count - whole * parts;
            return (Whole: whole, Part: parts == 3 ? Third((int)rest) : rest / parts, Parts: parts);
        }).Where(f => f.Whole + f.Part > 0).ToList();
        decimal Off((decimal Whole, decimal Part, int Parts) f) => Math.Abs(f.Whole + f.Part - value) / value;

        var simple = near.Where(f => f.Parts != 8 && Off(f) <= (f.Part == 0 ? .02m : .03m)).ToList();
        if (simple.Count == 0) simple = near.Where(f => Off(f) <= .055m).OrderBy(Off).ToList();
        return simple.Count == 0 ? null : (simple[0].Whole == 0 ? "" : simple[0].Whole.ToString("0", CultureInfo.InvariantCulture)) + Signs[simple[0].Part];
    }

    // "350°F", "180-200 °C", "200 grader", "350 degrees". A lone C or F needs three digits, since "2 C flour" is cups.
    [GeneratedRegex(@"(?<![\d.,−–-]|minus\s)(?<min>\d{1,3})(?:(?<dash>\s*(?:-|–|—|to|til)\s*)(?<max>\d{1,3}))?(?:\s*(?:[°º˚]|degrees?\b|deg\b|grader\b)\s*(?<unit>fahrenheit|celsius|[FC])?(?!\p{L})|(?<=\d{3})\s?(?<unit>[FC])(?!\p{L}))", RegexOptions.IgnoreCase)]
    private static partial Regex Temperature();

    [GeneratedRegex(@"^[\s(/,;|–-]*(?:or|eller)?[\s(]*$", RegexOptions.IgnoreCase)]
    private static partial Regex Between();

    /// <summary>The text with its temperatures in the chosen system: °C for metric and °F for US.</summary>
    public static string Temperatures(string text, UnitSystem system)
    {
        if (system == UnitSystem.AsWritten) return text;
        var wanted = system == UnitSystem.Metric ? 'C' : 'F';
        var found = Temperature().Matches(text).Select(m => (Match: m, Scale: ScaleOf(m))).Where(t => t.Scale is not null).ToList();
        for (var n = found.Count - 1; n >= 0; n--)
        {
            var (match, scale) = found[n];
            // "350°F (175°C)" says it already.
            if (scale == wanted || (n > 0 && SamePlace(n - 1, n)) || (n + 1 < found.Count && SamePlace(n, n + 1))) continue;
            var numbers = Degrees(match.Groups["min"].Value);
            if (match.Groups["max"].Success) numbers += match.Groups["dash"].Value + Degrees(match.Groups["max"].Value);
            text = $"{text[..match.Index]}{numbers}°{wanted}{text[(match.Index + match.Length)..]}";
        }
        return text;

        bool SamePlace(int first, int second)
        {
            var end = found[first].Match.Index + found[first].Match.Length;
            return found[first].Scale != found[second].Scale && Between().IsMatch(text[end..found[second].Match.Index]);
        }

        string Degrees(string digits)
        {
            var degrees = decimal.Parse(digits, CultureInfo.InvariantCulture);
            var celsius = wanted == 'C' ? (degrees - 32) / 1.8m : degrees;
            var value = wanted == 'C' ? celsius : degrees * 1.8m + 32;
            // Ovens go in steps of 5. Meat and sugar are measured more exactly.
            var step = celsius >= 140 ? 5 : 1;
            return (Math.Round(value / step, MidpointRounding.AwayFromZero) * step).ToString("0", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Whether choosing between metric and US would change a temperature in this text.</summary>
    public static bool HasTemperature(string text) =>
        Temperatures(text, UnitSystem.Metric) != text || Temperatures(text, UnitSystem.Us) != text;

    static char? ScaleOf(Match match)
    {
        if (match.Groups["unit"] is { Success: true } unit) return char.ToUpperInvariant(unit.Value[0]);
        if (match.Value.Contains("grader", StringComparison.OrdinalIgnoreCase)) return 'C';
        // No kitchen oven reaches 300°C, so "350 degrees" can only be Fahrenheit. "200 degrees" could be either.
        return int.Parse(match.Groups["min"].Value, CultureInfo.InvariantCulture) > 300 ? 'F' : null;
    }
}
