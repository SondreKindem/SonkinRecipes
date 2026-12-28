using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using AndroidX.Core.Content;
using AndroidX.Core.View;
using SonkinRecipes.Core;
using SonkinRecipes.Reading;
using SonkinRecipes.UI;
using Uri = Android.Net.Uri;

namespace SonkinRecipes.App;

// SingleTask makes a share reach the running app through OnNewIntent instead of opening a second copy.
[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
[IntentFilter([Intent.ActionSend], Categories = [Intent.CategoryDefault], DataMimeTypes = ["text/plain", "image/*"])]
[IntentFilter([Intent.ActionSendMultiple], Categories = [Intent.CategoryDefault], DataMimeTypes = ["image/*"])]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable], DataScheme = AppLinks.Scheme, DataHost = AppLinks.ConnectHost)]
public class MainActivity : MauiAppCompatActivity
{
    const int MaxPictures = 10;

    static DeviceApp App => IPlatformApplication.Current!.Services.GetRequiredService<DeviceApp>();

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        // The app is light behind the phone's own bars, so what they show has to be dark.
        if (Window is { } window && WindowCompat.GetInsetsController(window, window.DecorView) is { } bars)
        {
            bars.AppearanceLightStatusBars = true;
            // Older phones cannot show dark buttons at the bottom, and keep a black bar there.
            if (OperatingSystem.IsAndroidVersionAtLeast(26)) bars.AppearanceLightNavigationBars = true;
            if (OperatingSystem.IsAndroidVersionAtLeast(26) && !OperatingSystem.IsAndroidVersionAtLeast(35)) window.SetNavigationBarColor(Android.Graphics.Color.White);
        }
        // A saved state means Android is recreating us, so this intent was handled already.
        if (savedInstanceState is null) Receive(Intent);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        Receive(intent);
    }

    void Receive(Intent? intent)
    {
        // Reopening from the list of recent apps replays the old intent.
        if (intent is null || intent.Flags.HasFlag(ActivityFlags.LaunchedFromHistory)) return;
        if (intent.Action == Intent.ActionView)
        {
            if (intent.Data?.GetQueryParameter("server") is { Length: > 0 } server) App.Offer(server);
        }
        else if (intent.Action is Intent.ActionSend or Intent.ActionSendMultiple)
        {
            // After an update, Android can open the app with the last share again, but without what was in it.
            if (!intent.HasExtra(Intent.ExtraText) && !intent.HasExtra(Intent.ExtraStream) && intent.ClipData is null) return;
            var text = intent.GetStringExtra(Intent.ExtraText);
            var pictures = PicturesIn(intent);
            var resolver = ContentResolver!;
            Task.Run(() => App.Receive(Read(resolver, text, pictures)));
        }
    }

    static List<Uri> PicturesIn(Intent intent)
    {
        var type = Java.Lang.Class.FromType(typeof(Uri));
        if (intent.Action == Intent.ActionSendMultiple)
            return IntentCompat.GetParcelableArrayListExtra(intent, Intent.ExtraStream, type)?.OfType<Uri>().ToList() ?? [];
        return IntentCompat.GetParcelableExtra(intent, Intent.ExtraStream, type) is Uri one ? [one] : [];
    }

    static SharedRecipe Read(ContentResolver resolver, string? text, List<Uri> pictures)
    {
        if (pictures.Count > MaxPictures) return new(null, [], $"One recipe can have at most {MaxPictures} pictures.");
        if (pictures.Count == 0 && string.IsNullOrWhiteSpace(text)) return new(null, [], "The other app shared nothing that can be read.");
        try
        {
            return new(text, pictures.Select(p => Smaller(resolver, p)).ToList());
        }
        catch (Exception e) when (e is ImportException or IOException or Java.Lang.Throwable)
        {
            Android.Util.Log.Warn("SonkinRecipes", $"Could not open a shared picture: {e}");
            return new(null, [], "The shared picture could not be opened.");
        }
    }

    static byte[] Smaller(ContentResolver resolver, Uri picture)
    {
        using var input = resolver.OpenInputStream(picture) ?? throw new IOException("The other app did not hand over the picture.");
        using var copy = new MemoryStream();
        input.CopyTo(copy);
        try
        {
            return Pictures.Jpeg(copy.ToArray(), DeviceApp.LongestSide);
        }
        catch (ImportException) when (OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            // Android itself also opens HEIC, which many phones use for photos.
            using var bitmap = ImageDecoder.DecodeBitmap(ImageDecoder.CreateSource(resolver, picture), new InMemory());
            using var jpeg = new MemoryStream();
            bitmap.Compress(Bitmap.CompressFormat.Jpeg!, 95, jpeg);
            return Pictures.Jpeg(jpeg.ToArray(), DeviceApp.LongestSide);
        }
    }

    /// <summary>Keeps the picture out of the graphics chip's memory, where it could not be saved as a file.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("android28.0")]
    sealed class InMemory : Java.Lang.Object, ImageDecoder.IOnHeaderDecodedListener
    {
        public void OnHeaderDecoded(ImageDecoder decoder, ImageDecoder.ImageInfo info, ImageDecoder.Source source) =>
            decoder.Allocator = ImageDecoderAllocator.Software;
    }
}
