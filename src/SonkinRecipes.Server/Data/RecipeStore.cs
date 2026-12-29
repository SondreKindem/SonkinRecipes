using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SonkinRecipes.Core;

namespace SonkinRecipes.Server.Data;

/// <summary>LinkGone means that it links to something that has been deleted.</summary>
public enum SaveOutcome { Saved, NotFound, Changed, LinkGone }

public sealed class RecipeStore(AppDb db, ImageStore images, PlanningStore planning, TimeProvider time)
{
    /// <summary>The recipes that fit, with the ones this person has starred first and the last changed first among each.</summary>
    public async Task<List<RecipeSummary>> List(string personId, string? search, string? tag, CancellationToken cancel)
    {
        var rows = db.Recipes.AsNoTracking();
        foreach (var word in (search ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
            rows = rows.Where(r => r.SearchText.Contains(word));

        var found = await rows.OrderByDescending(r => r.UpdatedAt).Select(r => r.Json).ToListAsync(cancel);
        return found.Select(Read)
            .Where(r => string.IsNullOrWhiteSpace(tag) || r.Tags?.Contains(tag.Trim(), StringComparer.OrdinalIgnoreCase) == true)
            .Select(Summarize)
            .Select(WithStar(await StarsOf(personId, cancel)))
            .OrderByDescending(r => r.Starred)
            .ToList();
    }

    /// <summary>The recipes with these ids. Ids that do not exist are passed over.</summary>
    public async Task<List<RecipeSummary>> ListByIds(string personId, IReadOnlyCollection<string> ids, CancellationToken cancel)
    {
        var found = await db.Recipes.AsNoTracking().Where(r => ids.Contains(r.Id)).Select(r => r.Json).ToListAsync(cancel);
        return found.Select(Read).Select(Summarize).Select(WithStar(await StarsOf(personId, cancel))).ToList();
    }

    /// <summary>Stars a recipe for one person. Returns false when there is no such recipe.</summary>
    public async Task<bool> Star(string personId, string id, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        if (!await db.Recipes.AnyAsync(r => r.Id == id, cancel)) return false;
        if (await db.Stars.AnyAsync(s => s.UserId == personId && s.RecipeId == id, cancel)) return true;
        db.Stars.Add(new() { UserId = personId, RecipeId = id });
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        return true;
    }

    public Task Unstar(string personId, string id, CancellationToken cancel) =>
        db.Stars.Where(s => s.UserId == personId && s.RecipeId == id).ExecuteDeleteAsync(cancel);

    public async Task<Recipe?> Get(string id, CancellationToken cancel)
    {
        var row = await db.Recipes.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancel);
        return row is null ? null : Read(row.Json);
    }

    /// <param name="id">The id of the import it comes from, whose pictures are already stored under it.</param>
    public async Task<Recipe> Add(Recipe recipe, CancellationToken cancel, string? id = null)
    {
        recipe.Id = id ?? Guid.CreateVersion7().ToString("n");
        recipe.CreatedAt = recipe.UpdatedAt = time.NowAfter(null);
        recipe.Source ??= new RecipeSource { Kind = SourceKinds.Manual };
        recipe.Color = await NextColor(cancel);
        db.Recipes.Add(new RecipeRow
        {
            Id = recipe.Id,
            Json = Write(recipe),
            SearchText = SearchTextOf(recipe),
            UpdatedAt = recipe.UpdatedAt.Value.UtcDateTime,
        });
        await db.SaveChangesAsync(cancel);
        return recipe;
    }

    /// <summary>
    /// Changes a recipe. When <paramref name="basedOn"/> is given and is not the stored version, nothing is saved.
    /// </summary>
    public async Task<(SaveOutcome Outcome, Recipe? Recipe)> Update(
        string id, DateTimeOffset? basedOn, Func<Recipe, Recipe> change, CancellationToken cancel)
    {
        var row = await db.Recipes.FirstOrDefaultAsync(r => r.Id == id, cancel);
        if (row is null) return (SaveOutcome.NotFound, null);

        var stored = Read(row.Json);
        if (basedOn is not null && basedOn != stored.UpdatedAt) return (SaveOutcome.Changed, null);

        var (createdAt, previous, color) = (stored.CreatedAt, stored.UpdatedAt, stored.Color);
        var recipe = change(stored);
        recipe.Id = id;
        recipe.CreatedAt = createdAt;
        recipe.Color = color;
        recipe.UpdatedAt = time.NowAfter(previous);

        row.Json = Write(recipe);
        row.SearchText = SearchTextOf(recipe);
        row.UpdatedAt = recipe.UpdatedAt.Value.UtcDateTime;
        try
        {
            await db.SaveChangesAsync(cancel);
        }
        catch (DbUpdateConcurrencyException)
        {
            return (SaveOutcome.Changed, null);
        }
        return (SaveOutcome.Saved, recipe);
    }

    public async Task<bool> Delete(string id, CancellationToken cancel)
    {
        await using (var transaction = await db.Database.BeginTransactionAsync(cancel))
        {
            if (await Get(id, cancel) is not { } recipe) return false;
            await planning.ReplaceRecipe(id, recipe.Title, cancel);
            await db.SaveChangesAsync(cancel);
            await db.Recipes.Where(r => r.Id == id).ExecuteDeleteAsync(cancel);
            await transaction.CommitAsync(cancel);
        }
        images.DeleteAll(id);
        return true;
    }

    async Task<HashSet<string>> StarsOf(string personId, CancellationToken cancel) =>
        await db.Stars.Where(s => s.UserId == personId).Select(s => s.RecipeId).ToHashSetAsync(cancel);

    static Func<RecipeSummary, RecipeSummary> WithStar(HashSet<string> starred) => r => r with { Starred = starred.Contains(r.Id) };

    async Task<string> NextColor(CancellationToken cancel)
    {
        // Enough to meet every colour, however they are spread, without reading a large collection.
        var newest = await db.Recipes.AsNoTracking().OrderByDescending(r => r.UpdatedAt).Take(30).Select(r => r.Json).ToListAsync(cancel);
        return RecipeColors.Next(newest.Select(r => Read(r).Color));
    }

    static Recipe Read(string json) => JsonSerializer.Deserialize<Recipe>(json, RecipeJson.Options)!;

    static string Write(Recipe recipe) => JsonSerializer.Serialize(recipe, RecipeJson.Options);

    static string SearchTextOf(Recipe r) => string.Join('\n', new[] { r.Title, r.Description, r.Notes, r.Source?.Name, r.Source?.Author }
        .Concat(r.Tags ?? [])
        .Concat((r.Ingredients ?? []).SelectMany(g => g.Items).Select(i => i.Text))
        .Where(t => !string.IsNullOrEmpty(t))).ToLowerInvariant();

    internal static RecipeSummary Summarize(Recipe r)
    {
        var snippet = r.Description
            ?? string.Join(", ", (r.Ingredients ?? []).SelectMany(g => g.Items).Select(i => i.Item ?? i.Text).Take(8));
        if (snippet.Length > 300) snippet = snippet[..300];
        return new(r.Id, r.Title, snippet == "" ? null : snippet, r.Cover()?.Id,
            r.TotalMinutes ?? (r.PrepMinutes + r.CookMinutes) ?? r.CookMinutes ?? r.PrepMinutes,
            r.Servings, r.Tags ?? [], !r.HasStructure(), r.Color, Language: RecipeLanguage.Of(r));
    }
}
