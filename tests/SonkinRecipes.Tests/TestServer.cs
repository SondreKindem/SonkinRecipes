using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SonkinRecipes.Core;
using SonkinRecipes.Server.Auth;

namespace SonkinRecipes.Tests;

/// <summary>The real server on an empty data folder of its own.</summary>
public sealed class TestServer : WebApplicationFactory<Program>
{
    public const string Code = "test-code", Password = "a long password";

    public string DataPath { get; } = Directory.CreateTempSubdirectory("sonkin-test-").FullName;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("DataPath", DataPath);
        builder.UseSetting("SetupCode", Code);
    }

    public HttpClient Browser() => CreateClient(new() { AllowAutoRedirect = false });

    /// <summary>A browser signed in as the local admin, who is created the first time.</summary>
    public async Task<HttpClient> Admin()
    {
        var browser = Browser();
        var session = await browser.GetFromJsonAsync<Session>("/api/session", RecipeJson.Options);
        var response = session!.SetupNeeded
            ? await browser.PostAsJsonAsync("/api/setup", new SetupRequest(Code, "Sam", Password))
            : await browser.PostAsJsonAsync("/api/auth/login", new LoginRequest("sam", Password));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        return browser;
    }

    public async Task<T> WithUsers<T>(Func<UserStore, Task<T>> use)
    {
        await using var scope = Services.CreateAsyncScope();
        return await use(scope.ServiceProvider.GetRequiredService<UserStore>());
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(DataPath)) Directory.Delete(DataPath, recursive: true);
    }
}
