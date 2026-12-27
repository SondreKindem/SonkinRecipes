using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using SonkinRecipes.Core;
using SonkinRecipes.UI;
using SonkinRecipes.Web;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.Services.AddRecipeUI(new Uri(builder.HostEnvironment.BaseAddress));
builder.Services.AddScoped<IPictureReader, BrowserPictureReader>();
await builder.Build().RunAsync();
