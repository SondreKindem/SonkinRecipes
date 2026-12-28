using SonkinRecipes.Core;

namespace SonkinRecipes.UI;

/// <summary>
/// What the phone app adds around the shared screens. The app hands it down as a cascading value,
/// so in a browser it is null.
/// </summary>
public interface IDeviceApp
{
    /// <summary>Signs in through the phone's browser. Returns false when the person turned back.</summary>
    Task<bool> SignIn();

    /// <summary>Forgets who was signed in here. The server has been told already.</summary>
    void SignedOut();

    /// <summary>Goes back to asking for the server's address.</summary>
    void ForgetServer();

    /// <summary>Opens the camera. Returns null when no photo was taken.</summary>
    Task<byte[]?> TakePhoto();

    /// <summary>
    /// Opens a web page in a window of its own, where a person can get past what stops the server.
    /// Returns null when they turned back.
    /// </summary>
    Task<CopiedPage?> OpenPage(string url);

    /// <summary>Raised when another app has shared something. It waits here until a screen takes it.</summary>
    event Action? Shared;

    SharedRecipe? TakeShared();
}

/// <param name="Problem">Why it could not be used, if it could not.</param>
public sealed record SharedRecipe(string? Text, List<byte[]> Pictures, string? Problem = null);
