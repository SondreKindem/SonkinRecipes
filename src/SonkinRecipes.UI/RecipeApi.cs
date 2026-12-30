using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SonkinRecipes.Core;

namespace SonkinRecipes.UI;

/// <summary>A call that failed, with a message that can be shown to the person as it is.</summary>
public sealed class ApiException(string message, HttpStatusCode? status = null) : Exception(message)
{
    public HttpStatusCode? Status { get; } = status;
}

public sealed class RecipeApi(HttpClient http)
{
    /// <summary>Raised when the server no longer knows who is signed in.</summary>
    public event Action? SignedOut;

    public string Server => http.BaseAddress!.ToString().TrimEnd('/');

    public Task<Session> GetSession() => Read<Session>(HttpMethod.Get, "api/session");
    public Task Setup(SetupRequest request) => Send(HttpMethod.Post, "api/setup", Json(request));
    public Task Login(LoginRequest request) => Send(HttpMethod.Post, "api/auth/login", Json(request));
    public Task Logout() => Send(HttpMethod.Post, "api/auth/logout");

    public async Task<string> GetPhoneCode(PhoneRequest request) => (await Read<PhoneCode>(HttpMethod.Post, "api/auth/phone/code", Json(request))).Code;
    public async Task<string> GetPhoneToken(PhoneSignIn request) => (await Read<PhoneToken>(HttpMethod.Post, "api/auth/phone/token", Json(request))).Token;
    public Task<List<ConnectedPhone>> ListPhones() => Read<List<ConnectedPhone>>(HttpMethod.Get, "api/phones");
    public Task RemovePhone(string id) => Send(HttpMethod.Delete, $"api/phones/{Uri.EscapeDataString(id)}");

    public Task<List<RecipeSummary>> List(string? search = null) =>
        Read<List<RecipeSummary>>(HttpMethod.Get, $"api/recipes?q={Uri.EscapeDataString(search ?? "")}");

    /// <summary>The recipes with these ids, by id. A recipe that was deleted is not among them.</summary>
    public async Task<Dictionary<string, RecipeSummary>> ListByIds(IEnumerable<string?> ids)
    {
        var query = string.Join('&', ids.OfType<string>().Distinct().Select(id => $"id={Uri.EscapeDataString(id)}"));
        return query == "" ? [] : (await Read<List<RecipeSummary>>(HttpMethod.Get, $"api/recipes?{query}")).ToDictionary(r => r.Id);
    }

    /// <summary>Returns null when there is no such recipe.</summary>
    public Task<Recipe?> Get(string id) => ReadIfThere<Recipe>(RecipePath(id));

    public Task<Recipe> Add(Recipe recipe) => Read<Recipe>(HttpMethod.Post, "api/recipes", Json(recipe));
    public Task<Recipe> Update(Recipe recipe) => Read<Recipe>(HttpMethod.Put, RecipePath(recipe.Id), Json(recipe));
    public Task Delete(string id) => Send(HttpMethod.Delete, RecipePath(id));

    /// <summary>Whether this person has starred the recipe. Null when the server is too old to know about stars, or the recipe is gone.</summary>
    public async Task<bool?> IsStarred(string id) => (await ListByIds([id])).GetValueOrDefault(id)?.Starred;
    public Task Star(string id) => Send(HttpMethod.Put, $"{RecipePath(id)}/star");
    public Task Unstar(string id) => Send(HttpMethod.Delete, $"{RecipePath(id)}/star");

    public Task<Recipe> AddImage(string recipeId, byte[] image) =>
        Read<Recipe>(HttpMethod.Post, $"{RecipePath(recipeId)}/images", new ByteArrayContent(image));

    public Task<Recipe> DeleteImage(string recipeId, string imageId) =>
        Read<Recipe>(HttpMethod.Delete, $"{RecipePath(recipeId)}/images/{Uri.EscapeDataString(imageId)}");

    /// <summary>Pictures have addresses inside the page's own site. In the Android app that is not the server, and the app fetches them.</summary>
    public string ImageUrl(string recipeId, string imageId) => $"{RecipePath(recipeId)}/images/{Uri.EscapeDataString(imageId)}";

    public Task<List<MenuSummary>> ListMenus() => Read<List<MenuSummary>>(HttpMethod.Get, "api/menus");

    /// <summary>Returns null when there is no such menu.</summary>
    public Task<Menu?> GetMenu(string id) => ReadIfThere<Menu>(MenuPath(id));
    public Task<Menu> AddMenu(Menu menu) => Read<Menu>(HttpMethod.Post, "api/menus", Json(menu));
    public Task<Menu> UpdateMenu(Menu menu) => Read<Menu>(HttpMethod.Put, MenuPath(menu.Id), Json(menu));
    public Task DeleteMenu(string id) => Send(HttpMethod.Delete, MenuPath(id));

    /// <summary>Returns null when the server is too old to know about sharing.</summary>
    public Task<WeekSharing?> GetWeekSharing() => ReadIfThere<WeekSharing>("api/week-sharing");
    public Task ShareWeeks(string personId) => Send(HttpMethod.Put, $"api/week-sharing/people/{Uri.EscapeDataString(personId)}");
    public Task StopSharingWeeks(string personId) => Send(HttpMethod.Delete, $"api/week-sharing/people/{Uri.EscapeDataString(personId)}");
    public Task LeaveWeeks(string ownerId) => Send(HttpMethod.Delete, $"api/week-sharing/owners/{Uri.EscapeDataString(ownerId)}");

    /// <param name="owner">The id of someone who has added this person to their weeks. Null for the person's own.</param>
    public Task<WeekPlan> GetWeek(DateOnly start, string? owner = null) => Week(HttpMethod.Get, start, owner);

    /// <summary>
    /// Makes one change to a week and returns the week as it is afterwards. The change is made to the newest version,
    /// and once more if someone else saved in between, so it must not depend on what was on the screen.
    /// </summary>
    public async Task<WeekPlan> ChangeWeek(DateOnly start, Action<List<PlannedMeal>> change, string? owner = null)
    {
        for (var attempt = 1; ; attempt++)
        {
            var week = await GetWeek(start, owner);
            change(week.Entries ??= []);
            try
            {
                return await Week(HttpMethod.Put, start, owner, Json(week));
            }
            catch (ApiException e) when (e.Status == HttpStatusCode.Conflict && attempt < 4)
            {
            }
        }
    }

    async Task<WeekPlan> Week(HttpMethod method, DateOnly start, string? owner, HttpContent? content = null)
    {
        try
        {
            return await Read<WeekPlan>(method, $"api/weeks/{start:O}" + (owner is null ? "" : $"?of={Uri.EscapeDataString(owner)}"), content);
        }
        catch (ApiException e) when (e.Status == HttpStatusCode.NotFound && owner is not null)
        {
            throw new ApiException("These weeks are no longer shared with you.", e.Status);
        }
    }

    /// <summary>Returns null when the server is too old to have shopping lists, or the owner no longer shares theirs.</summary>
    /// <param name="owner">The id of someone who has added this person to their weeks. Null for the person's own list.</param>
    public Task<ShoppingList?> GetShoppingList(string? owner = null) => ReadIfThere<ShoppingList>(ShoppingPath("", owner));

    // Each of these gives back the whole list as it is afterwards.
    public Task<ShoppingList> AddToShoppingList(List<ShoppingItem> items, string? owner = null) =>
        Read<ShoppingList>(HttpMethod.Post, ShoppingPath("/items", owner), Json(items));
    public Task<ShoppingList> TickShopping(List<string> ids, bool done, string? owner = null) =>
        Read<ShoppingList>(HttpMethod.Post, ShoppingPath("/tick", owner), Json(new ShoppingTick(ids, done)));
    public Task<ShoppingList> RemoveFromShoppingList(List<string> ids, string? owner = null) =>
        Read<ShoppingList>(HttpMethod.Post, ShoppingPath("/remove", owner), Json(new ShoppingRemoval(ids)));

    static string ShoppingPath(string what, string? owner) => $"api/shopping{what}" + (owner is null ? "" : $"?of={Uri.EscapeDataString(owner)}");

    public Task SaveSiteSettings(SiteSettings settings) => Send(HttpMethod.Put, "api/settings/site", Json(settings));

    public Task<SignInSettings> GetSignInSettings() => Read<SignInSettings>(HttpMethod.Get, "api/settings/sign-in");
    public Task<SignInSettings> SaveSignInSettings(SignInSettings settings) =>
        Read<SignInSettings>(HttpMethod.Put, "api/settings/sign-in", Json(settings));

    public Task<List<ImportSummary>> ListImports() => Read<List<ImportSummary>>(HttpMethod.Get, "api/imports");
    public Task<ReadingInfo> GetReadingInfo() => Read<ReadingInfo>(HttpMethod.Get, "api/imports/reading");
    public Task<ImportDraft> ImportLink(string url) => Read<ImportDraft>(HttpMethod.Post, "api/imports/link", Json(new LinkImport(url)));
    public Task<ImportDraft> ImportText(string text) => Read<ImportDraft>(HttpMethod.Post, "api/imports/text", Json(new TextImport(text)));

    public Task<ImportDraft> ImportPictures(IEnumerable<byte[]> pictures, List<SeenPicture>? seen)
    {
        var form = new MultipartFormDataContent();
        foreach (var picture in pictures) form.Add(new ByteArrayContent(picture), "pictures", "picture.jpg");
        if (seen is not null) form.Add(new StringContent(JsonSerializer.Serialize(seen, RecipeJson.Options)), "seen");
        return Read<ImportDraft>(HttpMethod.Post, "api/imports/pictures", form);
    }

    /// <summary>Returns null when it has been saved or thrown away.</summary>
    public Task<ImportDraft?> GetImport(string id) => ReadIfThere<ImportDraft>(ImportPath(id));

    public Task<ImportDraft> RetryImport(string id) => Read<ImportDraft>(HttpMethod.Post, $"{ImportPath(id)}/retry");
    public Task<ImportDraft> ImportPage(CopiedPage page) => Read<ImportDraft>(HttpMethod.Post, "api/imports/page", Json(page));
    public Task<ImportDraft> ImportCopiedPage(string id, CopiedPage page) => Read<ImportDraft>(HttpMethod.Post, $"{ImportPath(id)}/page", Json(page));
    public Task<Recipe> SaveImport(string id, Recipe recipe) => Read<Recipe>(HttpMethod.Post, $"{ImportPath(id)}/save", Json(recipe));
    public Task DeleteImport(string id) => Send(HttpMethod.Delete, ImportPath(id));

    public string ImportImageUrl(string importId, string imageId) => $"{ImportPath(importId)}/images/{Uri.EscapeDataString(imageId)}";

    public Task<ReadingSettings> GetReadingSettings() => Read<ReadingSettings>(HttpMethod.Get, "api/settings/reading");
    public Task<ReadingSettings> SaveReadingSettings(ReadingSettings settings) => Read<ReadingSettings>(HttpMethod.Put, "api/settings/reading", Json(settings));
    public Task<AiTestResult> TestReadingSettings(ReadingSettings settings) => Read<AiTestResult>(HttpMethod.Post, "api/settings/reading/test", Json(settings));

    public Task<BuiltInModelList> GetBuiltInModels() => Read<BuiltInModelList>(HttpMethod.Get, "api/settings/reading/models");
    public Task RemoveBuiltInModel(string id) => Send(HttpMethod.Delete, $"api/settings/reading/models/{Uri.EscapeDataString(id)}");

    static string MenuPath(string id) => $"api/menus/{Uri.EscapeDataString(id)}";

    static string ImportPath(string id) => $"api/imports/{Uri.EscapeDataString(id)}";

    static string RecipePath(string id) => $"api/recipes/{Uri.EscapeDataString(id)}";

    static JsonContent Json<T>(T value) => JsonContent.Create(value, options: RecipeJson.Options);

    async Task<T?> ReadIfThere<T>(string path) where T : class
    {
        try
        {
            return await Read<T>(HttpMethod.Get, path);
        }
        catch (ApiException e) when (e.Status == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    async Task<T> Read<T>(HttpMethod method, string path, HttpContent? content = null)
    {
        using var response = await Send(method, path, content);
        try
        {
            return (await response.Content.ReadFromJsonAsync<T>(RecipeJson.Options))!;
        }
        catch (JsonException)
        {
            throw new ApiException("The server gave an answer this app does not understand.");
        }
    }

    async Task<HttpResponseMessage> Send(HttpMethod method, string path, HttpContent? content = null)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(new HttpRequestMessage(method, path) { Content = content });
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new ApiException("Could not reach the server. Check the connection and try again.");
        }
        if (response.IsSuccessStatusCode) return response;

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.Unauthorized) SignedOut?.Invoke();
            throw new ApiException(await MessageIn(response), response.StatusCode);
        }
    }

    static async Task<string> MessageIn(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict)
        {
            try
            {
                if (await response.Content.ReadFromJsonAsync<ApiProblem>(RecipeJson.Options) is { Message: { Length: > 0 } message }) return message;
            }
            catch (JsonException)
            {
            }
        }
        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "You have been signed out. Sign in and try again.",
            HttpStatusCode.Forbidden => "Only an admin can do this.",
            HttpStatusCode.NotFound => "This is no longer on the server.",
            HttpStatusCode.RequestEntityTooLarge => "That picture is too large. The limit is 15 MB.",
            HttpStatusCode.TooManyRequests => "Too many attempts. Wait a minute and try again.",
            _ => $"The server could not do this (error {(int)response.StatusCode}).",
        };
    }
}
