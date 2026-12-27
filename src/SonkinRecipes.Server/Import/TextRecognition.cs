using RapidOcrNet;
using SkiaSharp;
using SonkinRecipes.Core;

namespace SonkinRecipes.Server.Import;

/// <summary>A line of text in a picture: its corners, clockwise from the top left, in the picture's own proportions.</summary>
public sealed record SeenLine(string Text, (double X, double Y)[] Corners, double StartScore);

public sealed record SeenPicture(string ImageId, double Width, double Height, List<SeenLine> Lines);

/// <summary>Reads the text in a picture with small models that run on any processor. Nothing leaves the server.</summary>
public static class TextRecognition
{
    const int LongestSide = 2400;

    // Letters in cookbooks are often narrow, and the model reads fractions and double letters better when they are wider.
    const float Widen = 1.3f;

    static readonly string Models = Path.Combine(AppContext.BaseDirectory, "Models");

    static readonly RapidOcrOptions Options = RapidOcrOptions.PPOCRv6 with { MaxSideLen = 4000 };

    /// <summary>Reads one picture at a time and lets go of the models afterwards, to stay small between imports.</summary>
    public static async Task<List<SeenPicture>> Read(IEnumerable<(string Id, string Path)> pictures, CancellationToken cancel)
    {
        using var settings = RapidOcr.GetDefaultSessionOptions();
        settings.EnableCpuMemArena = false;
        using var ocr = new RapidOcr();
        ocr.InitModels(RapidOcrModelSet.PPOCRv6Tiny with
        {
            DetModelPath = Path.Combine(Models, "PP-OCRv6_det_tiny.onnx"),
            RecModelPath = Path.Combine(Models, "PP-OCRv6_rec_tiny.onnx"),
            KeysPath = Path.Combine(Models, "ppocrv6_tiny_dict.txt"),
            ClsModelPath = Path.Combine(Models, "PP-LCNet_x0_25_textline_ori.onnx"),
        }, settings);

        List<SeenPicture> seen = [];
        foreach (var (id, path) in pictures)
        {
            using var picture = Pictures.Load(path, LongestSide, Widen);
            Pictures.Sharpen(picture);
            var result = await ocr.DetectAsync(picture, Options, cancellationToken: cancel);
            var lines = result.TextBlocks
                .Where(b => !string.IsNullOrWhiteSpace(b.Text))
                .Select(b => new SeenLine(b.Text.Trim(), b.BoxPoints.Select(p => ((double)p.X / Widen, (double)p.Y)).ToArray(),
                    b.CharScores is { Length: > 0 } scores ? scores.Take(4).Min() : 1))
                .ToList();
            seen.Add(new(id, picture.Width / Widen, picture.Height, lines));
        }
        return seen;
    }
}

public static class Pictures
{
    const string CannotOpen = "This picture could not be opened. Try a JPEG or PNG.";
    const long MaxPixels = 80_000_000;

    /// <summary>Opens a picture the right way up, no larger than asked for.</summary>
    public static SKBitmap Load(string path, int longestSide, float widen = 1)
    {
        using var file = SKData.Create(path);
        return Load(file, longestSide, widen);
    }

    public static SKBitmap Load(SKData file, int longestSide, float widen = 1)
    {
        using var codec = SKCodec.Create(file) ?? throw new ImportException(CannotOpen);
        // A tiny file can claim to be an enormous picture and use up all memory.
        if ((long)codec.Info.Width * codec.Info.Height > MaxPixels) throw new ImportException("This picture is too large to read.");
        using var stored = SKBitmap.Decode(codec) ?? throw new ImportException(CannotOpen);
        var turned = codec.EncodedOrigin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var (width, height) = turned ? (stored.Height, stored.Width) : (stored.Width, stored.Height);
        var scale = Math.Min(1f, (float)longestSide / Math.Max(width, height));

        var result = new SKBitmap(new SKImageInfo(Math.Max(1, (int)(width * scale * widen)), Math.Max(1, (int)(height * scale)), SKColorType.Rgba8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.White);
        canvas.Scale((float)result.Width / width, (float)result.Height / height);
        canvas.Concat(Upright(codec.EncodedOrigin, stored.Width, stored.Height));
        using var image = SKImage.FromBitmap(stored);
        canvas.DrawImage(image, 0, 0, Sampling(scale));
        return result;
    }

    /// <summary>Sharp for small changes in size, smooth for large ones.</summary>
    static SKSamplingOptions Sampling(float scale) =>
        scale > .45f ? new(SKCubicResampler.Mitchell) : new(SKFilterMode.Linear, SKMipmapMode.Linear);

    static SKMatrix Upright(SKEncodedOrigin origin, float w, float h) => origin switch
    {
        SKEncodedOrigin.TopRight => new(-1, 0, w, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new(-1, 0, w, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new(1, 0, 0, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new(0, -1, h, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new(0, -1, h, -1, 0, w, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new(0, 1, 0, -1, 0, w, 0, 0, 1),
        _ => SKMatrix.Identity,
    };

    /// <summary>A copy the right way up. Phones hide the place a photo was taken in the file, and the copy leaves that out.</summary>
    public static byte[] Jpeg(byte[] file, int longestSide)
    {
        using var data = SKData.CreateCopy(file);
        using var picture = Load(data, longestSide);
        using var copy = picture.Encode(SKEncodedImageFormat.Jpeg, 90);
        return copy.ToArray();
    }

    public static byte[] Jpeg(string path, int longestSide) => Jpeg(File.ReadAllBytes(path), longestSide);

    /// <summary>Whether this can be the photo of a dish, and not an icon or a tracking dot.</summary>
    public static bool IsPhoto(byte[] file)
    {
        using var data = SKData.CreateCopy(file);
        using var codec = SKCodec.Create(data);
        return codec is { Info: { Width: >= 200, Height: >= 150 } } && (long)codec.Info.Width * codec.Info.Height <= MaxPixels;
    }

    /// <summary>Turns the picture grey and stretches its contrast, which helps with coloured and shaded pages.</summary>
    public static void Sharpen(SKBitmap picture)
    {
        var pixels = picture.GetPixelSpan();
        Span<byte> data;
        unsafe
        {
            data = new Span<byte>((void*)picture.GetPixels(), pixels.Length);
        }
        var counts = new int[256];
        for (var i = 0; i < data.Length; i += 4)
        {
            var grey = (byte)((data[i] * 299 + data[i + 1] * 587 + data[i + 2] * 114) / 1000);
            data[i] = grey;
            counts[grey]++;
        }
        // The lightest and darkest 2% are glare and shadow.
        var edge = data.Length / 4 / 50;
        int low = 0, high = 255;
        for (var sum = 0; low < 255 && (sum += counts[low]) <= edge;) low++;
        for (var sum = 0; high > 0 && (sum += counts[high]) <= edge;) high--;
        var stretch = high > low ? 255.0 / (high - low) : 1;
        for (var i = 0; i < data.Length; i += 4)
            data[i] = data[i + 1] = data[i + 2] = (byte)Math.Clamp((data[i] - (high > low ? low : 0)) * stretch, 0, 255);
    }
}
