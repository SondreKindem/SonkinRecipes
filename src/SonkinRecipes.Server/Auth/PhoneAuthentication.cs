using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace SonkinRecipes.Server.Auth;

/// <summary>Lets the Android app in with the token it got when someone signed in on the phone.</summary>
public sealed class PhoneAuthentication(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory loggers, UrlEncoder encoder, PhoneStore phones, UserStore users)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, loggers, encoder)
{
    public new const string Scheme = "phone";
    const string Prefix = "Bearer ";

    public static string? TokenIn(HttpRequest request) =>
        request.Headers.Authorization.ToString() is var header && header.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) ? header[Prefix.Length..].Trim() : null;

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (TokenIn(Request) is not { } token) return AuthenticateResult.NoResult();
        if (await phones.Find(token, Context.RequestAborted) is not { } phone
            || await users.Find(phone.UserId, Context.RequestAborted) is not { } user)
            return AuthenticateResult.Fail("This phone is no longer connected.");

        var person = Authentication.PrincipalFor(user, phone.FromProvider);
        ((ClaimsIdentity)person.Identity!).AddClaim(new(Authentication.PhoneClaim, phone.Id));
        return AuthenticateResult.Success(new(person, Scheme));
    }
}
