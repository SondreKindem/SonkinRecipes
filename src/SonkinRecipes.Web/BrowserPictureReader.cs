using System.Text.Json;
using Microsoft.JSInterop;
using SonkinRecipes.Core;

namespace SonkinRecipes.Web;

/// <summary>Reads pictures in the browser itself. The files for it are only downloaded when it is used.</summary>
public sealed class BrowserPictureReader(IJSRuntime js, HttpClient http) : IPictureReader
{
    public bool IsBrowser => true;

    public async Task<List<SeenPicture>> Read(IReadOnlyList<byte[]> pictures, CancellationToken cancel)
    {
        try
        {
            await using var reader = await js.InvokeAsync<IJSObjectReference>("import", cancel, new Uri(http.BaseAddress!, "reading/reader.js").ToString());
            var seen = await reader.InvokeAsync<string>("read", cancel, pictures, new Uri(http.BaseAddress!, "api/imports/models/").ToString());
            return JsonSerializer.Deserialize<List<SeenPicture>>(seen, RecipeJson.Options)!;
        }
        catch (JSException e)
        {
            throw new InvalidOperationException("The browser could not read the pictures.", e);
        }
    }
}
