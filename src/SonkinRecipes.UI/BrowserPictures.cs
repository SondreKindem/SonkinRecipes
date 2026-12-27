using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

namespace SonkinRecipes.UI;

public static class BrowserPictures
{
    public const string CannotOpen = "This browser cannot open that picture. Try a JPEG or PNG.";

    /// <summary>
    /// Reads a chosen picture as JPEG. The browser makes it smaller, which also strips the place it was taken.
    /// Returns null when the browser cannot open it.
    /// </summary>
    public static async Task<byte[]?> Read(IBrowserFile chosen, int longestSide)
    {
        try
        {
            // The browser never answers for a file it cannot open, hence the time limit.
            var file = await chosen.RequestImageFileAsync("image/jpeg", longestSide, longestSide).AsTask().WaitAsync(TimeSpan.FromSeconds(20));
            using var copy = new MemoryStream();
            await using var stream = file.OpenReadStream(maxAllowedSize: 15 * 1024 * 1024);
            await stream.CopyToAsync(copy);
            return copy.Length == 0 ? null : copy.ToArray();
        }
        catch (Exception e) when (e is TimeoutException or IOException or JSException)
        {
            return null;
        }
    }
}
