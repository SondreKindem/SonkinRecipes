using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using SonkinRecipes.Core;
using SonkinRecipes.Reading;
using SonkinRecipes.UI;

namespace SonkinRecipes.App;

/// <summary>What the phone does for the shared screens.</summary>
public sealed class DeviceApp(ServerConnection connection, ILogger<DeviceApp> logger) : IDeviceApp
{
    /// <summary>The same limit as for pictures chosen in a browser. They become smaller once the recipe is cut out.</summary>
    public const int LongestSide = 4000;

#if EMULATOR
    // The app's test has a GitHub of its own.
    const string Releases = "http://10.0.2.2:8091/latest";
#else
    const string Releases = AppReleases.Latest;
#endif

    static readonly string UpdateFolder = Path.Combine(FileSystem.CacheDirectory, "updates");

    // Not the connection's client, so GitHub never sees the sign-in to the server.
    readonly AppReleases _releases = new(new HttpClient { Timeout = Timeout.InfiniteTimeSpan }, Releases);
    SharedRecipe? _shared;

    public event Action? Shared;
    public event Action? ServerChanged;

    /// <summary>An address from the server's QR code, waiting for someone to agree to it.</summary>
    public string? Offered { get; private set; }
    public event Action? AddressOffered;

    public void Offer(string server)
    {
        if (connection.Server is not null) return;
        Offered = server;
        AddressOffered?.Invoke();
    }

    public void Receive(SharedRecipe shared)
    {
        Interlocked.Exchange(ref _shared, shared);
        Shared?.Invoke();
    }

    public bool HasShared => _shared is not null;

    public SharedRecipe? TakeShared() => Interlocked.Exchange(ref _shared, null);

    public async Task Connect(string address)
    {
        await connection.Connect(address);
        Offered = null;
        ServerChanged?.Invoke();
    }

    public async Task<bool> SignIn()
    {
        // Only the app that knows the verifier can use the code, even if another app catches the link back.
        var verifier = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var page = $"{connection.Server}/let-app-in?challenge={challenge}&phone={Uri.EscapeDataString(PhoneName)}";
        await LocalNetwork.AskFor(new(page));
        try
        {
            var answer = await MainThread.InvokeOnMainThreadAsync(() => WebAuthenticator.Default.AuthenticateAsync(new Uri(page), new Uri(AppLinks.SignedIn)));
            using var http = connection.NewClient();
            await connection.Keep(await new RecipeApi(http).GetPhoneToken(new(answer.Get("code") ?? "", verifier)));
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception e) when (e is not ApiException)
        {
            logger.LogWarning(e, "Signing in through the browser failed.");
            throw new ApiException("The browser could not be opened for signing in. Check that this phone has one, such as Chrome or Firefox.");
        }
    }

    static string PhoneName
    {
        get
        {
            var (maker, model) = (DeviceInfo.Manufacturer, DeviceInfo.Model);
            return model.StartsWith(maker, StringComparison.OrdinalIgnoreCase) ? model : $"{maker} {model}";
        }
    }

    public void SignedOut() => connection.ForgetToken();

    public void ForgetServer()
    {
        connection.ForgetServer();
        ServerChanged?.Invoke();
    }

    public Task<CopiedPage?> OpenPage(string url) => MainThread.InvokeOnMainThreadAsync(async () =>
    {
        var page = new WebsitePage(url);
        await Application.Current!.Windows[0].Page!.Navigation.PushModalAsync(page);
        return await page.Result;
    });

    public async Task<byte[]?> TakePhoto()
    {
        try
        {
            if (await MainThread.InvokeOnMainThreadAsync(() => MediaPicker.Default.CapturePhotoAsync()) is not { } photo) return null;
            await using var stream = await photo.OpenReadAsync();
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            return await Task.Run(() => Pictures.Jpeg(copy.ToArray(), LongestSide));
        }
        catch (PermissionException)
        {
            throw new ApiException("The app may not use the camera. You can allow it in the phone's settings.");
        }
        catch (Exception e) when (e is FeatureNotSupportedException or ImportException or IOException)
        {
            logger.LogWarning(e, "Taking a photo failed.");
            throw new ApiException("The camera did not give a photo. You can take one with the camera app and share it here.");
        }
    }

    public string Version => AppInfo.VersionString;

    public async Task<AppRelease?> FindUpdate(CancellationToken cancel)
    {
        var release = await _releases.FindNewer(Version, cancel);
        // What was downloaded has been installed by now.
        if (release is null && Directory.Exists(UpdateFolder)) Directory.Delete(UpdateFolder, recursive: true);
        return release;
    }

    public async Task Update(AppRelease release, Action<long> downloaded, CancellationToken cancel)
    {
        Directory.CreateDirectory(UpdateFolder);
        var file = Path.Combine(UpdateFolder, $"sonkin-recipes-{release.Version}.apk");
        foreach (var old in Directory.GetFiles(UpdateFolder))
            if (old != file) File.Delete(old);
        // Away from the screen's thread, since adding up the file takes some work.
        await Task.Run(() => _releases.Download(release, file, downloaded, cancel), cancel);
        try
        {
            // Android checks that it is signed with the same key as this app.
            await MainThread.InvokeOnMainThreadAsync(() => Launcher.OpenAsync(new OpenFileRequest("Update", new ReadOnlyFile(file, "application/vnd.android.package-archive"))));
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "The update could not be opened.");
            throw new ApiException("Android could not open the update. You can download it from GitHub instead.");
        }
    }
}
