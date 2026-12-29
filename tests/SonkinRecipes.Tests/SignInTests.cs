using System.Net;
using System.Net.Http.Json;
using SonkinRecipes.Core;

namespace SonkinRecipes.Tests;

public sealed class SignInTests : IDisposable
{
    readonly TestServer _server = new();

    public void Dispose() => _server.Dispose();

    static Task<Session?> SessionOf(HttpClient browser) => browser.GetFromJsonAsync<Session>("/api/session", RecipeJson.Options);

    [Fact]
    public async Task Setup_needs_the_code_and_works_once()
    {
        var browser = _server.Browser();
        Assert.True((await SessionOf(browser))!.SetupNeeded);

        var wrong = await browser.PostAsJsonAsync("/api/setup", new SetupRequest("guess", "Eve", TestServer.Password));
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        var weak = await browser.PostAsJsonAsync("/api/setup", new SetupRequest(TestServer.Code, "Sam", "short"));
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);

        var admin = await _server.Admin();
        Assert.Equal(new Session(false, new("Sam", true), null, true, SiteSettings.DefaultName), await SessionOf(admin));

        var again = await _server.Browser().PostAsJsonAsync("/api/setup", new SetupRequest(TestServer.Code, "Eve", TestServer.Password));
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
    }

    [Fact]
    public async Task Wrong_password_is_refused_and_signing_out_ends_the_session()
    {
        var admin = await _server.Admin();
        var wrong = await _server.Browser().PostAsJsonAsync("/api/auth/login", new LoginRequest("sam", "not the password"));
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);

        await admin.PostAsync("/api/auth/logout", null);
        Assert.Null((await SessionOf(admin))!.User);
    }

    [Fact]
    public async Task Password_guessing_is_slowed_down()
    {
        var browser = _server.Browser();
        HttpStatusCode last = default;
        for (var i = 0; i < 11; i++)
            last = (await browser.PostAsJsonAsync("/api/auth/login", new LoginRequest("sam", "guess"))).StatusCode;
        Assert.Equal(HttpStatusCode.TooManyRequests, last);
    }

    [Theory]
    [InlineData("GET", "/api/recipes")]
    [InlineData("GET", "/api/recipes/x")]
    [InlineData("DELETE", "/api/recipes/x")]
    [InlineData("GET", "/api/recipes/x/images/y")]
    [InlineData("GET", "/api/settings/sign-in")]
    public async Task Strangers_see_nothing(string method, string path)
    {
        var response = await _server.Browser().SendAsync(new(new(method), path));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_client_secret_is_kept_but_never_shown()
    {
        var admin = await _server.Admin();
        var settings = new SignInSettings { PublicUrl = "https://recipes.test/", Authority = "https://id.test/", ClientId = "abc", ClientSecret = "s3cret" };
        var saved = await admin.PutAsJsonAsync("/api/settings/sign-in", settings, RecipeJson.Options);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.DoesNotContain("s3cret", await saved.Content.ReadAsStringAsync());

        var shown = await admin.GetStringAsync("/api/settings/sign-in");
        Assert.DoesNotContain("s3cret", shown);
        Assert.Contains("\"hasClientSecret\":true", shown);

        // Pointing it at another provider must not send that provider the old secret.
        var moved = await admin.PutAsJsonAsync("/api/settings/sign-in", settings with { Authority = "https://other.test", ClientSecret = null }, RecipeJson.Options);
        Assert.False((await moved.Content.ReadFromJsonAsync<SignInSettings>(RecipeJson.Options))!.HasClientSecret);
    }

    [Fact]
    public async Task Passwords_cannot_be_turned_off_before_the_provider_has_been_tried()
    {
        var admin = await _server.Admin();
        var settings = new SignInSettings { PublicUrl = "https://recipes.test", Authority = "https://id.test", ClientId = "abc", PasswordSignIn = false };
        var response = await admin.PutAsJsonAsync("/api/settings/sign-in", settings, RecipeJson.Options);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Provider_accounts_follow_the_provider_id_and_group()
    {
        var first = await _server.WithUsers(u => u.SignInFromProvider("https://id.test", "1", "Kim", true, default));
        var renamed = await _server.WithUsers(u => u.SignInFromProvider("https://id.test", "1", "Kim B", false, default));
        var other = await _server.WithUsers(u => u.SignInFromProvider("https://evil.test", "1", "Kim B", null, default));
        Assert.True(first.IsAdmin);
        Assert.Equal((first.Id, "Kim B", false), (renamed.Id, renamed.Name, renamed.IsAdmin));
        Assert.NotEqual(first.Id, other.Id);
        Assert.False(other.IsAdmin);
    }

    [Theory]
    [InlineData("recipes.test", true)]
    [InlineData("192.168.1.5", false)]
    public async Task Cookies_are_https_only_at_a_public_https_address(string host, bool secure)
    {
        var admin = await _server.Admin();
        await admin.PutAsJsonAsync("/api/settings/sign-in", new SignInSettings { PublicUrl = "https://recipes.test" }, RecipeJson.Options);

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new LoginRequest("sam", TestServer.Password)) };
        request.Headers.Host = host;
        var response = await _server.Browser().SendAsync(request);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie);
        Assert.Equal(secure, cookie.Contains("; secure"));
    }
}
