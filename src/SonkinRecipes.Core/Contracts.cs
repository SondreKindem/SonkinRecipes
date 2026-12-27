using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SonkinRecipes.Core;

// What the server and the apps send each other, apart from the recipe itself.

public sealed record RecipeSummary(
    string Id,
    string Title,
    string? Snippet,
    string? CoverId,
    decimal? Minutes,
    decimal? Servings,
    List<string> Tags,
    bool DescriptionOnly);

/// <summary>What an app needs to know before anyone has signed in, and who is signed in.</summary>
public sealed record Session(bool SetupNeeded, SignedInUser? User, string? ProviderName, bool PasswordSignIn);

public sealed record SignedInUser(string Name, bool IsAdmin);

public sealed record SetupRequest(string Code, string UserName, string Password);

public sealed record LoginRequest(string UserName, string Password);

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
