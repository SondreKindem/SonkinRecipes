using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using SonkinRecipes.UI;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.Services.AddRecipeUI(new Uri(builder.HostEnvironment.BaseAddress));
await builder.Build().RunAsync();
