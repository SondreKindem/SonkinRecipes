using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SonkinRecipes.UI;

/// <param name="Sha256">What the file's contents add up to, when GitHub says so.</param>
/// <param name="Page">Where people can read what is new.</param>
public sealed record AppRelease(string Version, string Page, string File, long Size, string? Sha256);

/// <summary>Finds and downloads the Android app's releases on GitHub.</summary>
/// <param name="latest">The address that describes the latest release. GitHub leaves pre-releases out of it.</param>
public sealed class AppReleases(HttpClient http, string latest = AppReleases.Latest)
{
    public const string Latest = "https://api.github.com/repos/SondreKindem/SonkinRecipes/releases/latest";

    const string FileName = "sonkin-recipes.apk";

    /// <summary>Always leads to the file in the latest release.</summary>
    public const string LatestFile = $"https://github.com/SondreKindem/SonkinRecipes/releases/latest/download/{FileName}";

    /// <summary>How long GitHub may be silent before this gives up.</summary>
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    /// <summary>The latest release, or null when it is not newer than this version.</summary>
    public async Task<AppRelease?> FindNewer(string current, CancellationToken cancel = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Patience);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, latest);
            // GitHub turns away requests that do not say what they come from.
            request.Headers.Add("User-Agent", "SonkinRecipes");
            using var answer = await http.SendAsync(request, limit.Token);
            if (!answer.IsSuccessStatusCode) throw new ApiException($"GitHub could not say if there is an update (error {(int)answer.StatusCode}). Try again later.");
            var release = await answer.Content.ReadFromJsonAsync<Release>(limit.Token);
            if (release is null || !IsNewer(release.Tag, current)) return null;
            var file = release.Files.FirstOrDefault(f => f.Name == FileName) ?? throw new ApiException("The latest release has no file for Android.");
            return new(release.Tag.TrimStart('v'), release.Page, file.Address, file.Size, file.Digest?.StartsWith("sha256:") == true ? file.Digest["sha256:".Length..] : null);
        }
        catch (JsonException)
        {
            throw new ApiException("GitHub gave an answer this app does not understand.");
        }
        catch (Exception e) when (e is HttpRequestException or IOException || e is OperationCanceledException && !cancel.IsCancellationRequested)
        {
            throw new ApiException("Could not reach GitHub. Check the connection and try again.");
        }
    }

    /// <summary>Downloads the release into this file, unless it is there already. The file only gets its name once it is whole.</summary>
    public async Task Download(AppRelease release, string path, Action<long> downloaded, CancellationToken cancel = default)
    {
        if (File.Exists(path)) return;
        var part = path + ".part";
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Patience);
        try
        {
            using var answer = await http.GetAsync(release.File, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (!answer.IsSuccessStatusCode) throw new ApiException($"GitHub did not hand over the update (error {(int)answer.StatusCode}). Try again later.");
            using var sum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long size = 0;
            await using (var from = await answer.Content.ReadAsStreamAsync(limit.Token))
            await using (var to = File.Create(part))
            {
                var buffer = new byte[1 << 17];
                while (await from.ReadAsync(buffer, limit.Token) is var count and > 0)
                {
                    limit.CancelAfter(Patience);
                    sum.AppendData(buffer, 0, count);
                    await to.WriteAsync(buffer.AsMemory(0, count), limit.Token);
                    downloaded(size += count);
                }
            }
            if (size != release.Size || release.Sha256 is not null && !Convert.ToHexString(sum.GetHashAndReset()).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new ApiException("The update was damaged on the way. Try again.");
            File.Move(part, path, overwrite: true);
        }
        catch (Exception e) when (e is HttpRequestException or IOException || e is OperationCanceledException && !cancel.IsCancellationRequested)
        {
            throw new ApiException("The download stopped. Check the connection and that the phone has room, and try again.");
        }
        finally
        {
            File.Delete(part);
        }
    }

    /// <summary>Whether a release's tag, such as v1.2.3, comes after the version in use.</summary>
    public static bool IsNewer(string tag, string current)
    {
        var (offered, _) = Parse(tag);
        var (used, early) = Parse(current);
        // 1.2.3 comes after 1.2.3-rc.1.
        return offered is not null && used is not null && (offered > used || offered == used && early && !tag.Contains('-'));
    }

    static (Version? Number, bool Early) Parse(string version)
    {
        var parts = version.TrimStart('v').Split('-', 2);
        return (Version.TryParse(parts[0], out var number) ? number : null, parts.Length > 1);
    }

    sealed record Release(
        [property: JsonPropertyName("tag_name"), JsonRequired] string Tag,
        [property: JsonPropertyName("html_url"), JsonRequired] string Page,
        [property: JsonPropertyName("assets"), JsonRequired] List<ReleaseFile> Files);

    sealed record ReleaseFile(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("browser_download_url")] string Address,
        [property: JsonPropertyName("size")] long Size,
        [property: JsonPropertyName("digest")] string? Digest);
}
