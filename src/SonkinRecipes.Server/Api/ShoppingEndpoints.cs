using System.Security.Claims;
using SonkinRecipes.Core;
using SonkinRecipes.Server.Auth;
using SonkinRecipes.Server.Data;

namespace SonkinRecipes.Server.Api;

public static class ShoppingEndpoints
{
    /// <summary>
    /// The list is the person's own, unless "of" has the id of someone who has added them to their weeks.
    /// Every change answers with the whole list as it is afterwards.
    /// </summary>
    public static void MapShopping(this IEndpointRouteBuilder routes)
    {
        var shopping = routes.MapGroup("/api/shopping").RequireAuthorization();

        shopping.MapGet("/", async (string? of, ClaimsPrincipal person, ShoppingStore store, CancellationToken cancel) =>
            Answer(await store.Get(person.UserId(), of ?? person.UserId(), cancel)));

        shopping.MapPost("/items", async (List<ShoppingItem> items, string? of, ClaimsPrincipal person, ShoppingStore store, CancellationToken cancel) =>
        {
            ShoppingRules.Normalize(items);
            if (ShoppingRules.Validate(items) is { Count: > 0 } errors) return Problem(string.Join(' ', errors));
            foreach (var item in items) (item.Id, item.Done) = (Guid.CreateVersion7().ToString("n"), false);

            var full = false;
            var list = await store.Change(person.UserId(), of ?? person.UserId(), there =>
            {
                full = there.Count + items.Count > ShoppingRules.MaxItems;
                if (!full) there.AddRange(items);
                return !full;
            }, cancel);
            return full ? Problem("The shopping list is full. Remove something from it first.") : Answer(list);
        });

        shopping.MapPost("/tick", async (ShoppingTick tick, string? of, ClaimsPrincipal person, ShoppingStore store, CancellationToken cancel) =>
        {
            var ids = (tick.Ids ?? []).ToHashSet();
            return Answer(await store.Change(person.UserId(), of ?? person.UserId(), there =>
            {
                foreach (var item in there.Where(i => ids.Contains(i.Id))) item.Done = tick.Done;
                return true;
            }, cancel));
        });

        shopping.MapPost("/remove", async (ShoppingRemoval removal, string? of, ClaimsPrincipal person, ShoppingStore store, CancellationToken cancel) =>
        {
            var ids = (removal.Ids ?? []).ToHashSet();
            return Answer(await store.Change(person.UserId(), of ?? person.UserId(), there => there.RemoveAll(i => ids.Contains(i.Id)) > 0, cancel));
        });
    }

    static IResult Answer(ShoppingList? list) => list is null ? Results.NotFound() : Results.Ok(list);

    static IResult Problem(string message) => Results.BadRequest(new ApiProblem(message));
}
