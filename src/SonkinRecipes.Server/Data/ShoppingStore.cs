using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SonkinRecipes.Core;

namespace SonkinRecipes.Server.Data;

/// <summary>
/// Everyone's shopping lists. Each change is about single items and is made to the newest list in a transaction,
/// so two people in the same shop can tick things off at once.
/// </summary>
public sealed class ShoppingStore(AppDb db, PlanningStore planning)
{
    /// <summary>Returns null when the owner has not added this person.</summary>
    public async Task<ShoppingList?> Get(string personId, string ownerId, CancellationToken cancel)
    {
        if (!await planning.MayPlan(personId, ownerId, cancel)) return null;
        return await db.ShoppingLists.AsNoTracking().FirstOrDefaultAsync(l => l.OwnerId == ownerId, cancel) is { } row ? Read(row) : new();
    }

    /// <summary>Changes the items and returns the new list, or null when the owner has not added this person.</summary>
    /// <param name="change">Returns false to leave the list as it was.</param>
    public async Task<ShoppingList?> Change(string personId, string ownerId, Func<List<ShoppingItem>, bool> change, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        if (!await planning.MayPlan(personId, ownerId, cancel)) return null;
        var row = await db.ShoppingLists.FirstOrDefaultAsync(l => l.OwnerId == ownerId, cancel);
        var list = row is null ? new() : Read(row);
        if (!change(list.Items)) return list;

        if (row is null) db.ShoppingLists.Add(row = new() { OwnerId = ownerId, Json = "" });
        row.Json = JsonSerializer.Serialize(list, RecipeJson.Options);
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        return list;
    }

    static ShoppingList Read(ShoppingListRow row) => JsonSerializer.Deserialize<ShoppingList>(row.Json, RecipeJson.Options)!;
}
