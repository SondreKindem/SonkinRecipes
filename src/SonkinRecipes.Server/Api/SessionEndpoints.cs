using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using SonkinRecipes.Core;
using SonkinRecipes.Server.Auth;
using SonkinRecipes.Server.Data;

namespace SonkinRecipes.Server.Api;

public static class SessionEndpoints
{
    public const string PasswordLimit = "passwords";
    const int MinPasswordLength = 10;

    public static void MapSession(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/session", async (ClaimsPrincipal person, UserStore users, SignInSettingsStore settings, SiteSettingsStore site, CancellationToken cancel) =>
        {
            var user = person.Identity is { IsAuthenticated: true, Name: { } name } ? new SignedInUser(name, person.IsAdmin()) : null;
            return new Session(
                user is null && !await users.Any(cancel),
                user,
                settings.HasProvider ? settings.Current.ProviderName ?? "your login provider" : null,
                settings.PasswordSignIn,
                site.Name);
        });

        routes.MapPost("/api/setup", async (SetupRequest request, HttpContext http, UserStore users, SetupCode code, CancellationToken cancel) =>
        {
            await code.Gate.WaitAsync(cancel);
            try
            {
                if (await users.Any(cancel)) return Problem("This server is already set up.");
                if (!code.Matches(request.Code)) return Problem("That setup code is not right. Look for it in the server's log.");
                if (string.IsNullOrWhiteSpace(request.UserName)) return Problem("Choose a user name.");
                if ((request.Password ?? "").Length < MinPasswordLength) return Problem($"The password needs at least {MinPasswordLength} characters.");
                await SignIn(http, await users.AddLocalAdmin(request.UserName, request.Password!, cancel));
                return Results.NoContent();
            }
            finally
            {
                code.Gate.Release();
            }
        }).RequireRateLimiting(PasswordLimit);

        routes.MapPost("/api/auth/login", async (LoginRequest request, HttpContext http, UserStore users, SignInSettingsStore settings, CancellationToken cancel) =>
        {
            if (!settings.PasswordSignIn) return Problem("Password sign-in is turned off on this server.");
            if (await users.CheckPassword(request.UserName ?? "", request.Password ?? "", cancel) is not { } user)
                return Problem("The user name or password is not right.");
            await SignIn(http, user);
            return Results.NoContent();
        }).RequireRateLimiting(PasswordLimit);

        routes.MapPost("/api/auth/logout", async (ClaimsPrincipal person, PhoneStore phones, CancellationToken cancel) =>
        {
            if (person.PhoneId() is not { } phone) return Results.SignOut(authenticationSchemes: [CookieAuthenticationDefaults.AuthenticationScheme]);
            await phones.Remove(person.UserId(), phone, cancel);
            return Results.NoContent();
        });

        // A page the browser opens, not a call: it sends the person to the login provider and back.
        routes.MapGet("/api/auth/provider", (string? returnTo, SignInSettingsStore settings) =>
        {
            if (!settings.HasProvider) return Results.Redirect("/");
            // Only paths on this server, so a link cannot send someone elsewhere after signing in.
            var target = returnTo is not null && returnTo.StartsWith('/') && !returnTo.StartsWith("//") && !returnTo.Contains('\\') ? returnTo : "/";
            return Results.Challenge(new AuthenticationProperties { RedirectUri = target }, [OpenIdConnectDefaults.AuthenticationScheme]);
        });
    }

    static Task SignIn(HttpContext http, UserRow user) => http.SignInAsync(
        CookieAuthenticationDefaults.AuthenticationScheme,
        Authentication.PrincipalFor(user, fromProvider: false),
        new AuthenticationProperties { IsPersistent = true });

    static IResult Problem(string message) => Results.BadRequest(new ApiProblem(message));
}
