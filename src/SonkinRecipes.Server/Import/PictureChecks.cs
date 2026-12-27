using SonkinRecipes.Core;

namespace SonkinRecipes.Server.Import;

/// <summary>Finds the place in the picture for each ingredient line, and the lines that need a second look.</summary>
public static class PictureChecks
{
    const string NotThere = "This line was not found in the picture. Check that it is really there.";

    public static List<LineCheck> Of(TextRecipe found) => found.Lines
        .SelectMany((lines, group) => lines.Select((line, item) => new LineCheck(group, item, AmountCheck.Problem(line), line.Area)))
        .Where(c => c.Message is not null || c.Area is not null).ToList();

    /// <summary>Whether a model skipped most of the list, which small ones sometimes do.</summary>
    public static bool MissesMost(Recipe read, List<LineCheck> checks, TextRecipe found) =>
        ((read.Ingredients?.Sum(g => g.Items.Count) ?? 0) - checks.Count(c => c.Message == NotThere)) * 2 < found.Lines.Sum(g => g.Count);

    /// <summary>
    /// An AI model can make up a line that looks right. The light text recognition has no imagination, so a line
    /// or an amount that the two do not agree on is worth a look.
    /// </summary>
    public static List<LineCheck> Compare(Recipe read, IReadOnlyCollection<string> unsure, List<TextLine> seen)
    {
        List<LineCheck> checks = [];
        var free = seen.ToList();
        for (var g = 0; g < (read.Ingredients?.Count ?? 0); g++)
        {
            for (var i = 0; i < read.Ingredients![g].Items.Count; i++)
            {
                var line = read.Ingredients[g].Items[i];
                var match = free.Select(l => (Line: l, Alike: Alike(l.Text, line.Text))).OrderByDescending(m => m.Alike).FirstOrDefault();
                string? message;
                if (match.Line is null || match.Alike < .55)
                {
                    match = default;
                    message = NotThere;
                }
                else
                {
                    free.Remove(match.Line);
                    message = AmountCheck.Problem(match.Line);
                    var other = IngredientParser.Parse(match.Line.Text);
                    if (message is null && (other.Amount != line.Amount || other.AmountMax != line.AmountMax))
                        message = "The amount could be read in more than one way. Compare it with the picture.";
                }
                if (unsure.Contains(line.Text)) message ??= "The AI model was not sure about this line.";
                if (message is not null || match.Line?.Area is not null) checks.Add(new(g, i, message, match.Line?.Area));
            }
        }
        return checks;
    }

    /// <summary>How alike two lines are, from 0 to 1, by their letters.</summary>
    static double Alike(string a, string b)
    {
        a = Letters(a);
        b = Letters(b);
        if (a.Length == 0 || b.Length == 0) return 0;
        // One line on the page can be the start of a longer one from the model.
        if (Math.Min(a.Length, b.Length) >= 8 && (a.StartsWith(b) || b.StartsWith(a))) return .9;
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var corner = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var next = Math.Min(Math.Min(row[j], row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1));
                (corner, row[j]) = (row[j], next);
            }
        }
        return 1 - (double)row[b.Length] / Math.Max(a.Length, b.Length);

        static string Letters(string text) => string.Concat(text.Where(char.IsLetter)).ToLowerInvariant();
    }
}
