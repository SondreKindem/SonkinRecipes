using Microsoft.JSInterop;
using SonkinRecipes.Core;

namespace SonkinRecipes.UI;

/// <summary>
/// Whose weeks are on the screen: the person's own, or those of someone who has added them. This browser or phone
/// remembers it, so someone who always plans in another person's weeks does not have to choose them each time.
/// </summary>
public sealed class WeekChoice(RecipeApi api, IJSRuntime js)
{
    const string Key = "week-owner";

    /// <summary>Null when the server is too old to know about sharing.</summary>
    public WeekSharing? Sharing { get; private set; }

    /// <summary>Null for the person's own weeks.</summary>
    public WeekPerson? Owner { get; private set; }

    public IReadOnlyList<WeekPerson> Owners => Sharing?.Owners ?? [];

    /// <summary>Asks the server again, and goes back to the person's own weeks if the chosen ones are no longer shared.</summary>
    public async Task Load()
    {
        Sharing = await api.GetWeekSharing();
        string? chosen = null;
        try
        {
            chosen = await js.InvokeAsync<string?>("localStorage.getItem", Key);
        }
        catch (JSException)
        {
            // Some browsers are set to remember nothing.
            chosen = Owner?.Id;
        }
        Owner = Owners.FirstOrDefault(o => o.Id == chosen);
    }

    public async Task Choose(WeekPerson? owner)
    {
        Owner = owner;
        try
        {
            if (owner is null) await js.InvokeVoidAsync("localStorage.removeItem", Key);
            else await js.InvokeVoidAsync("localStorage.setItem", Key, owner.Id);
        }
        catch (JSException)
        {
        }
    }
}
