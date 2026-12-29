using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SonkinRecipes.Core;

// What the server and the apps send each other, apart from the recipe itself.

/// <param name="Language">For screen readers, such as "nb". Null when it is not known.</param>
/// <param name="Starred">Whether the person asking has starred it. Null where that is not told: inside a menu, and from a server from before there were stars.</param>
public sealed record RecipeSummary(
    string Id,
    string Title,
    string? Snippet,
    string? CoverId,
    decimal? Minutes,
    decimal? Servings,
    List<string> Tags,
    bool DescriptionOnly,
    string? Color = null,
    bool? Starred = null,
    string? Language = null);

/// <summary>What an app needs to know before anyone has signed in, and who is signed in. A server from before it could be named sends no site name.</summary>
public sealed record Session(bool SetupNeeded, SignedInUser? User, string? ProviderName, bool PasswordSignIn, string? SiteName = null);

/// <summary>What the website is called. Without a name of its own, it has the default one.</summary>
public sealed record SiteSettings(string? Name)
{
    public const string DefaultName = "Sonkin Recipes";
    public const int MaxNameLength = 40;
}

public sealed record SignedInUser(string Name, bool IsAdmin);

public sealed record SetupRequest(string Code, string UserName, string Password);

public sealed record LoginRequest(string UserName, string Password);

/// <summary>Asks for a code that signs a phone in. The challenge is the SHA-256 of a secret that only the app knows, so nobody else can use the code.</summary>
public sealed record PhoneRequest(string Challenge, string Name);

public sealed record PhoneCode(string Code);

/// <summary>Swaps the code for the phone's own token. The verifier is the secret behind the challenge.</summary>
public sealed record PhoneSignIn(string Code, string Verifier);

public sealed record PhoneToken(string Token);

public sealed record ConnectedPhone(string Id, string Name, DateTime CreatedAt, DateTime LastUsedAt, bool IsThisOne);

/// <summary>The links that move people between the phone's browser and the app.</summary>
public static class AppLinks
{
    public const string Scheme = "sonkinrecipes", ConnectHost = "connect", SignedInHost = "signed-in";

    /// <summary>Opens the app with the server's address filled in.</summary>
    public static string Connect(string server) => $"{Scheme}://{ConnectHost}?server={Uri.EscapeDataString(server)}";

    /// <summary>Where the browser goes when someone has let the app in.</summary>
    public const string SignedIn = $"{Scheme}://{SignedInHost}";
}

/// <summary>Sign-in settings. The secret only travels towards the server.</summary>
public sealed record SignInSettings
{
    /// <summary>The address people use to open this server, such as https://recipes.example.com.</summary>
    public string? PublicUrl { get; set; }
    public string? ProviderName { get; set; }
    public string? Authority { get; set; }
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }
    public bool HasClientSecret { get; set; }

    /// <summary>When set, only members of this provider group can sign in.</summary>
    public string? RequiredGroup { get; set; }

    /// <summary>When set, members of this provider group are admins here, and others are not.</summary>
    public string? AdminGroup { get; set; }
    public bool PasswordSignIn { get; set; } = true;
}

public sealed record ApiProblem(string Message);

public static class RecipeJson
{
    public static readonly JsonSerializerOptions Options = Configure(new(JsonSerializerDefaults.Web));

    public static JsonSerializerOptions Configure(JsonSerializerOptions options)
    {
        options.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        // Keeps æ, ø and å readable in the stored files. The output is never placed inside HTML.
        options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
        return options;
    }
}
