using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using SonkinRecipes.Core;
using SonkinRecipes.Server.Api;
using SonkinRecipes.Server.Auth;
using SonkinRecipes.Server.Components;
using SonkinRecipes.Server.Data;
using SonkinRecipes.Server.Import;

var builder = WebApplication.CreateBuilder(args);

var data = new DataFolder(builder.Configuration);
builder.Services.AddSingleton(data);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDbContextFactory<AppDb>(options => options.UseSqlite($"Data Source={data.Database}"));
builder.Services.AddDataProtection().SetApplicationName("SonkinRecipes").PersistKeysToFileSystem(new DirectoryInfo(data.Keys));
builder.Services.AddSingleton<ImageStore>();
builder.Services.AddSingleton<SiteSettingsStore>();
builder.Services.AddScoped<RecipeStore>();
builder.Services.AddScoped<PlanningStore>();
builder.Services.AddScoped<ShoppingStore>();
builder.Services.AddSignIn();
builder.Services.AddImports();
builder.Services.ConfigureHttpJsonOptions(options => RecipeJson.Configure(options.SerializerOptions));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(SessionEndpoints.PasswordLimit, http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress, _ => new() { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});
builder.Services.AddRazorComponents().AddInteractiveWebAssemblyComponents();

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    await scope.ServiceProvider.GetRequiredService<AppDb>().Database.MigrateAsync();
    if (!await scope.ServiceProvider.GetRequiredService<UserStore>().Any(CancellationToken.None))
        app.Logger.LogWarning("This server has no admin yet. Open it in a browser and enter this setup code: {Code}",
            app.Services.GetRequiredService<SetupCode>().Value);
}

// A reverse proxy usually talks plain HTTP to this server. When someone uses the public address,
// treat the request the way their browser sees it, so cookies are marked as HTTPS only.
app.Use((http, next) =>
{
    if (http.RequestServices.GetRequiredService<SignInSettingsStore>().Current.PublicUrl is { } address
        && new Uri(address) is { Scheme: "https" } url
        && string.Equals(url.Authority, http.Request.Host.Value, StringComparison.OrdinalIgnoreCase))
        http.Request.Scheme = "https";

    http.Response.Headers.XContentTypeOptions = "nosniff";
    http.Response.Headers.XFrameOptions = "DENY";
    http.Response.Headers["Referrer-Policy"] = "same-origin";
    return next(http);
});

// Pages that do not exist get the app's own "not found" page. The API answers with a bare status.
app.UseWhen(http => !http.Request.Path.StartsWithSegments("/api"),
    pages => pages.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true));
// Finds the page again after that, since the address is another one by then.
app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapGet("/healthz", () => "ok");
app.MapSession();
app.MapPhones();
app.MapSettings();
app.MapRecipes();
app.MapPlanning();
app.MapShopping();
app.MapImports();
app.MapGroup("/api").MapFallback(() => Results.NotFound());
app.MapRazorComponents<App>()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof(SonkinRecipes.UI.Routes).Assembly);

app.Run();

public partial class Program;
