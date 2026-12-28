using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using SonkinRecipes.Server.Data;
using SonkinRecipes.Server.Import;

namespace SonkinRecipes.Server.Auth;

public static class Authentication
{
    public const string AdminPolicy = "admin";
    public const string PhoneClaim = "phone";
    const string AnyScheme = "any";
    const string AdminClaim = "admin", MethodClaim = "method", ProviderMethod = "provider", PasswordMethod = "password";

    public static void AddSignIn(this IServiceCollection services)
    {
        services.AddSingleton<SignInSettingsStore>();
        services.AddSingleton<SetupCode>();
        services.AddScoped<UserStore>();
        services.AddScoped<PhoneStore>();
        services.AddSingleton<PhoneCodes>();
        services.AddSingleton<IConfigureOptions<OpenIdConnectOptions>, OidcOptions>();

        services.AddAuthentication(options =>
            {
                options.DefaultScheme = AnyScheme;
                options.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            })
            // Browsers have a cookie. The Android app sends its own token.
            .AddPolicyScheme(AnyScheme, null, options => options.ForwardDefaultSelector = http =>
                PhoneAuthentication.TokenIn(http.Request) is null ? CookieAuthenticationDefaults.AuthenticationScheme : PhoneAuthentication.Scheme)
            .AddScheme<AuthenticationSchemeOptions, PhoneAuthentication>(PhoneAuthentication.Scheme, null)
            .AddCookie(options =>
            {
                options.Cookie.Name = "sonkin-recipes";
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.ExpireTimeSpan = TimeSpan.FromDays(30);
                options.SlidingExpiration = true;
                // The apps show their own sign-in screen, so answer with a status instead of a redirect.
                options.Events.OnRedirectToLogin = context => Status(context, StatusCodes.Status401Unauthorized);
                options.Events.OnRedirectToAccessDenied = context => Status(context, StatusCodes.Status403Forbidden);
                options.Events.OnValidatePrincipal = CheckUser;
            })
            .AddOpenIdConnect(options =>
            {
                options.BackchannelHttpHandler = Connections.Handler();
                options.Events.OnRedirectToIdentityProvider = context =>
                {
                    var settings = context.HttpContext.RequestServices.GetRequiredService<SignInSettingsStore>().Current;
                    if (settings.PublicUrl is not null)
                        context.ProtocolMessage.RedirectUri = settings.PublicUrl + OidcOptions.CallbackPath;
                    return Task.CompletedTask;
                };
                options.Events.OnTicketReceived = AcceptProviderUser;
                options.Events.OnRemoteFailure = context =>
                {
                    Logger(context.HttpContext).LogWarning(context.Failure, "Sign-in through the login provider failed.");
                    context.Response.Redirect("/?signin=failed");
                    context.HandleResponse();
                    return Task.CompletedTask;
                };
            });

        services.AddAuthorizationBuilder().AddPolicy(AdminPolicy, policy => policy.RequireClaim(AdminClaim));

        static Task Status(RedirectContext<CookieAuthenticationOptions> context, int code)
        {
            context.Response.StatusCode = code;
            return Task.CompletedTask;
        }
    }

    public static ClaimsPrincipal PrincipalFor(UserRow user, bool fromProvider)
    {
        var identity = new ClaimsIdentity(
            [
                new(ClaimTypes.NameIdentifier, user.Id),
                new(ClaimTypes.Name, user.Name),
                new(MethodClaim, fromProvider ? ProviderMethod : PasswordMethod),
            ], CookieAuthenticationDefaults.AuthenticationScheme);
        if (user.IsAdmin) identity.AddClaim(new(AdminClaim, "true"));
        return new(identity);
    }

    public static bool IsAdmin(this ClaimsPrincipal user) => user.HasClaim(c => c.Type == AdminClaim);

    public static string UserId(this ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;

    /// <summary>The phone this request comes from, or null for a browser.</summary>
    public static string? PhoneId(this ClaimsPrincipal user) => user.FindFirstValue(PhoneClaim);

    public static bool CameFromProvider(this ClaimsPrincipal user) => user.HasClaim(MethodClaim, ProviderMethod);

    /// <summary>Looks the person up again on every request, so losing an account or admin rights takes effect at once.</summary>
    static async Task CheckUser(CookieValidatePrincipalContext context)
    {
        var id = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        var users = context.HttpContext.RequestServices.GetRequiredService<UserStore>();
        if (id is null || await users.Find(id, context.HttpContext.RequestAborted) is not { } user)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }
        context.ReplacePrincipal(PrincipalFor(user, context.Principal!.CameFromProvider()));
    }

    /// <summary>Swaps the provider's identity for an account on this server.</summary>
    static async Task AcceptProviderUser(TicketReceivedContext context)
    {
        var services = context.HttpContext.RequestServices;
        var settings = services.GetRequiredService<SignInSettingsStore>().Current;
        var person = context.Principal!;
        var groups = person.FindAll("groups").Select(c => c.Value).ToHashSet();

        if (settings.RequiredGroup is { } required && !groups.Contains(required))
        {
            Logger(context.HttpContext).LogInformation("Someone without the required group {Group} was turned away.", required);
            context.Response.Redirect("/?signin=denied");
            context.HandleResponse();
            return;
        }

        var subject = person.FindFirst("sub") ?? throw new InvalidOperationException("The login provider sent no user id.");
        var name = new[] { "name", "preferred_username", "email" }.Select(person.FindFirstValue).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
        var user = await services.GetRequiredService<UserStore>().SignInFromProvider(
            subject.Issuer, subject.Value, name ?? "New user",
            settings.AdminGroup is { } admins ? groups.Contains(admins) : null,
            context.HttpContext.RequestAborted);
        context.Principal = PrincipalFor(user, fromProvider: true);
        context.Properties!.IsPersistent = true;
    }

    static ILogger Logger(HttpContext context) =>
        context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("SonkinRecipes.SignIn");
}
