using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace SonkinRecipes.Server.Auth;

/// <summary>Fills in the login provider's details from the settings page, so changing them needs no restart.</summary>
public sealed class OidcOptions(SignInSettingsStore settings) : IConfigureNamedOptions<OpenIdConnectOptions>
{
    public const string CallbackPath = "/signin-oidc";

    public void Configure(OpenIdConnectOptions options) => Configure(OpenIdConnectDefaults.AuthenticationScheme, options);

    public void Configure(string? name, OpenIdConnectOptions options)
    {
        if (name != OpenIdConnectDefaults.AuthenticationScheme) return;
        var current = settings.Current;

        // ASP.NET Core insists on values here even before a provider is set up. Nothing contacts this address.
        options.Authority = current.Authority ?? "https://not-set-up.invalid";
        options.ClientId = current.ClientId ?? "not-set-up";
        options.ClientSecret = current.ClientSecret;
        options.RequireHttpsMetadata = !options.Authority.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

        options.CallbackPath = CallbackPath;
        options.ResponseType = OpenIdConnectResponseType.Code;
        // The answer comes back as a normal link, which works with Lax cookies.
        options.ResponseMode = OpenIdConnectResponseMode.Query;
        options.UsePkce = true;
        options.MapInboundClaims = false;
        options.GetClaimsFromUserInfoEndpoint = true;
        options.SaveTokens = false;

        options.Scope.Clear();
        options.Scope.Add("openid");
        options.Scope.Add("profile");
        options.Scope.Add("email");
        // Some providers refuse a scope they do not know, so only ask for groups when they are used.
        if (current.RequiredGroup is not null || current.AdminGroup is not null) options.Scope.Add("groups");
        options.ClaimActions.MapJsonKey("groups", "groups");

        foreach (var cookie in new[] { options.CorrelationCookie, options.NonceCookie })
        {
            cookie.SameSite = SameSiteMode.Lax;
            cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        }
    }
}
