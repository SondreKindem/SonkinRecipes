using Microsoft.JSInterop;
using SonkinRecipes.Core;

namespace SonkinRecipes.UI;

/// <summary>The units that recipes are shown in. This browser or phone remembers it.</summary>
public sealed class UnitChoice(IJSRuntime js)
{
    const string Key = "units";

    public UnitSystem System { get; private set; }

    public async Task Load()
    {
        try
        {
            System = Enum.TryParse<UnitSystem>(await js.InvokeAsync<string?>("localStorage.getItem", Key), out var system) && Enum.IsDefined(system) ? system : UnitSystem.AsWritten;
        }
        catch (JSException)
        {
            // Some browsers are set to remember nothing, and then it lasts until the page is closed.
        }
    }

    public async Task Choose(UnitSystem system)
    {
        System = system;
        try
        {
            await js.InvokeVoidAsync("localStorage.setItem", Key, system.ToString());
        }
        catch (JSException)
        {
        }
    }
}
