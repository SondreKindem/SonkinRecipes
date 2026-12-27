namespace SonkinRecipes.Server.Data;

/// <summary>Image files, stored beside the database as images/{recipe id}/{image id}.{type}.</summary>
public sealed class ImageStore(DataFolder folder)
{
    public const int MaxBytes = 15 * 1024 * 1024;

    static readonly Dictionary<string, string> ContentTypes = new()
    {
        [".jpg"] = "image/jpeg", [".png"] = "image/png", [".webp"] = "image/webp", [".gif"] = "image/gif",
    };

    /// <summary>Goes by the first bytes of the file, never by what the sender claims it is.</summary>
    public static string? ExtensionOf(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return ".jpg";
        if (data.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return ".png";
        if (data.StartsWith("GIF8"u8)) return ".gif";
        if (data.Length > 12 && data.StartsWith("RIFF"u8) && data[8..].StartsWith("WEBP"u8)) return ".webp";
        return null;
    }

    /// <summary>Saves the image and returns its path relative to the image folder.</summary>
    public async Task<string> Save(string recipeId, string imageId, byte[] data, string extension, CancellationToken cancel)
    {
        var file = $"{recipeId}/{imageId}{extension}";
        var path = Path.Combine(folder.Images, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, data, cancel);
        return file;
    }

    public (string Path, string ContentType)? Find(string? file)
    {
        if (file is null || !ContentTypes.TryGetValue(Path.GetExtension(file), out var type)) return null;
        var path = Path.GetFullPath(Path.Combine(folder.Images, file));
        if (!path.StartsWith(folder.Images + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return null;
        return File.Exists(path) ? (path, type) : null;
    }

    public void Delete(string? file)
    {
        if (Find(file) is { } found) File.Delete(found.Path);
    }

    /// <summary>Only call this with an id that came from the database.</summary>
    public void DeleteAll(string recipeId)
    {
        var path = Path.Combine(folder.Images, recipeId);
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
    }
}
