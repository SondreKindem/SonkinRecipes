using System.Security.Claims;
using SonkinRecipes.Core;
using SonkinRecipes.Server.Auth;
using SonkinRecipes.Server.Data;

namespace SonkinRecipes.Server.Api;

public static class RecipeEndpoints
{
    const string ChangedMessage = "Someone else changed this recipe while you had it open.";

    public static void MapRecipes(this IEndpointRouteBuilder routes)
    {
        var recipes = routes.MapGroup("/api/recipes").RequireAuthorization();

        // With one or more id, only those recipes.
        recipes.MapGet("/", (ClaimsPrincipal person, RecipeStore store, string? q, string? tag, string[] id, CancellationToken cancel) =>
            id.Length > 0 ? store.ListByIds(person.UserId(), id, cancel) : store.List(person.UserId(), q, tag, cancel));

        recipes.MapGet("/{id}", async (string id, RecipeStore store, CancellationToken cancel) =>
            await store.Get(id, cancel) is { } recipe ? Results.Ok(recipe) : Results.NotFound());

        recipes.MapPost("/", async (Recipe recipe, RecipeStore store, CancellationToken cancel) =>
        {
            // The server alone decides which files a recipe has.
            recipe.Images?.RemoveAll(i => i is null);
            foreach (var image in recipe.Images ?? []) image.File = null;
            recipe.Images?.RemoveAll(i => i.Url is null);
            if (Check(recipe) is { } problem) return problem;
            var saved = await store.Add(recipe, cancel);
            return Results.Created($"/api/recipes/{saved.Id}", saved);
        });

        // Images have endpoints of their own, so the list in the request is ignored here.
        // updatedAt says which version the change was made from; leave it out to overwrite.
        recipes.MapPut("/{id}", async (string id, Recipe recipe, RecipeStore store, CancellationToken cancel) =>
        {
            if (await store.Get(id, cancel) is not { } stored) return Results.NotFound();
            recipe.Images = stored.Images;
            if (Check(recipe) is { } problem) return problem;
            return Answer(await store.Update(id, recipe.UpdatedAt, current =>
            {
                recipe.Images = current.Images;
                recipe.Source ??= current.Source;
                return recipe;
            }, cancel));
        });

        recipes.MapDelete("/{id}", async (string id, RecipeStore store, CancellationToken cancel) =>
            await store.Delete(id, cancel) ? Results.NoContent() : Results.NotFound());

        // A star only counts for the person who sets it, and does not change the recipe.
        recipes.MapPut("/{id}/star", async (string id, ClaimsPrincipal person, RecipeStore store, CancellationToken cancel) =>
            await store.Star(person.UserId(), id, cancel) ? Results.NoContent() : Results.NotFound());

        recipes.MapDelete("/{id}/star", async (string id, ClaimsPrincipal person, RecipeStore store, CancellationToken cancel) =>
        {
            await store.Unstar(person.UserId(), id, cancel);
            return Results.NoContent();
        });

        // The request body is the image file itself.
        recipes.MapPost("/{id}/images", async (
            string id, string? role, HttpRequest request, RecipeStore store, ImageStore images, CancellationToken cancel) =>
        {
            if (role is not (null or ImageRoles.Photo or ImageRoles.Original))
                return Problem("An image can only be a photo or an original.");
            if (await store.Get(id, cancel) is null) return Results.NotFound();

            using var body = new MemoryStream();
            await request.Body.CopyToAsync(body, cancel);
            var data = body.ToArray();
            if (ImageStore.ExtensionOf(data) is not { } extension)
                return Problem("That file is not a JPEG, PNG, WebP or GIF image.");

            var imageId = Guid.CreateVersion7().ToString("n");
            var file = await images.Save(id, imageId, data, extension, cancel);
            var result = await store.Update(id, null, recipe =>
            {
                (recipe.Images ??= []).Add(new RecipeImage { Id = imageId, File = file, Role = role });
                return recipe;
            }, cancel);
            if (result.Outcome != SaveOutcome.Saved) images.Delete(file);
            return Answer(result);
        }).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(ImageStore.MaxBytes));

        recipes.MapGet("/{id}/images/{imageId}", async (
            string id, string imageId, HttpResponse response, RecipeStore store, ImageStore images, CancellationToken cancel) =>
        {
            var image = (await store.Get(id, cancel))?.Images?.FirstOrDefault(i => i.Id == imageId);
            if (images.Find(image?.File) is not { } file) return Results.NotFound();
            // A new picture always gets a new id, so a copy never goes stale.
            response.Headers.CacheControl = "private, max-age=31536000, immutable";
            return Results.File(file.Path, file.ContentType);
        });

        recipes.MapDelete("/{id}/images/{imageId}", async (
            string id, string imageId, RecipeStore store, ImageStore images, CancellationToken cancel) =>
        {
            string? file = null;
            var result = await store.Update(id, null, recipe =>
            {
                file = recipe.Images?.FirstOrDefault(i => i.Id == imageId)?.File;
                recipe.Images?.RemoveAll(i => i.Id == imageId);
                foreach (var step in (recipe.Steps ?? []).SelectMany(g => g.Items)) step.ImageIds?.Remove(imageId);
                RecipeRules.Normalize(recipe);
                return recipe;
            }, cancel);
            if (result.Outcome == SaveOutcome.Saved) images.Delete(file);
            return Answer(result);
        });
    }

    static IResult? Check(Recipe recipe)
    {
        RecipeRules.Normalize(recipe);
        var errors = RecipeRules.Validate(recipe);
        return errors.Count == 0 ? null : Problem(string.Join(' ', errors));
    }

    static IResult Problem(string message) => Results.BadRequest(new ApiProblem(message));

    static IResult Answer((SaveOutcome Outcome, Recipe? Recipe) result) => result.Outcome switch
    {
        SaveOutcome.Saved => Results.Ok(result.Recipe),
        SaveOutcome.NotFound => Results.NotFound(),
        _ => Results.Conflict(new ApiProblem(ChangedMessage)),
    };
}
