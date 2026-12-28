using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SonkinRecipes.Core;
using SonkinRecipes.Server.Data;

namespace SonkinRecipes.Server.Import;

/// <summary>Imports waiting to be read or checked. Their pictures sit where the recipe will look for them.</summary>
public sealed class ImportStore(IDbContextFactory<AppDb> databases, ImageStore images, TimeProvider time)
{
    public async Task<List<ImportSummary>> List(CancellationToken cancel)
    {
        await using var db = await databases.CreateDbContextAsync(cancel);
        var rows = await db.Imports.AsNoTracking().OrderByDescending(i => i.CreatedAt).Select(i => i.Json).ToListAsync(cancel);
        return rows.Select(Read).Select(d => new ImportSummary(d.Id, d.Kind, d.State, d.Recipe.Title == "" ? null : d.Recipe.Title, d.Recipe.Source?.Url, d.CreatedAt,
            d.Checks.Count(c => c.Message is not null), d.Recipe.Cover()?.Id, d.Recipe.Tags)).ToList();
    }

    public async Task<ImportDraft?> Get(string id, CancellationToken cancel)
    {
        await using var db = await databases.CreateDbContextAsync(cancel);
        return await db.Imports.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id, cancel) is { } row ? Read(row.Json) : null;
    }

    public async Task<List<string>> Unfinished(CancellationToken cancel)
    {
        await using var db = await databases.CreateDbContextAsync(cancel);
        return await db.Imports.Where(i => i.State == ImportStates.Working).OrderBy(i => i.CreatedAt).Select(i => i.Id).ToListAsync(cancel);
    }

    /// <summary>Stores what was handed in, before anything is read, so a restart loses nothing.</summary>
    public async Task<ImportDraft> Add(string kind, RecipeSource source, IEnumerable<byte[]> pictures, CancellationToken cancel, List<SeenPicture>? seen = null, string? page = null)
    {
        var draft = new ImportDraft { Id = NewId(), Kind = kind, Seen = seen, Page = page, CreatedAt = time.GetUtcNow() };
        source.Kind = kind;
        source.ImportedAt = draft.CreatedAt;
        draft.Recipe.Source = source;
        try
        {
            foreach (var picture in pictures) await AddPicture(draft, picture, ImageRoles.Original, null, cancel);
            await using var db = await databases.CreateDbContextAsync(cancel);
            db.Imports.Add(new ImportRow { Id = draft.Id, State = draft.State, Json = Write(draft), CreatedAt = draft.CreatedAt.UtcDateTime });
            await db.SaveChangesAsync(cancel);
        }
        catch
        {
            images.DeleteAll(draft.Id);
            throw;
        }
        return draft;
    }

    /// <summary>Saves a picture's file and lists it in the draft. The draft itself is not stored yet.</summary>
    public async Task AddPicture(ImportDraft draft, byte[] data, string role, string? url, CancellationToken cancel)
    {
        var id = NewId();
        var file = await images.Save(draft.Id, id, data, ImageStore.ExtensionOf(data) ?? ".jpg", cancel);
        (draft.Recipe.Images ??= []).Add(new() { Id = id, File = file, Role = role, Url = url });
    }

    /// <summary>False when somebody removed the import in the meantime.</summary>
    public async Task<bool> Update(ImportDraft draft, CancellationToken cancel)
    {
        await using var db = await databases.CreateDbContextAsync(cancel);
        var json = Write(draft);
        return await db.Imports.Where(i => i.Id == draft.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(i => i.State, draft.State).SetProperty(i => i.Json, json), cancel) == 1;
    }

    public async Task<bool> Delete(string id, CancellationToken cancel)
    {
        await using var db = await databases.CreateDbContextAsync(cancel);
        if (await db.Imports.Where(i => i.Id == id).ExecuteDeleteAsync(cancel) == 0) return false;
        images.DeleteAll(id);
        return true;
    }

    static string NewId() => Guid.CreateVersion7().ToString("n");

    static ImportDraft Read(string json) => JsonSerializer.Deserialize<ImportDraft>(json, RecipeJson.Options)!;

    static string Write(ImportDraft draft) => JsonSerializer.Serialize(draft, RecipeJson.Options);
}
