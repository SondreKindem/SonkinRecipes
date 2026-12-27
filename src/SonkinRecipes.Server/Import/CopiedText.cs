using System.Net;
using System.Text.RegularExpressions;

namespace SonkinRecipes.Server.Import;

/// <summary>Turns the Markdown that a text-copying model answers with into plain lines, with only # and - left of it.</summary>
public static partial class CopiedText
{
    const int MostRepeats = 3;

    [GeneratedRegex(@"\\[dt]?frac\s*\{\s*(\d+)\s*\}\s*\{\s*(\d+)\s*\}")]
    private static partial Regex Fraction();

    [GeneratedRegex(@"\$\$?|\\[()\[\]]|\\(?:text|mathrm)\b|\\[,;]")]
    private static partial Regex Formula();

    [GeneratedRegex(@"</t[dh]>\s*<t[dh][^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex NextCell();

    [GeneratedRegex(@"<br\s*/?>|</(?:tr|p|li|div|h\d|table)>", RegexOptions.IgnoreCase)]
    private static partial Regex LineEnd();

    [GeneratedRegex(@"</?[a-z][^>]*>|!\[[^\]]*\]\([^)]*\)", RegexOptions.IgnoreCase)]
    private static partial Regex Tag();

    [GeneratedRegex(@"^\s*\|?(?:\s*:?-{2,}:?\s*\|)+(?:\s*:?-{2,}:?)?\s*$|^\s*(?:-{3,}|\*{3,}|_{3,}|```\w*)\s*$")]
    private static partial Regex Ruler();

    [GeneratedRegex(@"^\s*\|(?<cells>.+)\|\s*$")]
    private static partial Regex Row();

    [GeneratedRegex(@"\*\*|__|(?<![\w*])\*(?=\S)|(?<=\S)\*(?![\w*])")]
    private static partial Regex Emphasis();

    [GeneratedRegex(@"^(?:>\s*)+")]
    private static partial Regex Quote();

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex Gap();

    public static string Clean(string markdown)
    {
        var text = Fraction().Replace(markdown.ReplaceLineEndings("\n"), "$1/$2");
        text = Formula().Replace(text, "");
        text = Tag().Replace(LineEnd().Replace(NextCell().Replace(text, " "), "\n"), "");
        text = WebUtility.HtmlDecode(text);

        List<string> lines = [];
        var repeats = 0;
        foreach (var raw in text.Split('\n'))
        {
            if (Ruler().IsMatch(raw)) continue;
            var line = Row().Match(raw) is { Success: true } row ? row.Groups["cells"].Value.Replace('|', ' ') : raw;
            line = Gap().Replace(Emphasis().Replace(Quote().Replace(line.Trim(), ""), ""), " ").Trim();
            // A heading belongs to what comes right after it.
            if (line == "" && lines is [.., ['#', ..]]) continue;
            repeats = line != "" && lines.Count > 0 && line == lines[^1] ? repeats + 1 : 0;
            if (repeats < MostRepeats) lines.Add(line);
        }
        return string.Join('\n', lines).Trim();
    }
}
