namespace SonkinRecipes.Core;

public readonly record struct SeenPoint(double X, double Y);

/// <summary>A line of text in a picture. Its corners go clockwise from the top left.</summary>
/// <param name="StartScore">How sure the reader is of the first characters, from 0 to 1.</param>
public sealed record SeenLine(string Text, SeenPoint[] Corners, double StartScore);

/// <summary>What was read in one picture. Corners use the same unit as the width and height.</summary>
public sealed record SeenPicture(double Width, double Height, List<SeenLine> Lines)
{
    const int MaxLines = 1000, MaxLineLength = 500;

    /// <summary>Whether this can be used as it is. It may come from a device that nobody has checked.</summary>
    public bool IsUsable() => Good(Width) && Good(Height) && Width > 0 && Height > 0 && Lines is { Count: <= MaxLines }
        && Lines.All(l => l is { Text.Length: > 0 and <= MaxLineLength, Corners.Length: 4 } && Good(l.StartScore) && l.Corners.All(c => Good(c.X) && Good(c.Y)));

    static bool Good(double value) => double.IsFinite(value) && Math.Abs(value) < 100_000;
}

/// <summary>
/// Reads the text in pictures without sending them anywhere. The server has one, and so can an app, which then
/// hands in the text along with the pictures.
/// </summary>
public interface IPictureReader
{
    /// <summary>In a browser the reader has to be downloaded first, so there an admin decides whether it is used.</summary>
    bool IsBrowser => false;

    /// <param name="pictures">JPEG, PNG, WebP or GIF files.</param>
    Task<List<SeenPicture>> Read(IReadOnlyList<byte[]> pictures, CancellationToken cancel);
}
