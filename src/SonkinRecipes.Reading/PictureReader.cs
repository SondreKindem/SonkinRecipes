using RapidOcrNet;
using SkiaSharp;
using SonkinRecipes.Core;

namespace SonkinRecipes.Reading;

/// <summary>
/// Reads the text in pictures with small models that run on any processor, in the server or in an app.
/// The browser has a version of its own in the Web project, with the same models and steps.
/// </summary>
/// <param name="models">The folder that holds the files from this project's Models folder.</param>
public sealed class PictureReader(string models) : IPictureReader
{
    const int LongestSide = 2400;

    // Letters in cookbooks are often narrow, and the model reads fractions and double letters better when they are wider.
    const float Widen = 1.3f;

    static readonly RapidOcrOptions Options = RapidOcrOptions.PPOCRv6 with { MaxSideLen = 4000 };

    /// <summary>Reads one picture at a time and lets go of the models afterwards, to stay small between imports.</summary>
    public async Task<List<SeenPicture>> Read(IReadOnlyList<byte[]> pictures, CancellationToken cancel)
    {
        using var settings = RapidOcr.GetDefaultSessionOptions();
        settings.EnableCpuMemArena = false;
        // Otherwise it ties its threads to processors that a container may not be allowed to use, and logs an error for each.
        settings.IntraOpNumThreads = Environment.ProcessorCount;
        using var ocr = new RapidOcr();
        ocr.InitModels(RapidOcrModelSet.PPOCRv6Tiny with
        {
            DetModelPath = Path.Combine(models, "PP-OCRv6_det_tiny.onnx"),
            RecModelPath = Path.Combine(models, "PP-OCRv6_rec_tiny.onnx"),
            KeysPath = Path.Combine(models, "ppocrv6_tiny_dict.txt"),
            ClsModelPath = Path.Combine(models, "PP-LCNet_x0_25_textline_ori.onnx"),
        }, settings);

        List<SeenPicture> seen = [];
        foreach (var file in pictures)
        {
            using var data = SKData.CreateCopy(file);
            using var picture = Pictures.Load(data, LongestSide, Widen);
            Pictures.Sharpen(picture);
            var result = await ocr.DetectAsync(picture, Options, cancellationToken: cancel);
            var lines = result.TextBlocks
                .Where(b => !string.IsNullOrWhiteSpace(b.Text))
                .Select(b => new SeenLine(b.Text.Trim(), b.BoxPoints.Select(p => new SeenPoint(p.X / Widen, p.Y)).ToArray(),
                    b.CharScores is { Length: > 0 } scores ? scores.Take(4).Min() : 1))
                .ToList();
            seen.Add(new(picture.Width / Widen, picture.Height, lines));
        }
        return seen;
    }
}
