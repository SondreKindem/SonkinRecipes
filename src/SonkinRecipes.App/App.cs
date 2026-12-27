namespace SonkinRecipes.App;

public sealed class App(DeviceApp device, ServerConnection server) : Application
{
    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(new MainPage(server)) { Title = "Sonkin Recipes", StatusBarTheme = StatusBarTheme.Dark };
        // The screens belong to one server, so they start afresh when it changes.
        device.ServerChanged += () => MainThread.BeginInvokeOnMainThread(() => window.Page = new MainPage(server));
        return window;
    }
}
