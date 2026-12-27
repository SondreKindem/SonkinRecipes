using Microsoft.Extensions.Logging;
using SonkinRecipes.UI;
using IPictureReader = SonkinRecipes.Core.IPictureReader;

namespace SonkinRecipes.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();
        builder.Services.AddMauiBlazorWebView();
        builder.Services.AddSingleton<ServerConnection>();
        builder.Services.AddSingleton<DeviceApp>();
        builder.Services.AddSingleton<IPictureReader, PhonePictureReader>();
        builder.Services.AddRecipeUI(services => services.GetRequiredService<ServerConnection>().NewClient());
        builder.Logging.AddProvider(new PhoneLog());
#if DEBUG || EMULATOR
        builder.Services.AddBlazorWebViewDeveloperTools();
#endif
        return builder.Build();
    }
}
