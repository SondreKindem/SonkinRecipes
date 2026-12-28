using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using SonkinRecipes.Core;
using SonkinRecipes.Server.Import;

namespace SonkinRecipes.Tests;

public sealed class ImportApiTests : IDisposable
{
    readonly TestServer _server = new();
    readonly FakeWeb _web = new();
    readonly FakeModel _model = new();

    public void Dispose() => _server.Dispose();

    /// <summary>Stands in for the internet and for an AI service.</summary>
    sealed class FakeWeb : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Seen { get; } = [];
        public Func<HttpRequestMessage, HttpResponseMessage> Answer { get; set; } = _ => new(HttpStatusCode.NotFound);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancel);
            lock (Seen) Seen.Add((request, body));
            var answer = Answer(request);
            answer.RequestMessage = request;
            return answer;
        }
    }

    sealed class FakeModel : IModelRunner
    {
        public bool CanRun { get; set; } = true;
        public Func<string> Answer { get; set; } = () => "";
        public Task<string> Copy(string model, string vision, byte[] jpeg, CancellationToken cancel) => Task.FromResult(Answer());
    }

    /// <summary>Makes the server believe that the small model has been downloaded.</summary>
    void PlaceModel()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_server.DataPath, "models")).FullName;
        foreach (var file in new[] { BuiltInModel.All[0].Text, BuiltInModel.All[0].Vision }) File.WriteAllText(Path.Combine(folder, file.Name), "");
    }

    async Task<HttpClient> Admin()
    {
        var server = _server.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.AddSingleton(new PageFetcher(_web));
            s.AddSingleton(new AiReader(_web));
            s.AddSingleton<IModelRunner>(_model);
        }));
        var browser = server.CreateClient(new() { AllowAutoRedirect = false });
        (await browser.PostAsJsonAsync("/api/setup", new SetupRequest(TestServer.Code, "Sam", TestServer.Password))).EnsureSuccessStatusCode();
        return browser;
    }

    static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(RecipeJson.Options))!;
    }

    static async Task<ImportDraft> Finish(HttpClient browser, HttpResponseMessage started)
    {
        var draft = await Read<ImportDraft>(started);
        for (var i = 0; draft.State == ImportStates.Working && i < 600; i++)
        {
            await Task.Delay(50);
            draft = (await browser.GetFromJsonAsync<ImportDraft>($"/api/imports/{draft.Id}", RecipeJson.Options))!;
        }
        Assert.NotEqual(ImportStates.Working, draft.State);
        return draft;
    }

    static HttpResponseMessage Html(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, System.Text.Encoding.UTF8, "text/html") };

    static byte[] Page() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Pictures", "page.png"));

    static MultipartFormDataContent Upload(params byte[][] files)
    {
        var form = new MultipartFormDataContent();
        foreach (var file in files) form.Add(new ByteArrayContent(file), "pictures", "page.png");
        return form;
    }

    [Fact]
    public async Task A_link_becomes_a_draft_and_then_a_recipe()
    {
        var browser = await Admin();
        _web.Answer = r => r.RequestUri!.AbsolutePath.EndsWith(".jpg")
            ? new(HttpStatusCode.OK) { Content = new ByteArrayContent(Page()) } : Html(WebRecipeTests.Embedded);

        var draft = await Finish(browser, await browser.PostAsJsonAsync("/api/imports/link", new LinkImport("food.example/quiche")));
        Assert.Equal((ImportStates.Ready, "Taco & ost-quiche"), (draft.State, draft.Recipe.Title));
        Assert.Equal("https://food.example/quiche", draft.Recipe.Source!.Url);
        Assert.Empty((await browser.GetFromJsonAsync<List<RecipeSummary>>("/api/recipes", RecipeJson.Options))!);
        Assert.Single((await browser.GetFromJsonAsync<List<ImportSummary>>("/api/imports", RecipeJson.Options))!);
        // Nothing about this server or its people leaves with the request.
        Assert.All(_web.Seen, s => Assert.DoesNotContain("sonkin", s.Request.ToString(), StringComparison.OrdinalIgnoreCase));

        // Where it came from can be corrected, but the original is the server's own.
        var changed = draft.Recipe with { Title = "Fredagsquiche", Source = new() { Url = draft.Recipe.Source.Url, Name = "Our paper", Warnings = ["Check the milk."] } };
        var saved = await Read<Recipe>(await browser.PostAsJsonAsync($"/api/imports/{draft.Id}/save", changed, RecipeJson.Options));
        Assert.Equal((draft.Id, "Fredagsquiche", "https://food.example/quiche"), (saved.Id, saved.Title, saved.Source!.Url));
        Assert.Equal((SourceKinds.Website, "Our paper"), (saved.Source.Kind, saved.Source.Name));
        Assert.Equal(["Check the milk."], saved.Source.Warnings);
        Assert.NotNull(saved.Source.OriginalData);
        Assert.NotNull(saved.Source.ImportedAt);

        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync($"/api/recipes/{saved.Id}/images/{saved.Cover()!.Id}")).StatusCode);
        Assert.Empty((await browser.GetFromJsonAsync<List<ImportSummary>>("/api/imports", RecipeJson.Options))!);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.PostAsJsonAsync($"/api/imports/{draft.Id}/save", changed, RecipeJson.Options)).StatusCode);
    }

    [Fact]
    public async Task A_page_that_refuses_fails_with_a_reason_and_can_be_tried_again()
    {
        var browser = await Admin();
        _web.Answer = _ => new(HttpStatusCode.Forbidden);
        var draft = await Finish(browser, await browser.PostAsJsonAsync("/api/imports/link", new LinkImport("https://food.example/quiche")));
        Assert.Equal(ImportStates.Failed, draft.State);
        Assert.Contains("would not let us read it", draft.Error);

        _web.Answer = _ => Html(WebRecipeTests.Embedded);
        draft = await Finish(browser, await browser.PostAsync($"/api/imports/{draft.Id}/retry", null));
        Assert.Equal((ImportStates.Ready, null), (draft.State, draft.Error));
    }

    [Fact]
    public async Task A_page_that_refuses_can_be_copied_by_a_person()
    {
        var browser = await Admin();
        _web.Answer = _ => new(HttpStatusCode.Forbidden);
        var draft = await Finish(browser, await browser.PostAsJsonAsync("/api/imports/link", new LinkImport("https://food.example/curry")));
        async Task<ImportDraft> Paste(string? html, string? text) =>
            await Finish(browser, await browser.PostAsJsonAsync($"/api/imports/{draft.Id}/page", new CopiedPage(html, text), RecipeJson.Options));

        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsJsonAsync($"/api/imports/{draft.Id}/page", new CopiedPage(" ", null))).StatusCode);

        var empty = await Paste("<p>Hello</p>", "Hello");
        Assert.Equal((ImportStates.Failed, null), (empty.State, empty.Page));
        Assert.Contains("no recipe in what you pasted", empty.Error);

        var read = await Paste(WebRecipeTests.Blog, "The words");
        Assert.Equal((ImportStates.Ready, null, "Chicken Curry"), (read.State, read.Page, read.Recipe.Title));
        Assert.Equal((SourceKinds.Website, "https://food.example/curry"), (read.Recipe.Source!.Kind, read.Recipe.Source.Url));
        Assert.Equal(3, read.Recipe.Ingredients!.Single().Items.Count);
        // It is ready now, so there is nothing left to hand in.
        Assert.Equal(HttpStatusCode.NotFound, (await browser.PostAsJsonAsync($"/api/imports/{draft.Id}/page", new CopiedPage("<p>x</p>", null))).StatusCode);

        // Some clipboards only have the words.
        draft = await Finish(browser, await browser.PostAsJsonAsync("/api/imports/link", new LinkImport("https://food.example/soup")));
        var words = await Paste(null, "Soup\n\nIngredients\n1 l water\n2 carrots\n\nMethod\nBoil everything.");
        Assert.Equal((ImportStates.Ready, "https://food.example/soup"), (words.State, words.Recipe.Source!.Url));
        Assert.Equal(2, words.Recipe.Ingredients!.Single().Items.Count);
    }

    [Fact]
    public async Task A_page_from_the_bookmark_is_read_without_opening_it()
    {
        var browser = await Admin();
        var draft = await Finish(browser, await browser.PostAsJsonAsync("/api/imports/page", new CopiedPage(WebRecipeTests.Embedded, Url: "https://food.example/quiche"), RecipeJson.Options));
        Assert.Equal((ImportStates.Ready, "Taco & ost-quiche", "https://food.example/quiche"), (draft.State, draft.Recipe.Title, draft.Recipe.Source!.Url));
        Assert.DoesNotContain(_web.Seen, s => s.Request.RequestUri!.AbsolutePath == "/quiche");

        foreach (var wrong in new CopiedPage[] { new(WebRecipeTests.Embedded), new(WebRecipeTests.Embedded, Url: "javascript:alert(1)"), new(" ", Url: "https://food.example/") })
            Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsJsonAsync("/api/imports/page", wrong, RecipeJson.Options)).StatusCode);
    }

    [Fact]
    public async Task Addresses_inside_the_network_are_not_opened()
    {
        var browser = await _server.Admin();
        var draft = await Finish(browser, await browser.PostAsJsonAsync("/api/imports/link", new LinkImport("http://127.0.0.1:1/secret")));
        Assert.Contains("not on the public internet", draft.Error);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsJsonAsync("/api/imports/link", new LinkImport("file:///etc/passwd"))).StatusCode);
    }

    [Fact]
    public async Task Pasted_text_is_sorted_and_kept()
    {
        var browser = await Admin();
        var draft = await Finish(browser, await browser.PostAsJsonAsync("/api/imports/text", new TextImport("Waffles\n\n3 eggs\n4 dl milk\n\n1. Whisk.\n2. Fry.")));
        Assert.Equal("Waffles", draft.Recipe.Title);
        Assert.Equal(2, draft.Recipe.Ingredients![0].Items.Count);
        Assert.StartsWith("Waffles", draft.Recipe.Source!.OriginalText);
        Assert.Empty(_web.Seen);
    }

    [Fact]
    public async Task A_picture_is_read_without_leaving_the_server()
    {
        var browser = await Admin();
        var draft = await Finish(browser, await browser.PostAsync("/api/imports/pictures", Upload(Page())));

        Assert.Equal((ImportStates.Ready, "Havrepannekaker"), (draft.State, draft.Recipe.Title));
        Assert.Equal((25m, 3m), (draft.Recipe.TotalMinutes, draft.Recipe.Servings));
        Assert.Equal(["Røre", "Tilbehør"], draft.Recipe.Ingredients!.Select(g => g.Name));
        var lines = draft.Recipe.Ingredients!.SelectMany(g => g.Items).ToList();
        Assert.Equal([3m, 2.5m, 1m, 0.5m, 1m, null], lines.Select(l => l.Amount));
        Assert.Equal(3, draft.Recipe.Steps!.Single().Items.Count);
        Assert.Contains("tykner", draft.Recipe.Steps![0].Items[0].Text);
        // The page number is not part of the recipe.
        Assert.Null(draft.Recipe.Description);
        // Each line knows where it stands in the picture.
        Assert.Equal(6, draft.Checks.Count(c => c.Area is not null));
        Assert.All(draft.Checks, c => Assert.InRange(c.Area!.X, 0.04, 0.1));
        Assert.Empty(_web.Seen);

        var original = Assert.Single(draft.Recipe.Images!);
        Assert.Equal(ImageRoles.Original, original.Role);
        Assert.Equal("image/jpeg", (await browser.GetAsync($"/api/imports/{draft.Id}/images/{original.Id}")).Content.Headers.ContentType!.MediaType);

        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync($"/api/imports/{draft.Id}")).StatusCode);
        Assert.Empty(Directory.GetFiles(_server.DataPath, "*.jpg", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task With_reading_turned_off_a_picture_is_only_kept()
    {
        var browser = await Admin();
        (await browser.PutAsJsonAsync("/api/settings/reading", new ReadingSettings { Mode = ReadingModes.Off })).EnsureSuccessStatusCode();
        var draft = await Finish(browser, await browser.PostAsync("/api/imports/pictures", Upload(Page())));
        Assert.Equal((ImportStates.Ready, ""), (draft.State, draft.Recipe.Title));
        Assert.NotNull(draft.Notice);
        Assert.Single(draft.Recipe.Images!);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsJsonAsync($"/api/imports/{draft.Id}/save", draft.Recipe, RecipeJson.Options)).StatusCode);
    }

    static MultipartFormDataContent UploadWith(string seen)
    {
        var form = Upload(Page());
        form.Add(new StringContent(seen), "seen");
        return form;
    }

    static string Seen(params string[] lines) => JsonSerializer.Serialize(new List<SeenPicture>
    {
        new(1000, 1000, lines.Select((l, i) => new SeenLine(l,
            [new(100, 100 + i * 30), new(400, 100 + i * 30), new(400, 120 + i * 30), new(100, 120 + i * 30)], 1)).ToList()),
    }, RecipeJson.Options);

    [Theory]
    [InlineData(ReadingModes.Text)]
    [InlineData(ReadingModes.Off)]
    public async Task Text_that_a_device_has_read_is_used_as_it_is(string mode)
    {
        var browser = await Admin();
        (await browser.PutAsJsonAsync("/api/settings/reading", new ReadingSettings { Mode = mode })).EnsureSuccessStatusCode();
        var draft = await Finish(browser, await browser.PostAsync("/api/imports/pictures", UploadWith(Seen("5 epler", "2 dl sukker", "Wa ts kanel"))));
        Assert.Equal(["5 epler", "2 dl sukker", "Wa ts kanel"], draft.Recipe.Ingredients!.Single().Items.Select(i => i.Text));
        Assert.NotNull(draft.Checks.Single(c => c.Item == 2).Message);
        Assert.Equal(.1, draft.Checks[0].Area!.X, 3);
        Assert.Null(draft.Seen);
        Assert.Null(draft.Notice);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("[]")]
    [InlineData("[null]")]
    [InlineData("""[{"width":0,"height":10,"lines":[]}]""")]
    [InlineData("""[{"width":10,"height":10,"lines":[{"text":"1 egg","corners":[],"startScore":1}]}]""")]
    [InlineData("""[{"width":10,"height":10,"lines":[null]}]""")]
    public async Task The_server_reads_the_picture_when_the_text_from_a_device_is_no_good(string seen)
    {
        var browser = await Admin();
        var draft = await Finish(browser, await browser.PostAsync("/api/imports/pictures", UploadWith(seen)));
        Assert.Equal("Havrepannekaker", draft.Recipe.Title);
    }

    [Fact]
    public async Task Browsers_only_read_pictures_when_an_admin_says_so()
    {
        var browser = await Admin();
        Assert.False((await browser.GetFromJsonAsync<ReadingInfo>("/api/imports/reading", RecipeJson.Options))!.InBrowser);
        (await browser.PutAsJsonAsync("/api/settings/reading", new ReadingSettings { InBrowser = true })).EnsureSuccessStatusCode();
        Assert.True((await browser.GetFromJsonAsync<ReadingInfo>("/api/imports/reading", RecipeJson.Options))!.InBrowser);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/imports/models/PP-OCRv6_det_tiny.onnx")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/api/imports/models/..%2Fappsettings.json")).StatusCode);
    }

    [Fact]
    public async Task Files_that_are_not_pictures_are_refused()
    {
        var browser = await Admin();
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/api/imports/pictures", Upload("hello"u8.ToArray()))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/api/imports/pictures", Upload([0xFF, 0xD8, 0xFF, 1, 2, 3]))).StatusCode);
    }

    static HttpResponseMessage Chat(string content) => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = content } }) }),
    };

    [Fact]
    public async Task An_AI_model_is_checked_against_the_picture()
    {
        var browser = await Admin();
        (await browser.PutAsJsonAsync("/api/settings/reading", new ReadingSettings
        {
            Mode = ReadingModes.LocalAi, AiAddress = "http://ollama:11434/v1/", AiModel = "some-model", AiKey = "secret-key",
        })).EnsureSuccessStatusCode();
        _web.Answer = _ => Chat("""
            Here you go:
            ```json
            {"title": "Havrepannekaker", "servings": 3, "ingredients": [{"name": "RØRE", "lines": ["3 egg", "3 ½ dl havregryn", "2 kg gulrøtter", "½ ts salt", "1 boks kesam"]}], "steps": ["Stek."], "unsure": []}
            ```
            """);

        var draft = await Finish(browser, await browser.PostAsync("/api/imports/pictures", Upload(Page())));
        Assert.Equal(3.5m, draft.Recipe.Ingredients![0].Items[1].Amount);
        string? Message(int item) => draft.Checks.FirstOrDefault(c => c.Item == item)?.Message;
        Assert.Null(Message(0));
        Assert.Contains("more than one way", Message(1));
        Assert.Contains("not found in the picture", Message(2));

        var (request, body) = Assert.Single(_web.Seen);
        Assert.Equal("http://ollama:11434/v1/chat/completions", request.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer secret-key", request.Headers.Authorization!.ToString());
        Assert.Contains("data:image/jpeg;base64,", body);
    }

    [Fact]
    public async Task A_model_that_skips_the_ingredients_gets_help()
    {
        var browser = await Admin();
        (await browser.PutAsJsonAsync("/api/settings/reading", new ReadingSettings { Mode = ReadingModes.LocalAi, AiAddress = "http://ollama/v1", AiModel = "m" })).EnsureSuccessStatusCode();
        _web.Answer = _ => Chat("""{"title": "Havrepannekaker", "ingredients": [{"name": null, "lines": ["1 dl milk"]}], "steps": [{"name": null, "lines": ["1. Kjør alt glatt.", "2. Stek."]}]}""");
        var draft = await Finish(browser, await browser.PostAsync("/api/imports/pictures", Upload(Page())));
        Assert.Equal(6, draft.Recipe.Ingredients!.Sum(g => g.Items.Count));
        Assert.Equal("Kjør alt glatt.", draft.Recipe.Steps![0].Items[0].Text);
        Assert.Contains("skipped much", draft.Notice);
    }

    [Fact]
    public async Task When_the_AI_model_is_down_the_light_reader_steps_in()
    {
        var browser = await Admin();
        (await browser.PutAsJsonAsync("/api/settings/reading", new ReadingSettings { Mode = ReadingModes.LocalAi, AiAddress = "http://ollama/v1", AiModel = "m" })).EnsureSuccessStatusCode();
        _web.Answer = _ => new(HttpStatusCode.InternalServerError);
        var draft = await Finish(browser, await browser.PostAsync("/api/imports/pictures", Upload(Page())));
        Assert.Equal("Havrepannekaker", draft.Recipe.Title);
        Assert.Contains("light text recognition was used", draft.Notice);
    }

    [Fact]
    public async Task The_AI_key_is_never_shown_and_never_follows_to_another_address()
    {
        var browser = await Admin();
        var settings = new ReadingSettings { Mode = ReadingModes.HostedAi, AiAddress = "https://ai.example/v1", AiModel = "m", AiKey = "secret-key" };
        var shown = await Read<ReadingSettings>(await browser.PutAsJsonAsync("/api/settings/reading", settings));
        Assert.Equal((null, true), (shown.AiKey, shown.HasAiKey));
        Assert.DoesNotContain("secret-key", await browser.GetStringAsync("/api/settings/reading"));
        Assert.Equal(ReadingModes.HostedAi, (await browser.GetFromJsonAsync<ReadingInfo>("/api/imports/reading", RecipeJson.Options))!.Mode);

        _web.Answer = _ => Chat("250 g smør");
        Assert.True((await Read<AiTestResult>(await browser.PostAsJsonAsync("/api/settings/reading/test", settings with { AiKey = null }))).Works);
        Assert.NotNull(_web.Seen[^1].Request.Headers.Authorization);
        await browser.PostAsJsonAsync("/api/settings/reading/test", settings with { AiKey = null, AiAddress = "https://other.example/v1" });
        Assert.Null(_web.Seen[^1].Request.Headers.Authorization);
    }

    [Fact]
    public async Task The_built_in_model_copies_text_that_is_sorted_and_checked()
    {
        PlaceModel();
        var browser = await Admin();
        (await browser.PutAsJsonAsync("/api/settings/reading", new ReadingSettings { Mode = ReadingModes.BuiltInAi })).EnsureSuccessStatusCode();
        _model.Answer = () => """
            Tid: 25 minutter Porsjoner: 3

            # Havrepannekaker

            ## RØRE:

            - 3 egg
            - 3 ½ dl havregryn
            - 1-2 ts sukker
            - ½ ts salt

            ## TILBEHØR:

            - 1 boks kesam
            - friske bær

            1. Kjør egg, havregryn, sukker og salt glatt i en blender.

            2. Stek tynne pannekaker.
            """;
        var draft = await Finish(browser, await browser.PostAsync("/api/imports/pictures", Upload(Page())));
        Assert.Equal(("Havrepannekaker", 3m, 25m), (draft.Recipe.Title, draft.Recipe.Servings, draft.Recipe.TotalMinutes));
        Assert.Equal(["Røre", "Tilbehør"], draft.Recipe.Ingredients!.Select(g => g.Name));
        Assert.Equal(2, draft.Recipe.Steps![0].Items.Count);
        Assert.Contains("more than one way", draft.Checks.Single(c => c is { Group: 0, Item: 1 }).Message);
        Assert.NotNull(draft.Checks.Single(c => c is { Group: 0, Item: 1 }).Area);
        Assert.Null(draft.Notice);
        Assert.Empty(_web.Seen);

        _model.Answer = () => throw new ImportException("It stopped.");
        draft = await Finish(browser, await browser.PostAsync("/api/imports/pictures", Upload(Page())));
        Assert.Equal("Havrepannekaker", draft.Recipe.Title);
        Assert.Contains("light text recognition was used", draft.Notice);

        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync("/api/settings/reading/models/small")).StatusCode);
        draft = await Finish(browser, await browser.PostAsync("/api/imports/pictures", Upload(Page())));
        Assert.Contains("not been downloaded yet", draft.Notice);
    }

    [Fact]
    public async Task The_built_in_model_needs_its_program()
    {
        _model.CanRun = false;
        var browser = await Admin();
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PutAsJsonAsync("/api/settings/reading", new ReadingSettings { Mode = ReadingModes.BuiltInAi })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PutAsJsonAsync("/api/settings/reading", new ReadingSettings { Mode = ReadingModes.BuiltInAi, BuiltInModel = "../x" })).StatusCode);
        var list = await browser.GetFromJsonAsync<BuiltInModelList>("/api/settings/reading/models", RecipeJson.Options);
        Assert.False(list!.CanRun);
        Assert.All(list.Models, m => Assert.Equal(ModelStates.Absent, m.State));
    }

    [Fact]
    public async Task A_model_download_goes_on_where_it_stopped_and_is_checked()
    {
        byte[] text = [.. Enumerable.Range(0, 200_000).Select(i => (byte)(i * 7))], vision = [1, 2, 3];
        ModelFile File(string name, byte[] data) => new($"https://models.example/{name}", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(data)), data.Length);
        var model = new BuiltInModel("test", "Test", 1, File("text.gguf", text), File("vision.gguf", vision));
        using var models = new BuiltInModels(_server.Services.GetRequiredService<SonkinRecipes.Server.Data.DataFolder>(), _web,
            _server.Services.GetRequiredService<ReadingSettingsStore>(), Microsoft.Extensions.Logging.Abstractions.NullLogger<BuiltInModels>.Instance);

        async Task<BuiltInModelInfo> Download()
        {
            models.Get(model);
            for (var i = 0; models.Describe(model).State == ModelStates.Downloading && i < 200; i++) await Task.Delay(50);
            return models.Describe(model);
        }

        // Nothing but the exact file is accepted.
        _web.Answer = _ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[text.Length]) };
        var info = await Download();
        Assert.Equal(ModelStates.Absent, info.State);
        Assert.Contains("damaged", info.Error);

        _web.Answer = _ => throw new HttpRequestException("No route to host");
        info = await Download();
        Assert.Equal(ModelStates.Absent, info.State);
        Assert.Contains("could not connect", info.Error);

        Directory.CreateDirectory(Path.Combine(_server.DataPath, "models"));
        await System.IO.File.WriteAllBytesAsync(models.PathOf(model.Text) + ".part", text[..50_000]);
        _web.Answer = request =>
        {
            var data = request.RequestUri!.AbsolutePath.Contains("text") ? text : vision;
            return request.Headers.Range?.Ranges.Single().From is { } from
                ? new(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(data[(int)from..]) }
                : new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
        };
        info = await Download();
        Assert.Equal((ModelStates.Ready, null), (info.State, info.Error));
        Assert.Contains(_web.Seen, s => s.Request.Headers.Range?.ToString() == "bytes=50000-");
        Assert.Equal(text, await System.IO.File.ReadAllBytesAsync(models.PathOf(model.Text)));

        await models.Remove(model);
        Assert.Equal(ModelStates.Absent, models.Describe(model).State);
    }

    [Fact]
    public async Task Imports_need_a_signed_in_person()
    {
        var stranger = _server.Browser();
        foreach (var address in new[] { "/api/imports", "/api/imports/reading", "/api/settings/reading", "/api/settings/reading/models" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync(address)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.PostAsJsonAsync("/api/imports/link", new LinkImport("https://food.example"))).StatusCode);
    }

    [Fact]
    public async Task An_unfinished_import_is_picked_up_again_after_a_restart()
    {
        var browser = await Admin();
        var release = new TaskCompletionSource();
        _web.Answer = _ => { release.Task.Wait(); return new(HttpStatusCode.NotFound); };
        var started = await Read<ImportDraft>(await browser.PostAsJsonAsync("/api/imports/link", new LinkImport("https://food.example/quiche")));

        var again = await _server.Admin();
        // The second server has no fake internet, so the import ends, one way or the other.
        var draft = await Finish(again, await again.GetAsync($"/api/imports/{started.Id}"));
        Assert.Equal(ImportStates.Failed, draft.State);
        release.SetResult();
    }
}
