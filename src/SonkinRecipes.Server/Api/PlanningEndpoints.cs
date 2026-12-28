using System.Security.Claims;
using SonkinRecipes.Core;
using SonkinRecipes.Server.Auth;
using SonkinRecipes.Server.Data;

namespace SonkinRecipes.Server.Api;

public static class PlanningEndpoints
{
    public static void MapPlanning(this IEndpointRouteBuilder routes)
    {
        var menus = routes.MapGroup("/api/menus").RequireAuthorization();

        menus.MapGet("/", (PlanningStore store, CancellationToken cancel) => store.ListMenus(cancel));

        menus.MapGet("/{id}", async (string id, PlanningStore store, CancellationToken cancel) =>
            await store.GetMenu(id, cancel) is { } menu ? Results.Ok(menu) : Results.NotFound());

        menus.MapPost("/", async (Menu menu, PlanningStore store, CancellationToken cancel) =>
        {
            PlanningRules.Normalize(menu);
            return Check(PlanningRules.Validate(menu)) ?? Answer(await store.AddMenu(menu, cancel), "menu");
        });

        // updatedAt says which version the change was made from; leave it out to overwrite.
        menus.MapPut("/{id}", async (string id, Menu menu, PlanningStore store, CancellationToken cancel) =>
        {
            PlanningRules.Normalize(menu);
            return Check(PlanningRules.Validate(menu)) ?? Answer(await store.UpdateMenu(id, menu, cancel), "menu");
        });

        menus.MapDelete("/{id}", async (string id, PlanningStore store, CancellationToken cancel) =>
            await store.DeleteMenu(id, cancel) ? Results.NoContent() : Results.NotFound());

        // A week goes by the date of its Monday, such as /api/weeks/2027-01-04. It is the person's own, unless "of" has the id
        // of someone who has added them. A plan they are not in answers the same as one that does not exist.
        var weeks = routes.MapGroup("/api/weeks").RequireAuthorization();

        weeks.MapGet("/{start}", async (DateOnly start, string? of, ClaimsPrincipal person, PlanningStore store, CancellationToken cancel) =>
            Check(PlanningRules.Validate(new WeekPlan { StartDate = start }))
            ?? (await store.GetWeek(person.UserId(), of ?? person.UserId(), start, cancel) is { } week ? Results.Ok(week) : Results.NotFound()));

        // updatedAt must be the one that came with the week, so two people planning at once never lose each other's meals.
        weeks.MapPut("/{start}", async (DateOnly start, string? of, WeekPlan week, ClaimsPrincipal person, PlanningStore store, CancellationToken cancel) =>
        {
            week.StartDate = start;
            PlanningRules.Normalize(week);
            return Check(PlanningRules.Validate(week)) ?? Answer(await store.SaveWeek(person.UserId(), of ?? person.UserId(), week, cancel), "week");
        });

        var sharing = routes.MapGroup("/api/week-sharing").RequireAuthorization();

        sharing.MapGet("/", (ClaimsPrincipal person, PlanningStore store, CancellationToken cancel) => store.GetSharing(person.UserId(), cancel));

        // Only ever about the person's own weeks, so nobody can let themselves in.
        sharing.MapPut("/people/{id}", async (string id, ClaimsPrincipal person, PlanningStore store, CancellationToken cancel) =>
            await store.Share(person.UserId(), id, cancel) ? Results.NoContent() : Results.NotFound());

        sharing.MapDelete("/people/{id}", async (string id, ClaimsPrincipal person, PlanningStore store, CancellationToken cancel) =>
        {
            await store.StopSharing(person.UserId(), id, cancel);
            return Results.NoContent();
        });

        // Leaves someone else's plan.
        sharing.MapDelete("/owners/{id}", async (string id, ClaimsPrincipal person, PlanningStore store, CancellationToken cancel) =>
        {
            await store.StopSharing(id, person.UserId(), cancel);
            return Results.NoContent();
        });
    }

    static IResult? Check(List<string> errors) => errors.Count == 0 ? null : Results.BadRequest(new ApiProblem(string.Join(' ', errors)));

    static IResult Answer<T>((SaveOutcome Outcome, T? Saved) result, string what) => result.Outcome switch
    {
        SaveOutcome.Saved => Results.Ok(result.Saved),
        SaveOutcome.NotFound => Results.NotFound(),
        SaveOutcome.LinkGone => Results.BadRequest(new ApiProblem("Someone has deleted a recipe or menu that you chose. Choose another one.")),
        _ => Results.Conflict(new ApiProblem($"Someone else changed this {what} while you had it open.")),
    };
}
