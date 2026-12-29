using System.Security.Claims;
using SonkinRecipes.Core;
using SonkinRecipes.Server.Auth;
using SonkinRecipes.Server.Data;

namespace SonkinRecipes.Server.Api;

public static class SettingsEndpoints
{
    public static void MapSettings(this IEndpointRouteBuilder routes)
    {
        var settings = routes.MapGroup("/api/settings").RequireAuthorization(Authentication.AdminPolicy);

        // Everyone gets the name with the session, so there is nothing to read here.
        settings.MapPut("/site", async (SiteSettings wanted, SiteSettingsStore store, CancellationToken cancel) =>
        {
            var name = Clean(wanted.Name);
            if (name?.Length > SiteSettings.MaxNameLength) return Problem($"The name can have at most {SiteSettings.MaxNameLength} characters.");
            await store.Save(new(name), cancel);
            return Results.NoContent();
        });

        settings.MapGet("/sign-in", (SignInSettingsStore store) => WithoutSecret(store.Current));

        settings.MapPut("/sign-in", async (SignInSettings wanted, ClaimsPrincipal person, SignInSettingsStore store, CancellationToken cancel) =>
        {
            var current = store.Current;
            var next = new SignInSettings
            {
                PublicUrl = Address(wanted.PublicUrl),
                ProviderName = Clean(wanted.ProviderName),
                Authority = Address(wanted.Authority),
                ClientId = Clean(wanted.ClientId),
                RequiredGroup = Clean(wanted.RequiredGroup),
                AdminGroup = Clean(wanted.AdminGroup),
                PasswordSignIn = wanted.PasswordSignIn,
            };
            // The page never receives the secret, so an empty one means "keep it".
            // It is dropped when the address changes, so it cannot be sent to a different server.
            next.ClientSecret = Clean(wanted.ClientSecret) ?? (next.Authority == current.Authority ? current.ClientSecret : null);

            if (next.PublicUrl is not null && !RecipeRules.IsWebAddress(next.PublicUrl))
                return Problem("The address of this server must start with http:// or https://.");
            if (next.Authority is not null && !RecipeRules.IsWebAddress(next.Authority))
                return Problem("The provider's address must start with http:// or https://.");
            if (next.Authority is null != next.ClientId is null)
                return Problem("The provider needs both an address and a client ID.");
            if (next.Authority is not null && next.PublicUrl is null)
                return Problem("Enter the address of this server, so the provider knows where to send people back.");
            // Proves the provider works for an admin before the other way in is closed.
            if (!next.PasswordSignIn && current.PasswordSignIn && !person.CameFromProvider())
                return Problem("Sign in through the provider as an admin first. Then you can turn passwords off.");

            await store.Save(next, cancel);
            return Results.Ok(WithoutSecret(next));
        });
    }

    static SignInSettings WithoutSecret(SignInSettings s) => s with { ClientSecret = null, HasClientSecret = s.ClientSecret is not null };

    static string? Address(string? value) => Clean(value)?.TrimEnd('/');

    static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    static IResult Problem(string message) => Results.BadRequest(new ApiProblem(message));
}
