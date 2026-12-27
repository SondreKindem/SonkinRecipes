using System.Net;
using System.Net.Http.Json;
using System.Text;
using SonkinRecipes.Core;

namespace SonkinRecipes.Tests;

public sealed class RecipeApiTests : IAsyncLifetime
{
    static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    readonly TestServer _server = new();
    HttpClient _browser = null!;

    public async Task InitializeAsync() => _browser = await _server.Admin();
    public Task DisposeAsync()
    {
        _server.Dispose();
        return Task.CompletedTask;
    }

    async Task<Recipe> Add(Recipe recipe)
    {
        var response = await _browser.PostAsJsonAsync("/api/recipes", recipe, RecipeJson.Options);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await Read(response);
    }

    Task<HttpResponseMessage> Put(Recipe recipe) => _browser.PutAsJsonAsync($"/api/recipes/{recipe.Id}", recipe, RecipeJson.Options);

    static async Task<Recipe> Read(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Recipe>(RecipeJson.Options))!;
    }

    async Task<List<string>> Find(string query) =>
        (await _browser.GetFromJsonAsync<List<RecipeSummary>>($"/api/recipes?{query}", RecipeJson.Options))!.Select(r => r.Title).ToList();

    [Fact]
    public async Task Keeps_unknown_extra_data_and_every_field()
    {
        const string json = """
            {"title":"Rømmegrøt","description":"Rør.","servings":4,"tags":["Middag","middag",""],
             "ingredients":[{"items":[{"text":"3 dl rømme","amount":3,"unit":"dl","item":"rømme"},{"text":""}]}],
             "source":{"kind":"website","url":"https://example.com/r","originalData":{"@type":"Recipe","n":[1,2]}},
             "extra":{"mine":{"a":[true,null]}}}
            """;
        var response = await _browser.PostAsync("/api/recipes", new StringContent(json, Encoding.UTF8, "application/json"));
        var id = (await Read(response)).Id;
        var stored = await _browser.GetStringAsync($"/api/recipes/{id}");
        Assert.Contains("\"extra\":{\"mine\":{\"a\":[true,null]}}", stored);
        Assert.Contains("\"originalData\":{\"@type\":\"Recipe\",\"n\":[1,2]}", stored);
        Assert.Contains("\"tags\":[\"Middag\"]", stored);
        Assert.DoesNotContain("\"text\":\"\"", stored);
        Assert.DoesNotContain("prepMinutes", stored);
    }

    [Theory]
    [InlineData("""{"title":"  "}""")]
    [InlineData("""{"title":"x","servings":0}""")]
    [InlineData("""{"title":"x","source":{"kind":"website","url":"javascript:alert(1)"}}""")]
    [InlineData("""{"title":"x","ingredients":[{"items":[{"text":"2-1 g","amount":2,"amountMax":1}]}]}""")]
    [InlineData("""{"title":"x","steps":[{"items":[{"text":"a","imageIds":["nope"]}]}]}""")]
    [InlineData("""{"title":null}""")]
    [InlineData("""not json""")]
    public async Task Refuses_what_breaks_the_format(string json)
    {
        var response = await _browser.PostAsync("/api/recipes", new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Null_lists_count_as_empty()
    {
        var response = await _browser.PostAsync("/api/recipes", new StringContent(
            """{"title":"x","ingredients":[null,{"items":null}],"steps":[{"items":[null]}],"images":[null]}""", Encoding.UTF8, "application/json"));
        Assert.False((await Read(response)).HasStructure());
    }

    [Fact]
    public async Task Search_covers_ingredients_and_ignores_case_in_norwegian_letters()
    {
        await Add(new() { Title = "Ørret i ovn", Tags = ["Middag"] });
        await Add(new() { Title = "Vafler", Tags = ["Baking"], Ingredients = [new() { Items = [new() { Text = "2 ts kardemomme" }] }] });
        Assert.Equal(["Ørret i ovn"], await Find("q=ørret"));
        Assert.Equal(["Vafler"], await Find("q=KARDEMOMME vaf"));
        Assert.Equal(["Vafler"], await Find("tag=baking"));
        Assert.Empty(await Find("q=%25"));
        Assert.Equal(["Vafler", "Ørret i ovn"], await Find(""));
    }

    [Fact]
    public async Task An_edit_based_on_an_old_version_does_not_overwrite_a_newer_one()
    {
        var mine = await Add(new() { Title = "Dal" });
        var theirs = await Read(await Put(mine with { Title = "Red dal" }));
        Assert.Equal(HttpStatusCode.Conflict, (await Put(mine with { Title = "Yellow dal" })).StatusCode);
        Assert.Equal("Red dal", (await _browser.GetFromJsonAsync<Recipe>($"/api/recipes/{mine.Id}", RecipeJson.Options))!.Title);
        // Without a version, the person has chosen to overwrite.
        var forced = await Read(await Put(mine with { Title = "Yellow dal", UpdatedAt = null }));
        Assert.Equal((mine.CreatedAt, true), (forced.CreatedAt, forced.UpdatedAt > theirs.UpdatedAt));
    }

    [Fact]
    public async Task Pictures_are_stored_served_and_removed_with_the_recipe()
    {
        var recipe = await Add(new() { Title = "Soup", Images = [new() { Id = "x", File = "../../secret.png" }] });
        Assert.Null(recipe.Images);

        var withImage = await Read(await _browser.PostAsync($"/api/recipes/{recipe.Id}/images", new ByteArrayContent(Png)));
        var image = Assert.Single(withImage.Images!);
        var file = await _browser.GetAsync($"/api/recipes/{recipe.Id}/images/{image.Id}");
        Assert.Equal("image/png", file.Content.Headers.ContentType!.MediaType);
        Assert.Equal(Png, await file.Content.ReadAsByteArrayAsync());

        // An edit cannot point a picture at another file.
        var edited = await Read(await Put(withImage with { Images = [image with { File = "../recipes.db" }] }));
        Assert.Equal(image.File, edited.Images![0].File);

        var folder = Path.Combine(_server.DataPath, "images", recipe.Id);
        Assert.Single(Directory.GetFiles(folder));
        var removed = await Read(await _browser.DeleteAsync($"/api/recipes/{recipe.Id}/images/{image.Id}"));
        Assert.Null(removed.Images);
        Assert.Empty(Directory.GetFiles(folder));

        await _browser.DeleteAsync($"/api/recipes/{recipe.Id}");
        Assert.False(Directory.Exists(folder));
        Assert.Equal(HttpStatusCode.NotFound, (await _browser.GetAsync($"/api/recipes/{recipe.Id}")).StatusCode);
    }

    [Fact]
    public async Task Only_real_pictures_are_accepted()
    {
        var recipe = await Add(new() { Title = "Soup" });
        var html = new ByteArrayContent("<html><script>"u8.ToArray());
        html.Headers.ContentType = new("image/png");
        Assert.Equal(HttpStatusCode.BadRequest, (await _browser.PostAsync($"/api/recipes/{recipe.Id}/images", html)).StatusCode);
    }
}
