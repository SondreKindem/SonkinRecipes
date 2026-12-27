using System.Text.RegularExpressions;

namespace SonkinRecipes.Core;

/// <summary>
/// Finds ingredient lines from a picture whose amount was probably misread. Text recognition mostly fails on
/// fractions, which come out as "1% dl", "14 dl" or nothing at all, so those are worth a second look.
/// </summary>
public static partial class AmountCheck
{
    const string Unclear = "The amount is hard to read here. Compare it with the picture.";
    const double SureEnough = .6;

    [GeneratedRegex(@"[%$¥€£#\\|/_<>=~^]")]
    private static partial Regex OddSign();

    [GeneratedRegex(@"^(?:\S{1,6}\s+)?(?:ts|ss|dl|cl|ml|tbsp|tsp|cups?|kg|g|l|stk|fedd|håndfull|boks|pk|pakke)\b\.?\s+\p{L}", RegexOptions.IgnoreCase)]
    private static partial Regex UnitUpFront();

    [GeneratedRegex(@"^\d+\s*s\s", RegexOptions.IgnoreCase)]
    private static partial Regex LoneS();

    public static string? Problem(TextLine line)
    {
        var text = line.Text;
        var read = IngredientParser.Parse(text);
        if (read.Amount is null)
        {
            if (UnitUpFront().IsMatch(text)) return Unclear;
            // Letters and signs run together with a number, such as "1a dl" or "V½ ts".
            var start = text.Split(' ', 2)[0];
            return start.Length <= 6 && (start.Any(c => char.IsDigit(c) || "½¼¾⅓⅔".Contains(c)) || OddSign().IsMatch(start)) ? Unclear : null;
        }
        if (OddSign().IsMatch(text[..Math.Min(text.Length, 6)].Replace("1/", ""))) return Unclear;
        if (LoneS().IsMatch(text)) return "The unit is hard to read here. It could be ts or ss.";
        if (line.StartScore < SureEnough) return Unclear;
        return read.Unit?.ToLowerInvariant() switch
        {
            "dl" or "cup" or "cups" or "ss" or "ts" or "tbsp" or "tsp" when read.Amount >= 11 =>
                $"{IngredientParser.Split(read).Amount} {read.Unit} is a lot. It could be a fraction, such as 1½.",
            _ => null,
        };
    }
}
