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

    /// <summary>The version of the app on this phone.</summary>
    string Version { get; }

    /// <summary>Asks GitHub for a newer version of the app. Returns null when this is the latest.</summary>
    Task<AppRelease?> FindUpdate(CancellationToken cancel);

    /// <summary>Downloads an update and hands it to Android, which asks the person before it installs anything.</summary>
    Task Update(AppRelease release, Action<long> downloaded, CancellationToken cancel);
}

/// <param name="Problem">Why it could not be used, if it could not.</param>
public sealed record SharedRecipe(string? Text, List<byte[]> Pictures, string? Problem = null);
