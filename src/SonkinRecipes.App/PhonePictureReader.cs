using System.Diagnostics;
using Microsoft.Extensions.Logging;
using SonkinRecipes.Core;
using SonkinRecipes.Reading;
using IPictureReader = SonkinRecipes.Core.IPictureReader;

namespace SonkinRecipes.App;

/// <summary>Reads pictures on the phone. The models are packed inside the app, and the reader needs them as files.</summary>
public sealed class PhonePictureReader(ILogger<PhonePictureReader> logger) : IPictureReader
{
    static readonly string[] Files =
        ["PP-OCRv6_det_tiny.onnx", "PP-OCRv6_rec_tiny.onnx", "PP-LCNet_x0_25_textline_ori.onnx", "ppocrv6_tiny_dict.txt"];

    // A folder for each version, so an update never reads with the old models.
    static readonly string Folder = Path.Combine(FileSystem.CacheDirectory, $"models-{AppInfo.VersionString}-{AppInfo.BuildString}");

    public async Task<List<SeenPicture>> Read(IReadOnlyList<byte[]> pictures, CancellationToken cancel)
    {
        var clock = Stopwatch.StartNew();
        await Unpack(cancel);
        // Away from the screen's thread, which would freeze for the seconds this takes.
        var seen = await Task.Run(() => new PictureReader(Folder).Read(pictures, cancel), cancel);
        logger.LogInformation("Read {Lines} lines in {Pictures} pictures on this phone in {Seconds:0.0} seconds.",
            seen.Sum(s => s.Lines.Count), pictures.Count, clock.Elapsed.TotalSeconds);
        return seen;
    }

    static async Task Unpack(CancellationToken cancel)
    {
        Directory.CreateDirectory(Folder);
        foreach (var name in Files)
        {
            var file = Path.Combine(Folder, name);
            if (File.Exists(file)) continue;
            await using (var packed = await FileSystem.OpenAppPackageFileAsync($"models/{name}"))
            await using (var copy = File.Create(file + ".part"))
                await packed.CopyToAsync(copy, cancel);
            File.Move(file + ".part", file, overwrite: true);
        }
    }
}
