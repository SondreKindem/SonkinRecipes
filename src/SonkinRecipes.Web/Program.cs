using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using SonkinRecipes.Core;
using SonkinRecipes.UI;
using SonkinRecipes.Web;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.Services.AddRecipeUI(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddScoped<IPictureReader, BrowserPictureReader>();
await builder.Build().RunAsync();
