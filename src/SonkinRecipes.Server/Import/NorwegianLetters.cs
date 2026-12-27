using System.Text.RegularExpressions;
using SonkinRecipes.Core;

namespace SonkinRecipes.Server.Import;

/// <summary>
/// The text recognition knows æ, ø and å, but small print often comes out as "gronn" or "hândfull". Norwegian text
/// gets the letters back where only one reading makes sense in a kitchen. Text in other languages is left alone.
/// </summary>
public static partial class NorwegianLetters
{
    [GeneratedRegex(@"\b(?:og|med|til|eller|ikke|av|som|det|dl|ss|ts|stk)\b", RegexOptions.IgnoreCase)]
    private static partial Regex CommonWords();

    [GeneratedRegex(@"\b(?:och|und|mit|avec|les|msk|att)\b|[ßèêëïîûùç]", RegexOptions.IgnoreCase)]
    private static partial Regex OtherLanguages();

    [GeneratedRegex(@"[âäáàãÂÄÁÀÃ]")]
    private static partial Regex WrongA();

    [GeneratedRegex(@"[öôóÖÔÓ]")]
    private static partial Regex WrongO();

    // Beginnings and endings of words, each written as the letters look without the stroke.
    [GeneratedRegex(@"gr(?<o>o)nn|sm(?<o>o)r(?:et|e|en)?\b|\b(?:\w*[vr]\w*)?l(?<o>o)k(?:en|er)?\b|fl(?<o>o)te|kj(?<o>o)tt|tilbeh(?<o>o)r|br(?<o>o)d|b(?<o>o)nner|l(?<o>o)nnesirup|gulr(?<o>o)tter|\b(?<o>o)nsk|\br(?<o>o)r(?:en|e)?\b|\br(?<o>o)d(?:e|t)?\b|r(?<o>o)dl|\bt(?<o>o)rr|\bt(?<o>o)rk|\bs(?<o>o)tpotet|\bkj(?<o>o)l", RegexOptions.IgnoreCase)]
    private static partial Regex MissingStroke();

    /// <summary>AI models that know more Swedish than Norwegian write this.</summary>
    [GeneratedRegex(@"\bcitron", RegexOptions.IgnoreCase)]
    private static partial Regex Lemon();

    public static List<SeenLine> Restore(List<SeenLine> lines)
    {
        var words = lines.Sum(l => CommonWords().Count(l.Text));
        if (words < 3 || words < lines.Sum(l => OtherLanguages().Count(l.Text)) * 4) return lines;
        return lines.Select(l => l with { Text = Restore(l.Text) }).ToList();
    }

    /// <summary>The same for text that has no places, one line for each line.</summary>
    public static string RestoreText(string text) =>
        string.Join('\n', Restore(text.Split('\n').Select(l => new SeenLine(l, [], 1)).ToList()).Select(l => l.Text));

    static string Restore(string text)
    {
        text = text.Replace("aæ", "æ");
        text = Lemon().Replace(text, m => m.Value[0] == 'C' ? "Sitron" : "sitron");
        text = WrongA().Replace(text, m => char.IsUpper(m.Value[0]) ? "Å" : "å");
        text = WrongO().Replace(text, m => char.IsUpper(m.Value[0]) ? "Ø" : "ø");
        return MissingStroke().Replace(text, m =>
        {
            var o = m.Groups["o"];
            var at = o.Index - m.Index;
            return m.Value[..at] + (o.Value == "O" ? "Ø" : "ø") + m.Value[(at + 1)..];
        });
    }
}
