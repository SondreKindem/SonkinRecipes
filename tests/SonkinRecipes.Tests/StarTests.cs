using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using SonkinRecipes.Server.Auth;
using SonkinRecipes.UI;

namespace SonkinRecipes.Tests;

public sealed class StarTests : IDisposable
{
    readonly TestServer _server = new();

    public void Dispose() => _server.Dispose();

    async Task<RecipeApi> Person(string name)
    {
        var user = await _server.WithUsers(users => users.SignInFromProvider("https://id.example.com", name, name, null, default));
        await using var scope = _server.Services.CreateAsyncScope();
        var token = await scope.ServiceProvider.GetRequiredService<PhoneStore>().Add(user.Id, "Phone", true, default);
        var client = _server.Browser();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new(client);
    }

    static async Task<(string, bool)[]> Listed(RecipeApi api, string? search = null) =>
        (await api.List(search)).Select(r => (r.Title, r.Starred!.Value)).ToArray();

    [Fact]
    public async Task Starred_recipes_come_first_for_the_person_who_starred_them()
    {
        var (kari, ola) = (await Person("Kari"), await Person("Ola"));
        var (soup, fish, cake) = (await kari.Add(new() { Title = "Suppe" }), await kari.Add(new() { Title = "Fisk" }), await kari.Add(new() { Title = "Kake" }));
        await kari.Star(soup.Id);
        await kari.Star(soup.Id);
        Assert.Equal([("Suppe", true), ("Kake", false), ("Fisk", false)], await Listed(kari));
        Assert.Equal([("Kake", false), ("Fisk", false), ("Suppe", false)], await Listed(ola));
        Assert.True(await kari.IsStarred(soup.Id));
        Assert.False(await ola.IsStarred(soup.Id));

        // Among the starred ones the last changed is still first, and a star is not a change.
        await kari.Star(fish.Id);
        Assert.Equal([("Fisk", true), ("Suppe", true), ("Kake", false)], await Listed(kari));
        Assert.Equal([("Fisk", true), ("Suppe", true)], await Listed(kari, "s"));
        Assert.Equal(soup.UpdatedAt, (await kari.Get(soup.Id))!.UpdatedAt);

        await ola.Unstar(soup.Id);
        await kari.Unstar(fish.Id);
        await kari.Unstar(fish.Id);
        Assert.Equal([("Suppe", true), ("Kake", false), ("Fisk", false)], await Listed(kari));
    }

    [Fact]
    public async Task A_starred_recipe_can_be_changed_and_deleted()
    {
        var kari = await Person("Kari");
        var soup = await kari.Add(new() { Title = "Suppe" });
        await kari.Star(soup.Id);
        await kari.Update(soup with { Title = "Fiskesuppe" });
        Assert.Equal([("Fiskesuppe", true)], await Listed(kari));
        await kari.Delete(soup.Id);
        Assert.Empty(await Listed(kari));
        Assert.Null(await kari.IsStarred(soup.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await Assert.ThrowsAsync<ApiException>(() => kari.Star(soup.Id))).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _server.Browser().PutAsync($"/api/recipes/{soup.Id}/star", null)).StatusCode);
    }
}
