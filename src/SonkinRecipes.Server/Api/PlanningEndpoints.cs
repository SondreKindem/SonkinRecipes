using SonkinRecipes.Core;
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

        // A week goes by the date of its Monday, such as /api/weeks/2027-01-04.
        var weeks = routes.MapGroup("/api/weeks").RequireAuthorization();

        weeks.MapGet("/{start}", async (DateOnly start, PlanningStore store, CancellationToken cancel) =>
            Check(PlanningRules.Validate(new WeekPlan { StartDate = start })) ?? Results.Ok(await store.GetWeek(start, cancel)));

        // updatedAt must be the one that came with the week, so two people planning at once never lose each other's meals.
        weeks.MapPut("/{start}", async (DateOnly start, WeekPlan week, PlanningStore store, CancellationToken cancel) =>
        {
            week.StartDate = start;
            PlanningRules.Normalize(week);
            return Check(PlanningRules.Validate(week)) ?? Answer(await store.SaveWeek(week, cancel), "week");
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
