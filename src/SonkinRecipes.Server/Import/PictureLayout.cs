using System.Text.RegularExpressions;
using SonkinRecipes.Core;

namespace SonkinRecipes.Server.Import;

/// <summary>
/// Puts the pieces of text found in a picture back into lines and blocks, in reading order. Everything is
/// compared with near neighbours only, so a page photographed at an angle still works.
/// </summary>
public static partial class PictureLayout
{
    // All distances are in heights of the letters.
    const double WordGap = 2.5, LineGap = 1.0, Indent = 3, ColumnStart = .12;

    [GeneratedRegex(@"^\W*\d{1,4}\W*[\p{L} ]{0,25}$|^[\p{L} ]{0,25}\W+\d{1,4}$")]
    private static partial Regex PageNumber();

    sealed class Piece
    {
        public required string Text;
        public required double Left, Right, Height, StartScore;
        public required (double Top, double Bottom) Start, End;
        public required PhotoArea Area;
        public double LeftMiddle => (Start.Top + Start.Bottom) / 2;
        public double RightMiddle => (End.Top + End.Bottom) / 2;
        public double Top => Math.Min(Start.Top, End.Top);
    }

    public static List<TextBlock> Blocks(SeenPicture picture, string imageId)
    {
        var lines = JoinWords(NorwegianLetters.Restore(picture.Lines).Select(l => PieceOf(l, picture, imageId)).ToList());
        var bottom = lines.Count == 0 ? 0 : lines.Max(l => l.Top);
        var top = lines.Count == 0 ? 0 : lines.Min(l => l.Top);

        var blocks = Group(lines)
            // The foot of a page, such as "44 // Everyday food", is not part of the recipe.
            .Where(b => !(b.Count == 1 && lines.Count > 5 && b[0].Top > top + (bottom - top) * .88 && PageNumber().IsMatch(b[0].Text)))
            .OrderBy(b => b.Min(l => l.Left)).ToList();

        // Blocks that start at about the same place across the page form a column, read from top to bottom.
        List<List<List<Piece>>> columns = [];
        foreach (var block in blocks)
        {
            if (columns.Count > 0 && block.Min(l => l.Left) - columns[^1].Min(b => b.Min(l => l.Left)) < picture.Width * ColumnStart) columns[^1].Add(block);
            else columns.Add([block]);
        }
        return columns.SelectMany(c => c.OrderBy(b => b[0].Top)).Select(b => new TextBlock(b.Select(l => new TextLine(l.Text)
        {
            X = l.Left, Height = l.Height, Area = l.Area, StartScore = l.StartScore,
        }).ToList())).ToList();
    }

    static Piece PieceOf(SeenLine line, SeenPicture picture, string imageId)
    {
        var c = line.Corners;
        double left = c.Min(p => p.X), right = c.Max(p => p.X), top = c.Min(p => p.Y), bottom = c.Max(p => p.Y);
        return new()
        {
            Text = line.Text,
            Left = (c[0].X + c[3].X) / 2,
            Right = (c[1].X + c[2].X) / 2,
            Start = (c[0].Y, c[3].Y),
            End = (c[1].Y, c[2].Y),
            Height = Math.Max(1, (c[3].Y - c[0].Y + c[2].Y - c[1].Y) / 2),
            StartScore = line.StartScore,
            Area = new(imageId, Math.Clamp(left / picture.Width, 0, 1), Math.Clamp(top / picture.Height, 0, 1),
                Math.Clamp((right - left) / picture.Width, 0, 1), Math.Clamp((bottom - top) / picture.Height, 0, 1)) { Shape = picture.Width / picture.Height },
        };
    }

    /// <summary>Joins pieces that stand beside each other, such as a step number and its text.</summary>
    static List<Piece> JoinWords(List<Piece> pieces)
    {
        pieces = pieces.OrderBy(p => p.Left).ToList();
        for (var i = 0; i < pieces.Count; i++)
        {
            while (true)
            {
                var a = pieces[i];
                var next = pieces.Skip(i + 1).Where(b =>
                {
                    var height = Math.Max(a.Height, b.Height);
                    return b.Left - a.Right > -height && b.Left - a.Right < height * WordGap && Math.Abs(b.LeftMiddle - a.RightMiddle) < Math.Min(a.Height, b.Height) * .5;
                }).MinBy(b => b.Left);
                if (next is null) break;
                pieces.Remove(next);
                pieces[i] = new()
                {
                    Text = $"{a.Text} {next.Text}", Left = a.Left, Right = next.Right, Start = a.Start, End = next.End,
                    Height = Math.Max(a.Height, next.Height), StartScore = a.StartScore, Area = a.Area.Join(next.Area),
                };
            }
        }
        return pieces;
    }

    static List<List<Piece>> Group(List<Piece> lines)
    {
        List<List<Piece>> blocks = [];
        foreach (var line in lines.OrderBy(l => l.LeftMiddle))
        {
            var above = blocks.Where(b => Follows(b[^1], line)).MinBy(b => Math.Abs(line.Start.Top - b[^1].Start.Bottom));
            if (above is null) blocks.Add([line]);
            else above.Add(line);
        }
        return blocks;

        static bool Follows(Piece above, Piece line)
        {
            double small = Math.Min(above.Height, line.Height), large = Math.Max(above.Height, line.Height);
            var gap = line.Start.Top - above.Start.Bottom;
            return large < small * 1.7 && gap > -small * .8 && gap < small * LineGap
                && Math.Abs(line.Left - above.Left) < small * Indent && line.Left < above.Right && above.Left < line.Right;
        }
    }
}
