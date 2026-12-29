using SonkinRecipes.Core;

namespace SonkinRecipes.UI;

/// <summary>Who is signed in, shared by all screens.</summary>
public sealed class SessionState
{
    readonly RecipeApi _api;

    public SessionState(RecipeApi api)
    {
        _api = api;
        api.SignedOut += () =>
        {
            if (Current?.User is null) return;
            Current = Current with { User = null };
            Changed?.Invoke();
        };
    }

    public Session? Current { get; private set; }

    /// <summary>What the website is called.</summary>
    public string SiteName => Current?.SiteName ?? SiteSettings.DefaultName;

    public event Action? Changed;

    public async Task Refresh()
    {
        Current = await _api.GetSession();
        Changed?.Invoke();
    }
}
