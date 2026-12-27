using Android.App;
using Android.Content;
using Android.Content.PM;
using SonkinRecipes.Core;

namespace SonkinRecipes.App;

/// <summary>Where the browser comes back to after signing in.</summary>
[Activity(NoHistory = true, LaunchMode = LaunchMode.SingleTop, Exported = true)]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable], DataScheme = AppLinks.Scheme, DataHost = AppLinks.SignedInHost)]
public class SignInCallback : WebAuthenticatorCallbackActivity;
