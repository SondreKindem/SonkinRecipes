using System.Text.Json;
using Android.Webkit;
using SonkinRecipes.Core;
using SonkinRecipes.UI;
using WebView = Microsoft.Maui.Controls.WebView;

namespace SonkinRecipes.App;

/// <summary>
/// Shows a web page the way a browser does. Some sites only let people in, so a person opens the page here,
/// and hands it over once the recipe is on screen.
/// </summary>
public sealed class WebsitePage : ContentPage
{
    // The looks can be most of a page. The script that describes the recipe for search engines is the best part of it.
    const string ReadPage = """
        (() => {
          const page = document.documentElement.cloneNode(true);
          for (const e of page.querySelectorAll('script:not([type="application/ld+json" i]), style, svg, iframe, noscript, link')) e.remove();
          for (const e of page.querySelectorAll('[style]')) e.removeAttribute('style');
          for (const e of page.querySelectorAll('[src^="data:"]')) e.removeAttribute('src');
          return { url: location.href.split('#')[0], html: page.outerHTML };
        })()
        """;

    static readonly Color Ink = Color.FromArgb("#17302b"), Leaf = Color.FromArgb("#17694f");

    readonly TaskCompletionSource<CopiedPage?> _result = new();
    readonly WebView _web;
    readonly Button _import;

    /// <summary>Null when the person turned back.</summary>
    public Task<CopiedPage?> Result => _result.Task;

    public WebsitePage(string url)
    {
        BackgroundColor = Colors.White;
        SafeAreaEdges = new(SafeAreaRegions.All);

        var address = new Label { Text = new Uri(url).Host, TextColor = Ink, FontSize = 16, LineBreakMode = LineBreakMode.MiddleTruncation, VerticalOptions = LayoutOptions.Center };
        var close = new Button { Text = "Close", TextColor = Ink, BackgroundColor = Colors.Transparent, FontSize = 16 };
        close.Clicked += (_, _) => Finish(null);
        _import = new() { Text = "Import this page", TextColor = Colors.White, BackgroundColor = Leaf, FontSize = 17, FontAttributes = FontAttributes.Bold, CornerRadius = 24, HeightRequest = 48, Margin = new(16, 10) };
        _import.Clicked += async (_, _) => await Import();

        _web = new() { Source = url };
        _web.HandlerChanged += (_, _) =>
        {
            // Robot checks run in a frame from another site, which has to remember that it let the person in.
            if (_web.Handler?.PlatformView is Android.Webkit.WebView view) CookieManager.Instance?.SetAcceptThirdPartyCookies(view, true);
        };
        _web.Navigating += (_, e) =>
        {
            // Links that would open another app have no place here.
            e.Cancel = !RecipeRules.IsWebAddress(e.Url) && !e.Url.StartsWith("about:", StringComparison.Ordinal);
        };
        _web.Navigated += (_, e) =>
        {
            if (Uri.TryCreate(e.Url, UriKind.Absolute, out var now) && now.Host != "") address.Text = now.Host;
        };

        var top = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], Padding = new(16, 4, 4, 4) };
        top.Add(address);
        top.Add(close, 1);
        var all = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)] };
        all.Add(top);
        all.Add(_web, 0, 1);
        all.Add(_import, 0, 2);
        Content = all;
    }

    async Task Import()
    {
        _import.IsEnabled = false;
        try
        {
            // Asked of Android directly, because MAUI's own way is refused by sites that forbid eval.
            if (_web.Handler?.PlatformView is not Android.Webkit.WebView view) return;
            var answer = new Answer();
            view.EvaluateJavascript(ReadPage, answer);
            if (JsonSerializer.Deserialize<CopiedPage>(await answer.Text.WaitAsync(TimeSpan.FromSeconds(20)), RecipeJson.Options) is { Html: not null } page) Finish(page);
        }
        catch (Exception e) when (e is TimeoutException or JsonException)
        {
            await DisplayAlertAsync("The page could not be read", "Wait until it has loaded, and try again.", "OK");
        }
        finally
        {
            _import.IsEnabled = true;
        }
    }

    void Finish(CopiedPage? page)
    {
        if (!_result.TrySetResult(page)) return;
        _ = Navigation.PopModalAsync();
    }

    protected override bool OnBackButtonPressed()
    {
        if (_web.CanGoBack) _web.GoBack();
        else Finish(null);
        return true;
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        // However it was closed, the screen behind it must not wait for ever.
        if (!Navigation.ModalStack.Contains(this)) _result.TrySetResult(null);
    }

    sealed class Answer : Java.Lang.Object, IValueCallback
    {
        readonly TaskCompletionSource<string> _text = new();
        public Task<string> Text => _text.Task;
        public void OnReceiveValue(Java.Lang.Object? value) => _text.TrySetResult(value?.ToString() ?? "null");
    }
}
