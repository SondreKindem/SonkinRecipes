using Microsoft.AspNetCore.Components.WebView;
using Microsoft.AspNetCore.Components.WebView.Maui;
using SonkinRecipes.App.Screens;

namespace SonkinRecipes.App;

/// <summary>The whole app is one web view that shows the shared screens.</summary>
public sealed class MainPage : ContentPage
{
    readonly ServerConnection _server;

    public MainPage(ServerConnection server)
    {
        _server = server;
        // Shows behind the phone's own bars, and continues the blue header.
        BackgroundColor = Color.FromArgb("#1d3fa0");
        SafeAreaEdges = new(SafeAreaRegions.All);

        var web = new BlazorWebView { HostPage = "wwwroot/index.html" };
        web.RootComponents.Add(new() { Selector = "#app", ComponentType = typeof(Root) });
        web.WebResourceRequested += (_, request) =>
        {
            if (ServerConnection.IsPicture(request.Uri.AbsolutePath))
            {
                request.Handled = true;
                request.SetResponse(200, "OK", "image/jpeg", Open(request.Uri.AbsolutePath));
            }
        };
        web.UrlLoading += (_, link) =>
        {
            if (!ServerConnection.IsPicture(link.Url.AbsolutePath) || link.UrlLoadingStrategy == UrlLoadingStrategy.OpenExternally) return;
            link.UrlLoadingStrategy = UrlLoadingStrategy.CancelLoad;
            _ = ShowPicture(link.Url.AbsolutePath);
        };
        Content = web;
    }

    /// <summary>The web view shows its usual sign for a missing picture when this is null.</summary>
    async Task<Stream?> Open(string path) => await _server.Picture(path) is { } file ? File.OpenRead(file) : null;

    /// <summary>Opens the whole picture in the phone's own viewer, which can zoom.</summary>
    async Task ShowPicture(string path)
    {
        if (await _server.Picture(path) is { } file)
            await MainThread.InvokeOnMainThreadAsync(() => Launcher.OpenAsync(new OpenFileRequest("Picture", new ReadOnlyFile(file, "image/jpeg"))));
    }
}
