using SonkinRecipes.Core;
using SonkinRecipes.Server.Data;

namespace SonkinRecipes.Server.Import;

/// <summary>Turns a link, a text or pictures into a recipe to check.</summary>
public sealed class ImportReader(PageFetcher pages, AiReader ai, ReadingSettingsStore settings, ImportStore store, ImageStore images, ILogger<ImportReader> logger)
{
    const string NoText = "No text was found in the picture. Try one that is sharper or closer, or fill in the recipe yourself.";
    const string AiFailed = "The AI model could not read this, so the light text recognition was used. ";

    readonly SemaphoreSlim _heavy = new(1);

    public Task Read(ImportDraft draft, CancellationToken cancel) => draft.Kind switch
    {
        SourceKinds.Website => ReadPage(draft, cancel),
        SourceKinds.Image => ReadPictures(draft, cancel),
        _ => ReadText(draft, cancel),
    };

    async Task ReadPage(ImportDraft draft, CancellationToken cancel)
    {
        var address = new Uri(draft.Recipe.Source!.Url!);
        using var page = await pages.GetPage(address, cancel);
        var found = WebRecipe.Read(page, address);
        var recipe = found.Recipe;

        if (!recipe.HasStructure())
        {
            if (await TryAi(found.Text, [], cancel) is { } read)
            {
                read.Recipe.Title = recipe.Title == "" ? read.Recipe.Title : recipe.Title;
                read.Recipe.Language ??= recipe.Language;
                Take(draft, read.Recipe, recipe.Source!);
                draft.Checks = read.Checks;
            }
            else
            {
                Take(draft, recipe, recipe.Source!);
                draft.Notice = "This page has no ingredient list we could recognize, so its text is in the description.";
            }
        }
        else Take(draft, recipe, recipe.Source!);

        foreach (var picture in found.Images.Take(3))
        {
            if (await pages.GetPicture(picture, ImageStore.MaxBytes, cancel) is not { } data
                || ImageStore.ExtensionOf(data) is null || !Pictures.IsPhoto(data)) continue;
            await store.AddPicture(draft, data, ImageRoles.Photo, picture.AbsoluteUri, cancel);
            break;
        }
    }

    async Task ReadText(ImportDraft draft, CancellationToken cancel)
    {
        var source = draft.Recipe.Source!;
        var recipe = RecipeText.Read(source.OriginalText!).Recipe;
        if (recipe is not { Ingredients: not null, Steps: not null } && await TryAi(source.OriginalText!, [], cancel) is { } read)
        {
            recipe = read.Recipe;
            draft.Checks = read.Checks;
        }
        else if (!recipe.HasStructure()) draft.Notice = "No ingredient list was recognized, so the text is in the description.";
        Take(draft, recipe, source);
    }

    async Task ReadPictures(ImportDraft draft, CancellationToken cancel)
    {
        var mode = settings.Current.Mode;
        if (mode == ReadingModes.Off)
        {
            draft.Notice = "Reading pictures is turned off on this server. Fill in the recipe with the picture beside you.";
            return;
        }

        var pictures = draft.Recipe.Images!.Select(i => (i.Id, Path: images.Find(i.File)?.Path)).Where(i => i.Path is not null).Select(i => (i.Id, i.Path!)).ToList();
        List<TextBlock> blocks;
        await _heavy.WaitAsync(cancel);
        try
        {
            blocks = (await TextRecognition.Read(pictures, cancel)).SelectMany(PictureLayout.Blocks).ToList();
        }
        finally
        {
            _heavy.Release();
        }

        var seen = blocks.SelectMany(b => b.Lines).ToList();
        var source = draft.Recipe.Source!;
        source.OriginalText = seen.Count == 0 ? null : string.Join("\n\n", blocks.Select(b => string.Join('\n', b.Lines.Select(l => l.Text))));

        var found = RecipeText.Read(blocks);
        if (ReadingModes.UsesAi(mode))
        {
            if (await TryAi(null, pictures.Select(p => p.Item2).ToList(), cancel) is { } read)
            {
                draft.Checks = PictureChecks.Compare(read.Recipe, read.Unsure, seen);
                if (PictureChecks.MissesMost(read.Recipe, draft.Checks, found))
                {
                    read.Recipe.Ingredients = found.Recipe.Ingredients;
                    draft.Checks = PictureChecks.Of(found);
                    draft.Notice = "The AI model skipped much of the ingredient list, so the list comes from the light text recognition.";
                }
                Take(draft, read.Recipe, source);
                return;
            }
            draft.Notice = AiFailed;
        }

        Take(draft, found.Recipe, source);
        draft.Checks = PictureChecks.Of(found);
        if (seen.Count == 0) draft.Notice += NoText;
        else if (!found.Recipe.HasStructure()) draft.Notice += "No ingredient list was recognized, so the text is in the description.";
    }

    /// <summary>The AI's answer, or null when no AI is set up or it did not manage.</summary>
    async Task<AiReader.Answer?> TryAi(string? text, List<string> pictures, CancellationToken cancel)
    {
        var chosen = settings.Current;
        if (!ReadingModes.UsesAi(chosen.Mode)) return null;
        await _heavy.WaitAsync(cancel);
        try
        {
            var answer = await ai.Read(chosen, text, pictures.Select(p => Pictures.Jpeg(p, 1600)).ToList(), cancel);
            return answer.Recipe.HasStructure() ? answer : null;
        }
        catch (ImportException e)
        {
            logger.LogWarning(e, "The AI model could not read an import: {Reason}", e.Message);
            return null;
        }
        finally
        {
            _heavy.Release();
        }
    }

    /// <summary>Puts what was read in the draft, and keeps what was handed in.</summary>
    static void Take(ImportDraft draft, Recipe read, RecipeSource source)
    {
        source.Kind = draft.Kind;
        source.ImportedAt = draft.Recipe.Source!.ImportedAt;
        read.Images = draft.Recipe.Images;
        read.Source = source;
        RecipeRules.Normalize(read);
        draft.Recipe = read;
    }
}
