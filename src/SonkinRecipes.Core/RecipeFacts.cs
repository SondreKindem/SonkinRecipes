using System.Globalization;
using System.Text.RegularExpressions;

namespace SonkinRecipes.Core;

/// <summary>Servings and times found in a short line such as "Tid: 20 minutter  Porsjoner: 2".</summary>
public sealed partial class RecipeFacts
{
    const string Hours = @"(?:timer|time|hours?|hrs?|t|h)\b";
    const string Minutes = @"(?:minu\w*|mins?|m)\b";
    const string Duration = @"(?:(?<h>\d+(?:[.,]\d+)?)\s*" + Hours + @"\.?(?:\s*(?:og|and|,)?\s*(?<m>\d+)\s*" + Minutes + @")?|(?<m>\d+)(?:\s*[-–]\s*(?<m2>\d+))?\s*" + Minutes + ")";

    [GeneratedRegex(@"\b(?:antall\s+)?(?:porsjoner|porsjon|servings|serves|personer|yield|portions)\b[^\p{L}\d]{0,8}(?<n>\d+(?:[.,]\d+)?)(?!\s*[\d/])|(?<n>\d+)\s*(?:porsjoner|personer|pers\b|servings|people|portions)", RegexOptions.IgnoreCase)]
    private static partial Regex ServingsPattern();

    [GeneratedRegex(@"(?:(?<prep>prep\w*(?:\s*time)?|forberedelse\w*)|(?<cook>cook\w*(?:\s*time)?|bak(?:e|ing)\s*time|steketid|koketid)|(?<total>total\w*(?:\s*time)?|tidsbruk|tid|time|ready\s+in|klar\s+på))?[^\p{L}\d]{0,6}(?:ca\.?\s*|about\s*)?" + Duration, RegexOptions.IgnoreCase)]
    private static partial Regex TimePattern();

    public decimal? Servings { get; private set; }
    public decimal? Prep { get; private set; }
    public decimal? Cook { get; private set; }
    public decimal? Total { get; private set; }

    /// <summary>
    /// Takes the facts out of a line and returns what is left of it. The first value found for each fact stays.
    /// </summary>
    public string Take(string line)
    {
        line = ServingsPattern().Replace(line, m =>
        {
            Servings ??= Positive(m.Groups["n"].Value);
            return " ";
        });
        return TimePattern().Replace(line, m =>
        {
            // The longer end of "20-25 min", so nobody eats late.
            var minutes = m.Groups["m2"].Success ? m.Groups["m2"].Value : m.Groups["m"].Value;
            var time = (Positive(m.Groups["h"].Value) ?? 0) * 60 + (Positive(minutes) ?? 0);
            if (time <= 0) return m.Value;
            if (m.Groups["prep"].Success) Prep ??= time;
            else if (m.Groups["cook"].Success) Cook ??= time;
            else Total ??= time;
            return " ";
        });
    }

    /// <summary>Reads a line only when it is about nothing but facts. "Bake for 20 minutes" is not.</summary>
    public bool TakeWhole(string line)
    {
        if (line.Length > 80) return false;
        var trial = new RecipeFacts();
        var rest = trial.Take(line);
        if (rest == line || rest.Count(char.IsLetter) > 0) return false;
        Take(line);
        return true;
    }

    public void AddTo(Recipe recipe)
    {
        recipe.Servings ??= Servings;
        recipe.PrepMinutes ??= Prep;
        recipe.CookMinutes ??= Cook;
        recipe.TotalMinutes ??= Total;
    }

    static decimal? Positive(string text) =>
        decimal.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) && value > 0 ? value : null;
}
