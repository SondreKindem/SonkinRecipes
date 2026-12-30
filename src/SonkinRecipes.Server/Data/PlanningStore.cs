using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SonkinRecipes.Core;

namespace SonkinRecipes.Server.Data;

/// <summary>
/// Menus and planned weeks. They link to recipes and to each other, so every change runs in a transaction,
/// which SQLite only gives to one at a time. That way nothing can be deleted while something is linked to it.
/// </summary>
public sealed class PlanningStore(AppDb db, TimeProvider time)
{
    public async Task<List<MenuSummary>> ListMenus(CancellationToken cancel)
    {
        var menus = (await db.Menus.AsNoTracking().Select(m => m.Json).ToListAsync(cancel)).Select(Read<Menu>).ToList();
        var recipes = await RecipesOf(menus.SelectMany(m => m.Dishes()).Select(d => d.RecipeId), cancel);
        return menus.OrderByDescending(m => m.UpdatedAt)
            .Select(m => new MenuSummary(m.Id, m.Title,
                m.Dishes().Select(d => d.Text ?? recipes.GetValueOrDefault(d.RecipeId!)?.Title).OfType<string>().ToList(),
                m.Dishes().Select(d => recipes.GetValueOrDefault(d.RecipeId ?? "")).OfType<RecipeSummary>().Take(MenuSummary.MaxRecipes).ToList()))
            .ToList();
    }

    public async Task<Menu?> GetMenu(string id, CancellationToken cancel) =>
        await db.Menus.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id, cancel) is { } row ? Read<Menu>(row.Json) : null;

    public async Task<(SaveOutcome Outcome, Menu? Menu)> AddMenu(Menu menu, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        if (!await AllExist(menu.Dishes().Select(d => d.RecipeId), [], cancel)) return (SaveOutcome.LinkGone, null);

        menu.Id = Guid.CreateVersion7().ToString("n");
        menu.CreatedAt = menu.UpdatedAt = time.NowAfter(null);
        db.Menus.Add(new MenuRow { Id = menu.Id, Json = Write(menu) });
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        return (SaveOutcome.Saved, menu);
    }

    /// <summary>Replaces a menu. When its <see cref="Menu.UpdatedAt"/> is given and is not the stored version, nothing is saved.</summary>
    public async Task<(SaveOutcome Outcome, Menu? Menu)> UpdateMenu(string id, Menu menu, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        if (await db.Menus.FirstOrDefaultAsync(m => m.Id == id, cancel) is not { } row) return (SaveOutcome.NotFound, null);
        var stored = Read<Menu>(row.Json);
        if (menu.UpdatedAt is not null && menu.UpdatedAt != stored.UpdatedAt) return (SaveOutcome.Changed, null);
        if (!await AllExist(menu.Dishes().Select(d => d.RecipeId), [], cancel)) return (SaveOutcome.LinkGone, null);

        menu.Id = id;
        menu.CreatedAt = stored.CreatedAt;
        menu.UpdatedAt = time.NowAfter(stored.UpdatedAt);
        row.Json = Write(menu);
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        return (SaveOutcome.Saved, menu);
    }

    public async Task<bool> DeleteMenu(string id, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        if (await db.Menus.FirstOrDefaultAsync(m => m.Id == id, cancel) is not { } row) return false;
        var title = Read<Menu>(row.Json).Title;
        await ChangeWeeks(id, entry =>
        {
            if (entry.MenuId != id) return;
            entry.MenuId = null;
            entry.Text ??= title;
        }, cancel);
        db.Menus.Remove(row);
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        return true;
    }

    /// <summary>
    /// A week that nobody has planned anything in is empty, and has no <see cref="WeekPlan.UpdatedAt"/>.
    /// Returns null when the owner has not added this person.
    /// </summary>
    public async Task<WeekPlan?> GetWeek(string personId, string ownerId, DateOnly start, CancellationToken cancel)
    {
        if (!await MayPlan(personId, ownerId, cancel)) return null;
        var id = IdOf(start);
        return await db.Weeks.AsNoTracking().FirstOrDefaultAsync(w => w.OwnerId == ownerId && w.Id == id, cancel) is { } row
            ? Read<WeekPlan>(row.Json)
            : new WeekPlan { Id = id, StartDate = start };
    }

    /// <summary>Saves a week when its <see cref="WeekPlan.UpdatedAt"/> is the stored version, or null for a week that is not stored.</summary>
    public async Task<(SaveOutcome Outcome, WeekPlan? Week)> SaveWeek(string personId, string ownerId, WeekPlan week, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        if (!await MayPlan(personId, ownerId, cancel)) return (SaveOutcome.NotFound, null);
        week.Id = IdOf(week.StartDate);
        var row = await db.Weeks.FirstOrDefaultAsync(w => w.OwnerId == ownerId && w.Id == week.Id, cancel);
        var stored = row is null ? null : Read<WeekPlan>(row.Json);
        if (week.UpdatedAt != stored?.UpdatedAt) return (SaveOutcome.Changed, null);
        var entries = week.Entries ?? [];
        if (!await AllExist(entries.Select(e => e.RecipeId), entries.Select(e => e.MenuId), cancel)) return (SaveOutcome.LinkGone, null);

        week.UpdatedAt = time.NowAfter(stored?.UpdatedAt);
        week.CreatedAt = stored?.CreatedAt ?? week.UpdatedAt;
        if (row is null) db.Weeks.Add(row = new WeekRow { OwnerId = ownerId, Id = week.Id, Json = "" });
        row.Json = Write(week);
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        return (SaveOutcome.Saved, week);
    }

    public async Task<WeekSharing> GetSharing(string personId, CancellationToken cancel)
    {
        var shares = await db.WeekShares.AsNoTracking().Where(s => s.OwnerId == personId || s.MemberId == personId).ToListAsync(cancel);
        var members = shares.Where(s => s.OwnerId == personId).Select(s => s.MemberId).ToHashSet();
        var owners = shares.Where(s => s.MemberId == personId).Select(s => s.OwnerId).ToHashSet();
        var others = (await db.Users.AsNoTracking().Where(u => u.Id != personId).ToListAsync(cancel))
            .OrderBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(u => u.Id)
            .Select(u => (u.Id, Person: new WeekPerson(u.Id, u.Name, members.Contains(u.Id), u.PasswordHash is not null)))
            .ToList();
        return new(others.Select(o => o.Person).ToList(), others.Where(o => owners.Contains(o.Id)).Select(o => o.Person).ToList());
    }

    /// <summary>Lets someone see and change all of the owner's weeks and their shopping list. Returns false when there is nobody else with that id.</summary>
    public async Task<bool> Share(string ownerId, string memberId, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        if (ownerId == memberId || !await db.Users.AnyAsync(u => u.Id == memberId, cancel)) return false;
        if (await db.WeekShares.AnyAsync(s => s.OwnerId == ownerId && s.MemberId == memberId, cancel)) return true;
        db.WeekShares.Add(new() { OwnerId = ownerId, MemberId = memberId });
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        return true;
    }

    public Task StopSharing(string ownerId, string memberId, CancellationToken cancel) =>
        db.WeekShares.Where(s => s.OwnerId == ownerId && s.MemberId == memberId).ExecuteDeleteAsync(cancel);

    /// <summary>Whether someone can use the weeks and the shopping list of the owner.</summary>
    public async Task<bool> MayPlan(string personId, string ownerId, CancellationToken cancel) =>
        personId == ownerId || await db.WeekShares.AnyAsync(s => s.OwnerId == ownerId && s.MemberId == personId, cancel);

    /// <summary>
    /// Puts a recipe's title in place of every link to it, so old plans can still be read.
    /// The caller has a transaction open, and saves the changes.
    /// </summary>
    public async Task ReplaceRecipe(string id, string title, CancellationToken cancel)
    {
        foreach (var row in await db.Menus.Where(m => m.Json.Contains(id)).ToListAsync(cancel))
        {
            var menu = Read<Menu>(row.Json);
            foreach (var dish in menu.Dishes().Where(d => d.RecipeId == id))
            {
                dish.RecipeId = null;
                dish.Text ??= title;
            }
            menu.UpdatedAt = time.NowAfter(menu.UpdatedAt);
            row.Json = Write(menu);
        }
        await ChangeWeeks(id, entry =>
        {
            if (entry.RecipeId != id) return;
            entry.RecipeId = null;
            entry.Text ??= title;
        }, cancel);
    }

    async Task ChangeWeeks(string linkedId, Action<PlannedMeal> change, CancellationToken cancel)
    {
        foreach (var row in await db.Weeks.Where(w => w.Json.Contains(linkedId)).ToListAsync(cancel))
        {
            var week = Read<WeekPlan>(row.Json);
            week.Entries?.ForEach(change);
            week.UpdatedAt = time.NowAfter(week.UpdatedAt);
            row.Json = Write(week);
        }
    }

    async Task<bool> AllExist(IEnumerable<string?> recipeIds, IEnumerable<string?> menuIds, CancellationToken cancel)
    {
        var recipes = recipeIds.OfType<string>().Distinct().ToList();
        var menus = menuIds.OfType<string>().Distinct().ToList();
        return (recipes.Count == 0 || await db.Recipes.CountAsync(r => recipes.Contains(r.Id), cancel) == recipes.Count)
            && (menus.Count == 0 || await db.Menus.CountAsync(m => menus.Contains(m.Id), cancel) == menus.Count);
    }

    async Task<Dictionary<string, RecipeSummary>> RecipesOf(IEnumerable<string?> recipeIds, CancellationToken cancel)
    {
        var ids = recipeIds.OfType<string>().Distinct().ToList();
        if (ids.Count == 0) return [];
        var found = await db.Recipes.AsNoTracking().Where(r => ids.Contains(r.Id)).Select(r => r.Json).ToListAsync(cancel);
        return found.Select(Read<Recipe>).Select(RecipeStore.Summarize).ToDictionary(r => r.Id);
    }

    static string IdOf(DateOnly start) => $"week-{start:O}";

    static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, RecipeJson.Options)!;

    static string Write<T>(T value) => JsonSerializer.Serialize(value, RecipeJson.Options);
}
