using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using SonkinRecipes.Core;
using SonkinRecipes.UI;

namespace SonkinRecipes.App;

/// <summary>Which server this phone uses, and the token that lets it in.</summary>
public sealed partial class ServerConnection(ILogger<ServerConnection> logger)
{
    const string ServerKey = "server", TokenKey = "token";

    static readonly string PictureFolder = Path.Combine(FileSystem.CacheDirectory, "pictures");

    readonly HttpClientHandler _network = new() { AllowAutoRedirect = false, UseCookies = false };
    string? _token;
    bool _tokenRead;

    public string? Server => Preferences.Get(ServerKey, null);

    /// <summary>A client for the current server. Its address must be known.</summary>
    public HttpClient NewClient() => new(new AddToken(this) { InnerHandler = _network }, disposeHandler: false) { BaseAddress = new(Server! + "/") };

    /// <summary>Finds the server behind what someone typed, and keeps its address if it is one of ours.</summary>
    public async Task Connect(string typed)
    {
        typed = typed.Trim();
        var hasScheme = typed.Contains("://");
        List<Uri> tries = [];
        foreach (var address in hasScheme ? [typed] : new[] { $"https://{typed}", $"http://{typed}" })
            if (RecipeRules.IsWebAddress(address)) tries.Add(new(address));
        if (tries.Count == 0) throw new ApiException("That does not look like an address. It can be recipes.example.com or 192.168.1.20:8080.");

        await LocalNetwork.AskFor(tries[0]);
        string? problem = null;
        foreach (var address in tries)
        {
            var (found, why) = await Probe(address);
            if (found is not null)
            {
                Preferences.Set(ServerKey, found);
                return;
            }
            problem = why ?? problem;
        }
        throw new ApiException(problem ?? "Nothing answered at this address. Check it, and that this phone is on the same network as the server.");
    }

    async Task<(string? Server, string? Problem)> Probe(Uri address)
    {
        // Follows redirects, so an http address that leads to https is remembered as https.
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        try
        {
            using var answer = await http.GetAsync(new Uri(address, "/api/session"));
            if (answer.IsSuccessStatusCode && answer.Content.Headers.ContentType?.MediaType == "application/json"
                && await answer.Content.ReadFromJsonAsync<Session>(RecipeJson.Options) is not null)
                return (answer.RequestMessage!.RequestUri!.GetLeftPart(UriPartial.Authority), null);
            return (null, "Something answered at this address, but it is not a Sonkin Recipes server.");
        }
        catch (JsonException)
        {
            return (null, "Something answered at this address, but it is not a Sonkin Recipes server.");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            logger.LogInformation(e, "No answer from {Address}.", address);
            return (null, e.ToString().Contains("CertPath", StringComparison.Ordinal)
                ? "This phone does not trust the server's certificate. Add the certificate to the phone, or use an address with a trusted one." : null);
        }
    }

    public async Task Keep(string token)
    {
        await SecureStorage.SetAsync(TokenKey, token);
        (_token, _tokenRead) = (token, true);
    }

    public void ForgetToken()
    {
        SecureStorage.Remove(TokenKey);
        (_token, _tokenRead) = (null, true);
        // They belong to whoever was signed in.
        if (Directory.Exists(PictureFolder)) Directory.Delete(PictureFolder, recursive: true);
    }

    public void ForgetServer()
    {
        ForgetToken();
        Preferences.Remove(ServerKey);
    }

    async Task<string?> Token()
    {
        if (_tokenRead) return _token;
        try
        {
            _token = await SecureStorage.GetAsync(TokenKey);
        }
        catch (Exception e)
        {
            // The phone's key store can lose its keys, for example when the screen lock changes. Signing in again fixes it.
            logger.LogWarning(e, "The saved sign-in could not be read.");
        }
        _tokenRead = true;
        return _token;
    }

    public static bool IsPicture(string path) => PicturePath().IsMatch(path);

    /// <summary>
    /// The file with a picture from the server, or null when there is none. A picture never changes, so it is only
    /// fetched once. Android empties this folder when it needs the room.
    /// </summary>
    public async Task<string?> Picture(string path)
    {
        var file = Path.Combine(PictureFolder, PicturePath().Match(path).Groups["id"].Value + ".jpg");
        if (File.Exists(file)) return file;
        var part = $"{file}.{Guid.NewGuid():n}";
        try
        {
            using var http = NewClient();
            using var answer = await http.GetAsync(path.TrimStart('/'));
            if (!answer.IsSuccessStatusCode) return null;
            Directory.CreateDirectory(PictureFolder);
            await using (var copy = File.Create(part)) await answer.Content.CopyToAsync(copy);
            // Moved into place whole, since two parts of a page can ask for the same picture at once.
            File.Move(part, file, overwrite: true);
            return file;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            logger.LogInformation(e, "Could not fetch {Path}.", path);
            return null;
        }
        finally
        {
            File.Delete(part);
        }
    }

    [GeneratedRegex(@"^/api/(recipes|imports)/[\w-]+/images/(?<id>[\w-]+)$")]
    private static partial Regex PicturePath();

    sealed class AddToken(ServerConnection connection) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (await connection.Token() is { } token) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await base.SendAsync(request, cancel);
        }
    }
}
