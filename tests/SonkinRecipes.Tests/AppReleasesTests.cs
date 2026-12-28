using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using SonkinRecipes.UI;

namespace SonkinRecipes.Tests;

public sealed class AppReleasesTests : IDisposable
{
    static readonly byte[] App = RandomNumberGenerator.GetBytes(300_000);

    readonly string _folder = Directory.CreateTempSubdirectory().FullName;

    string Target => Path.Combine(_folder, "app.apk");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("v0.5.0", "0.4.0", true)]
    [InlineData("v0.10.0", "0.9.0", true)]
    [InlineData("v0.4.0", "0.4.0", false)]
    [InlineData("v0.3.0", "0.4.0", false)]
    [InlineData("v0.5.0", "0.5.0-rc.1", true)]
    [InlineData("v0.5.0", "0.6.0-rc.1", false)]
    [InlineData("nightly", "0.4.0", false)]
    public void Only_a_higher_version_is_newer(string tag, string current, bool newer) =>
        Assert.Equal(newer, AppReleases.IsNewer(tag, current));

    [Fact]
    public async Task The_app_is_found_among_the_files_of_a_release()
    {
        var release = await Releases(Description()).FindNewer("0.4.0");
        Assert.Equal(new("0.5.0", "https://github.example/v0.5.0", "https://github.example/app.apk", App.Length, Convert.ToHexStringLower(SHA256.HashData(App))), release);
        Assert.Null(await Releases(Description()).FindNewer("0.5.0"));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "{}")]
    [InlineData(HttpStatusCode.OK, "{}")]
    [InlineData(HttpStatusCode.OK, "<html>")]
    public async Task An_answer_that_is_no_release_is_a_problem_and_not_the_latest_version(HttpStatusCode status, string body) =>
        await Assert.ThrowsAsync<ApiException>(() => Releases(body, status).FindNewer("0.4.0"));

    [Fact]
    public async Task A_whole_download_is_kept_and_not_fetched_again()
    {
        var releases = Releases(Description());
        var release = (await releases.FindNewer("0.4.0"))!;
        long last = 0;
        await releases.Download(release, Target, bytes => last = bytes);
        Assert.Equal(App, await File.ReadAllBytesAsync(Target));
        Assert.Equal(App.Length, last);
        await releases.Download(release with { File = "https://github.example/gone" }, Target, _ => { });
    }

    [Fact]
    public async Task A_damaged_or_stopped_download_leaves_nothing_behind()
    {
        var releases = Releases(Description());
        var release = (await releases.FindNewer("0.4.0"))!;
        await Assert.ThrowsAsync<ApiException>(() => releases.Download(release with { Sha256 = new('0', 64) }, Target, _ => { }));
        await Assert.ThrowsAsync<ApiException>(() => releases.Download(release with { Size = 1 }, Target, _ => { }));
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => releases.Download(release, Target, _ => stop.Cancel(), stop.Token));
        Assert.Empty(Directory.GetFiles(_folder));
    }

    static string Description() => JsonSerializer.Serialize(new
    {
        tag_name = "v0.5.0",
        html_url = "https://github.example/v0.5.0",
        assets = new[]
        {
            new { name = "server.tar.gz", browser_download_url = "https://github.example/server", size = 1, digest = (string?)null },
            new { name = "sonkin-recipes.apk", browser_download_url = "https://github.example/app.apk", size = App.Length, digest = (string?)$"sha256:{Convert.ToHexStringLower(SHA256.HashData(App))}" },
        },
    });

    static AppReleases Releases(string description, HttpStatusCode status = HttpStatusCode.OK) => new(new(new GitHub(description, status)));

    sealed class GitHub(string description, HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => Task.FromResult(request.RequestUri!.AbsoluteUri switch
        {
            AppReleases.Latest when request.Headers.UserAgent.Count > 0 => new HttpResponseMessage(status) { Content = new StringContent(description) },
            "https://github.example/app.apk" => new(HttpStatusCode.OK) { Content = new ByteArrayContent(App) },
            _ => new(HttpStatusCode.NotFound),
        });
    }
}
