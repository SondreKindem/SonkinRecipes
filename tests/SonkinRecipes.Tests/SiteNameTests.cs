using System.Net;
using System.Net.Http.Json;
using SonkinRecipes.Core;

namespace SonkinRecipes.Tests;

public sealed class SiteNameTests : IDisposable
{
    readonly TestServer _server = new();

    public void Dispose() => _server.Dispose();

    static async Task<string?> NameSeenBy(HttpClient browser) =>
        (await browser.GetFromJsonAsync<Session>("/api/session", RecipeJson.Options))!.SiteName;

    static Task<HttpResponseMessage> Rename(HttpClient browser, string? name) =>
        browser.PutAsJsonAsync("/api/settings/site", new SiteSettings(name), RecipeJson.Options);

    [Fact]
    public async Task An_admin_names_the_website_for_everyone()
    {
        var stranger = _server.Browser();
        Assert.Equal(SiteSettings.DefaultName, await NameSeenBy(stranger));

        var admin = await _server.Admin();
        Assert.Equal(HttpStatusCode.NoContent, (await Rename(admin, "  Mat & <b>kos</b> ")).StatusCode);
        Assert.Equal("Mat & <b>kos</b>", await NameSeenBy(stranger));
        Assert.Contains("<title>Mat &amp; &lt;b&gt;kos&lt;/b&gt;</title>", await stranger.GetStringAsync("/"));

        Assert.Equal(HttpStatusCode.NoContent, (await Rename(admin, " ")).StatusCode);
        Assert.Equal(SiteSettings.DefaultName, await NameSeenBy(stranger));
    }

    [Fact]
    public async Task A_name_that_is_too_long_or_from_a_stranger_is_refused()
    {
        var admin = await _server.Admin();
        Assert.Equal(HttpStatusCode.BadRequest, (await Rename(admin, new('a', SiteSettings.MaxNameLength + 1))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Rename(_server.Browser(), "Mine")).StatusCode);
        Assert.Equal(SiteSettings.DefaultName, await NameSeenBy(admin));
    }
}
