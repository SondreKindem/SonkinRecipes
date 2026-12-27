using System.Buffers.Text;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using SonkinRecipes.Core;

namespace SonkinRecipes.Tests;

public sealed class PhoneTests : IDisposable
{
    const string Verifier = "a-secret-that-only-the-app-knows-1234567890";
    static readonly string Challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier)));

    readonly TestServer _server = new();

    public void Dispose() => _server.Dispose();

    static async Task<string> CodeFrom(HttpClient browser)
    {
        var answer = await browser.PostAsJsonAsync("/api/auth/phone/code", new PhoneRequest(Challenge, "Pixel"));
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return (await answer.Content.ReadFromJsonAsync<PhoneCode>(RecipeJson.Options))!.Code;
    }

    Task<HttpResponseMessage> Swap(string code, string verifier) =>
        _server.Browser().PostAsJsonAsync("/api/auth/phone/token", new PhoneSignIn(code, verifier));

    async Task<HttpClient> Phone(HttpClient browser)
    {
        var answer = await Swap(await CodeFrom(browser), Verifier);
        var app = _server.Browser();
        app.DefaultRequestHeaders.Authorization = new("Bearer", (await answer.Content.ReadFromJsonAsync<PhoneToken>(RecipeJson.Options))!.Token);
        return app;
    }

    static Task<List<ConnectedPhone>?> PhonesOf(HttpClient client) => client.GetFromJsonAsync<List<ConnectedPhone>>("/api/phones", RecipeJson.Options);

    [Fact]
    public async Task A_phone_works_like_the_person_who_let_it_in()
    {
        var admin = await _server.Admin();
        var phone = await Phone(admin);

        Assert.Equal(new SignedInUser("Sam", true), (await phone.GetFromJsonAsync<Session>("/api/session", RecipeJson.Options))!.User);
        Assert.Equal(HttpStatusCode.Created, (await phone.PostAsJsonAsync("/api/recipes", new { title = "Soup" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/api/settings/sign-in")).StatusCode);
        Assert.True(Assert.Single((await PhonesOf(phone))!).IsThisOne);
        Assert.False(Assert.Single((await PhonesOf(admin))!).IsThisOne);
    }

    [Fact]
    public async Task A_code_works_once_and_only_for_the_app_that_asked()
    {
        var admin = await _server.Admin();
        var stolen = await CodeFrom(admin);
        Assert.Equal(HttpStatusCode.BadRequest, (await Swap(stolen, "someone-elses-guess")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Swap(stolen, Verifier)).StatusCode);

        var code = await CodeFrom(admin);
        Assert.Equal(HttpStatusCode.OK, (await Swap(code, Verifier)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Swap(code, Verifier)).StatusCode);
    }

    [Fact]
    public async Task Only_someone_signed_in_can_let_a_phone_in()
    {
        var answer = await _server.Browser().PostAsJsonAsync("/api/auth/phone/code", new PhoneRequest(Challenge, "Pixel"));
        Assert.Equal(HttpStatusCode.Unauthorized, answer.StatusCode);
        var bad = await (await _server.Admin()).PostAsJsonAsync("/api/auth/phone/code", new PhoneRequest("short", "Pixel"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Signing_a_phone_out_ends_its_access_at_once()
    {
        var admin = await _server.Admin();
        var (lost, kept) = (await Phone(admin), await Phone(admin));
        var id = (await PhonesOf(lost))!.Single(p => p.IsThisOne).Id;
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/phones/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await lost.GetAsync("/api/recipes")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await kept.GetAsync("/api/recipes")).StatusCode);

        await kept.PostAsync("/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await kept.GetAsync("/api/recipes")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/recipes")).StatusCode);
    }

    [Fact]
    public async Task People_only_see_and_remove_their_own_phones()
    {
        var phone = await Phone(await _server.Admin());
        var id = (await PhonesOf(phone))![0].Id;
        var other = await _server.WithUsers(u => u.SignInFromProvider("https://id.test", "1", "Kim", false, default));
        await using var scope = _server.Services.CreateAsyncScope();
        var phones = scope.ServiceProvider.GetRequiredService<SonkinRecipes.Server.Auth.PhoneStore>();
        Assert.Empty(await phones.List(other.Id, default));
        Assert.False(await phones.Remove(other.Id, id, default));
    }

    [Fact]
    public async Task The_page_behind_the_code_opens_the_app_with_this_address()
    {
        var page = await _server.Browser().GetStringAsync("/open-app");
        Assert.Contains("sonkinrecipes://connect?server=http%3A%2F%2Flocalhost", page);
        var code = await (await _server.Admin()).GetAsync("/api/phones/connect.svg");
        Assert.Equal("image/svg+xml", code.Content.Headers.ContentType!.MediaType);
    }

    [Theory]
    [InlineData("https://a.no/kake", "https://a.no/kake")]
    [InlineData("Kake - Matblogg\nhttps://a.no/kake?x=1", "https://a.no/kake?x=1")]
    [InlineData("Look (https://a.no/kake).", "https://a.no/kake")]
    [InlineData("2 egg\n1 dl melk", null)]
    [InlineData(null, null)]
    public void Finds_the_shared_link(string? text, string? link) => Assert.Equal(link, SharedText.LinkIn(text));

    [Fact]
    public void A_long_text_is_read_itself() => Assert.Null(SharedText.LinkIn("https://a.no " + new string('x', 400)));
}
