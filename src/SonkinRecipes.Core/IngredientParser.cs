using System.Globalization;
using System.Text.RegularExpressions;

namespace SonkinRecipes.Core;

/// <summary>An ingredient line cut into the three columns shown on screen. Amount is text, exactly as written.</summary>
public readonly record struct IngredientParts(string Amount, string Unit, string Name);

/// <summary>
/// Reads amount, unit and food from a line such as "2-3 tbsp chopped dill".
/// A line it cannot read keeps only its text, because a missing amount is better than a wrong one.
/// </summary>
public static partial class IngredientParser
{
    const string Fractions = "¼½¾⅓⅔⅕⅖⅗⅘⅙⅚⅛⅜⅝⅞";
    static readonly decimal[] FractionValues =
        [1m / 4, 1m / 2, 3m / 4, 1m / 3, 2m / 3, 1m / 5, 2m / 5, 3m / 5, 4m / 5, 1m / 6, 5m / 6, 1m / 8, 3m / 8, 5m / 8, 7m / 8];

    // English and Norwegian. An unknown unit is not an error: it simply stays part of the food.
    static readonly HashSet<string> Units = new(StringComparer.OrdinalIgnoreCase)
    {
        "mg", "g", "gram", "grams", "hg", "kg", "kilo", "ml", "cl", "dl", "l", "liter", "litre", "liters", "litres",
        "milliliter", "milliliters", "millilitre", "millilitres", "centiliter", "centiliters", "centilitre", "centilitres",
        "deciliter", "deciliters", "decilitre", "decilitres", "desiliter",
        "milligram", "milligrams", "gramme", "grammes", "hektogram", "kilogram", "kilograms", "kilos",
        "oz", "ounce", "ounces", "lb", "lbs", "pound", "pounds", "pint", "pints", "quart", "quarts",
        "tsp", "teaspoon", "teaspoons", "tbsp", "tbs", "tablespoon", "tablespoons", "cup", "cups",
        "ts", "teskje", "teskjeer", "ss", "spiseskje", "spiseskjeer", "kopp", "kopper", "krm",
        "msk", "tsk", "spsk", "pinch", "pinches", "handful", "handfuls", "clove", "cloves", "slice", "slices", "tin", "tins", "can", "cans",
        "jar", "jars", "pack", "packs", "packet", "packets", "bunch", "bunches", "sprig", "sprigs", "stick", "sticks",
        "stk", "klype", "klyper", "neve", "never", "håndfull", "håndfuller", "fedd", "skive", "skiver", "boks", "bokser", "glass",
        "pakke", "pakker", "pk", "pose", "poser", "bunt", "bunter", "kvist", "kvister", "beger", "dråper",
    };

    // One number: "1 1/2", "1/2", "1½", "½", "1 000", "2,5", "2".
    const string Number = @"(?:\d+\s+\d+/\d+|\d+/\d+|\d+\s?[" + Fractions + "]|[" + Fractions + @"]|\d{1,3}(?:[ \u00A0]\d{3})+(?!\d)|\d+[.,]\d+|\d+)";

    // Many recipes spell small numbers out. The longer ones come first, so "en halv" is not read as "en".
    static readonly Dictionary<string, decimal> NumberWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en halv"] = .5m, ["et halvt"] = .5m, ["ei halv"] = .5m, ["half a"] = .5m, ["halvannen"] = 1.5m, ["halvannet"] = 1.5m,
        ["en"] = 1, ["et"] = 1, ["ei"] = 1, ["one"] = 1, ["a"] = 1, ["an"] = 1, ["to"] = 2, ["two"] = 2,
        ["tre"] = 3, ["three"] = 3, ["fire"] = 4, ["four"] = 4, ["fem"] = 5, ["five"] = 5, ["seks"] = 6, ["six"] = 6,
    };

    [GeneratedRegex(@"^(?:en halv|et halvt|ei halv|half a|halvannen|halvannet|one|to(?!\s+(?:taste|serve))|two|tre|three|fire(?!\s+roasted)|four|fem|five|seks|six|(?<article>en|et|ei|an|a))\s+(?<next>\p{L}+)", RegexOptions.IgnoreCase)]
    private static partial Regex NumberWord();

    [GeneratedRegex(@"^(?<min>" + Number + @")(?:\s*(?:-|–|—|to\b|til\b)\s*(?<max>" + Number + "))?", RegexOptions.IgnoreCase)]
    private static partial Regex AmountPattern();

    [GeneratedRegex(@"^[\p{L}]+")]
    private static partial Regex WordPattern();

    [GeneratedRegex(@"^(?:fl\.?\s*oz|fluid\s+(?:ounces?|oz))(?!\p{L})", RegexOptions.IgnoreCase)]
    private static partial Regex FluidOunce();

    /// <summary>The only unit of two words.</summary>
    public static bool IsFluidOunce(string unit) => FluidOunce().Match(unit).Length == unit.Length && unit != "";

    public static Ingredient Parse(string line)
    {
        var text = line.Trim();
        var plain = new Ingredient { Text = text };
        if (!TryReadAmount(text, out var min, out var max, out var length)) return plain;

        var rest = text[length..];
        var glued = rest.Length > 0 && !char.IsWhiteSpace(rest[0]);
        rest = rest.TrimStart();

        string? unit = null;
        var word = FluidOunce().Match(rest) is { Success: true } two ? two.Value : WordPattern().Match(rest).Value;
        if (Units.Contains(word) || IsFluidOunce(word))
        {
            unit = word;
            rest = rest[word.Length..].TrimStart('.', ' ', '\u00A0');
        }
        // "7up" or "3-korn" is a name, not an amount.
        else if (glued) return plain;

        return new Ingredient { Text = text, Amount = min, AmountMax = max, Unit = unit, Item = FoodIn(rest) };
    }

    /// <summary>Cuts a line into columns. When amount and text do not match up, everything stays in the name.</summary>
    public static IngredientParts Split(Ingredient i)
    {
        var whole = new IngredientParts("", "", i.Text);
        if (i.Amount is null || !TryReadAmount(i.Text, out var min, out var max, out var length)) return whole;
        if (min != i.Amount || max != i.AmountMax) return whole;

        var amount = i.Text[..length];
        var rest = i.Text[length..].TrimStart();
        if (i.Unit is null)
        {
            // A recipe saved before a unit was known has that unit in the food.
            var unit = Parse(i.Text).Unit ?? "";
            return new(amount, unit, unit == "" ? rest : rest[unit.Length..].TrimStart('.', ' ', '\u00A0'));
        }
        if (!rest.StartsWith(i.Unit, StringComparison.OrdinalIgnoreCase)) return whole;
        return new(amount, i.Unit, rest[i.Unit.Length..].TrimStart('.', ' ', '\u00A0'));
    }

    /// <summary>Builds a line from the three columns. With only a name, the name is read as a whole line.</summary>
    public static Ingredient Join(IngredientParts parts)
    {
        string amount = parts.Amount.Trim(), unit = parts.Unit.Trim(), name = parts.Name.Trim();
        if (amount == "" && unit == "") return Parse(name);

        var text = string.Join(' ', new[] { amount, unit, name }.Where(p => p != ""));
        // An amount in words is only one when something follows it.
        if ((!TryReadAmount(amount, out var min, out var max, out var length) || length != amount.Length)
            && (!TryReadAmount(text, out min, out max, out length) || length != amount.Length))
            return new Ingredient { Text = text };
        return new Ingredient { Text = text, Amount = min, AmountMax = max, Unit = unit == "" ? null : unit, Item = FoodIn(name) };
    }

    /// <summary>The amount as text, multiplied by <paramref name="factor"/>.</summary>
    public static string Scale(Ingredient i, decimal factor, IFormatProvider? culture = null)
    {
        if (i.Amount is not { } amount) return "";
        var text = Format(amount * factor);
        return i.AmountMax is { } max ? $"{text}–{Format(max * factor)}" : text;

        string Format(decimal value)
        {
            // Two decimals are plenty in a kitchen, but a small amount must not turn into 0.
            var rounded = Math.Round(value, 2, MidpointRounding.AwayFromZero);
            return (rounded == 0 ? Math.Round(value, 4) : rounded).ToString("0.####", culture ?? CultureInfo.CurrentCulture);
        }
    }

    // One of it, and more of it. Units that are the same either way, such as "g" and "ss", are not here.
    static readonly (string One, string More)[] Forms =
    [
        .. new[] { "cup", "pint", "quart", "ounce", "pound", "teaspoon", "tablespoon", "gram", "gramme", "kilogram", "milligram",
            "liter", "litre", "milliliter", "millilitre", "centiliter", "centilitre", "deciliter", "decilitre",
            "handful", "clove", "slice", "tin", "can", "jar", "pack", "packet", "sprig", "stick" }.Select(one => (one, one + "s")),
        ("pinch", "pinches"), ("bunch", "bunches"),
        ("teskje", "teskjeer"), ("spiseskje", "spiseskjeer"), ("kopp", "kopper"), ("klype", "klyper"), ("neve", "never"), ("håndfull", "håndfuller"),
        ("skive", "skiver"), ("boks", "bokser"), ("pakke", "pakker"), ("pose", "poser"), ("bunt", "bunter"), ("kvist", "kvister"),
    ];

    /// <summary>The unit as it is written for this many: "cup" for 1 or less, and "cups" for more.</summary>
    /// <param name="language">The language of the recipe. Norwegian has "liter" and "gram" for any number.</param>
    public static string UnitFor(string unit, decimal count, string? language = null)
    {
        if (language is not null && !language.StartsWith("en", StringComparison.OrdinalIgnoreCase)
            && (unit.EndsWith("liter", StringComparison.OrdinalIgnoreCase) || unit.EndsWith("gram", StringComparison.OrdinalIgnoreCase))) return unit;
        foreach (var (one, more) in Forms)
        {
            if (!unit.Equals(one, StringComparison.OrdinalIgnoreCase) && !unit.Equals(more, StringComparison.OrdinalIgnoreCase)) continue;
            var form = count > 1 ? more : one;
            return char.IsUpper(unit[0]) ? char.ToUpperInvariant(form[0]) + form[1..] : form;
        }
        return unit;
    }

    /// <summary>The food without what follows it: "salmon, in cubes" is "salmon".</summary>
    static string? FoodIn(string rest)
    {
        var end = rest.IndexOfAny([',', '(', ';']);
        var food = (end < 0 ? rest : rest[..end]).Trim();
        return food == "" ? null : food;
    }

    static bool TryReadAmount(string text, out decimal min, out decimal? max, out int length)
    {
        min = 0;
        max = null;
        length = 0;
        // "A pinch of salt" has an amount, but "a good lump of butter" does not.
        if (NumberWord().Match(text) is { Success: true } word && (!word.Groups["article"].Success || Units.Contains(word.Groups["next"].Value)))
        {
            length = word.Groups["next"].Index;
            while (char.IsWhiteSpace(text[length - 1])) length--;
            min = NumberWords[text[..length]];
            return true;
        }
        var match = AmountPattern().Match(text);
        if (!match.Success || ReadNumber(match.Groups["min"].Value) is not { } low || low <= 0) return false;
        // The number goes on, as in "2.5.1" or "1/2/3".
        if (match.Length < text.Length && text[match.Length] is '/' or '.' or ',' && match.Length + 1 < text.Length && char.IsDigit(text[match.Length + 1])) return false;
        if (match.Groups["max"].Success)
        {
            if (ReadNumber(match.Groups["max"].Value) is not { } high || high < low) return false;
            max = high;
        }
        min = low;
        length = match.Length;
        return true;
    }

    static decimal? ReadNumber(string text)
    {
        text = text.Trim();
        var special = Fractions.IndexOf(text[^1]);
        if (special >= 0)
            return text.Length == 1 ? FractionValues[special] : Whole(text[..^1]) + FractionValues[special];

        var slash = text.IndexOf('/');
        if (slash >= 0)
        {
            var parts = text.Split([' ', '\u00A0', '/'], StringSplitOptions.RemoveEmptyEntries);
            if (Whole(parts[^1]) is not { } divisor || divisor == 0) return null;
            var fraction = Whole(parts[^2]) / divisor;
            return parts.Length == 3 ? Whole(parts[0]) + fraction : fraction;
        }

        var separator = text.IndexOfAny(['.', ',']);
        // "1.000" is a thousand to some and one to others.
        if (separator > 0 && text.Length - separator == 4 && text[0] != '0') return null;
        return Whole(text.Replace(',', '.'));

        static decimal? Whole(string digits) =>
            decimal.TryParse(digits.Replace(" ", "").Replace("\u00A0", ""), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null;
    }
}
