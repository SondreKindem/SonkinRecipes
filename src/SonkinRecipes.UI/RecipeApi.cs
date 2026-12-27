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

    /// <summary>Returns null when there is no such recipe.</summary>
    public async Task<Recipe?> Get(string id)
    {
        try
        {
            return await Read<Recipe>(HttpMethod.Get, RecipePath(id));
        }
        catch (ApiException e) when (e.Status == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public Task<Recipe> Add(Recipe recipe) => Read<Recipe>(HttpMethod.Post, "api/recipes", Json(recipe));
    public Task<Recipe> Update(Recipe recipe) => Read<Recipe>(HttpMethod.Put, RecipePath(recipe.Id), Json(recipe));
    public Task Delete(string id) => Send(HttpMethod.Delete, RecipePath(id));

    public Task<Recipe> AddImage(string recipeId, byte[] image) =>
        Read<Recipe>(HttpMethod.Post, $"{RecipePath(recipeId)}/images", new ByteArrayContent(image));

    public Task<Recipe> DeleteImage(string recipeId, string imageId) =>
        Read<Recipe>(HttpMethod.Delete, $"{RecipePath(recipeId)}/images/{Uri.EscapeDataString(imageId)}");

    /// <summary>Pictures have addresses inside the page's own site. In the Android app that is not the server, and the app fetches them.</summary>
    public string ImageUrl(string recipeId, string imageId) => $"{RecipePath(recipeId)}/images/{Uri.EscapeDataString(imageId)}";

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
    public async Task<ImportDraft?> GetImport(string id)
    {
        try
        {
            return await Read<ImportDraft>(HttpMethod.Get, ImportPath(id));
        }
        catch (ApiException e) when (e.Status == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public Task<ImportDraft> RetryImport(string id) => Read<ImportDraft>(HttpMethod.Post, $"{ImportPath(id)}/retry");
    public Task<Recipe> SaveImport(string id, Recipe recipe) => Read<Recipe>(HttpMethod.Post, $"{ImportPath(id)}/save", Json(recipe));
    public Task DeleteImport(string id) => Send(HttpMethod.Delete, ImportPath(id));

    public string ImportImageUrl(string importId, string imageId) => $"{ImportPath(importId)}/images/{Uri.EscapeDataString(imageId)}";

    public Task<ReadingSettings> GetReadingSettings() => Read<ReadingSettings>(HttpMethod.Get, "api/settings/reading");
    public Task<ReadingSettings> SaveReadingSettings(ReadingSettings settings) => Read<ReadingSettings>(HttpMethod.Put, "api/settings/reading", Json(settings));
    public Task<AiTestResult> TestReadingSettings(ReadingSettings settings) => Read<AiTestResult>(HttpMethod.Post, "api/settings/reading/test", Json(settings));

    public Task<BuiltInModelList> GetBuiltInModels() => Read<BuiltInModelList>(HttpMethod.Get, "api/settings/reading/models");
    public Task RemoveBuiltInModel(string id) => Send(HttpMethod.Delete, $"api/settings/reading/models/{Uri.EscapeDataString(id)}");

    static string ImportPath(string id) => $"api/imports/{Uri.EscapeDataString(id)}";

    static string RecipePath(string id) => $"api/recipes/{Uri.EscapeDataString(id)}";

    static JsonContent Json<T>(T value) => JsonContent.Create(value, options: RecipeJson.Options);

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
