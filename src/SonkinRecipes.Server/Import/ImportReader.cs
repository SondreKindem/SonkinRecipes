using SonkinRecipes.Core;
using SonkinRecipes.Reading;
using SonkinRecipes.Server.Data;

namespace SonkinRecipes.Server.Import;

/// <summary>Turns a link, a text or pictures into a recipe to check.</summary>
public sealed class ImportReader(PageFetcher pages, IPictureReader reader, AiReader ai, BuiltInModels models, IModelRunner runner, ReadingSettingsStore settings, ImportStore store, ImageStore images, ILogger<ImportReader> logger)
{
    const string NoText = "No text was found in the picture. Try one that is sharper or closer, or fill in the recipe yourself.";
    const string NoList = "No ingredient list was recognized, so the text is in the description.";
    const string AiFailed = "The AI model could not read this, so the light text recognition was used. ";

    /// <summary>Small print needs the pixels, but more than this only takes longer.</summary>
    const int ModelSide = 2100;

    readonly SemaphoreSlim _heavy = new(1);

    public Task Read(ImportDraft draft, CancellationToken cancel) => draft.Kind switch
    {
        // Somebody copied the page, and the clipboard only had its text.
        SourceKinds.Website when draft.Page is null && draft.Recipe.Source?.OriginalText is not null => ReadText(draft, cancel),
        SourceKinds.Website => ReadPage(draft, cancel),
        SourceKinds.Image => ReadPictures(draft, cancel),
        _ => ReadText(draft, cancel),
    };

    async Task ReadPage(ImportDraft draft, CancellationToken cancel)
    {
        var address = new Uri(draft.Recipe.Source!.Url!);
        using var page = draft.Page is { } copied ? PageFetcher.Copied(copied, address) : await pages.GetPage(address, cancel);
        WebRecipe.Result found;
        try
        {
            found = WebRecipe.Read(page, address);
        }
        catch (ImportException) when (draft.Page is not null)
        {
            throw new ImportException("There was no recipe in what you pasted. Open the page, copy all of it, and paste it here.");
        }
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
        else if (!recipe.HasStructure()) draft.Notice = NoList;
        Take(draft, recipe, source);
    }

    async Task ReadPictures(ImportDraft draft, CancellationToken cancel)
    {
        var mode = settings.Current.Mode;
        if (mode == ReadingModes.Off && draft.Seen is null)
        {
            draft.Notice = "Reading pictures is turned off on this server. Fill in the recipe with the picture beside you.";
            return;
        }

        var ids = draft.Recipe.Images!.Select(i => i.Id).ToList();
        List<byte[]> pictures = [];
        foreach (var image in draft.Recipe.Images!)
            pictures.Add(await File.ReadAllBytesAsync(images.Find(image.File)?.Path ?? throw new ImportException("The picture is no longer on the server."), cancel));

        // An app or a browser can have read the pictures already.
        var blocks = (draft.Seen ?? await ReadHere(pictures, cancel)).Zip(ids, PictureLayout.Blocks).SelectMany(b => b).ToList();

        var seen = blocks.SelectMany(b => b.Lines).ToList();
        var source = draft.Recipe.Source!;
        source.OriginalText = seen.Count == 0 ? null : string.Join("\n\n", blocks.Select(b => string.Join('\n', b.Lines.Select(l => l.Text))));

        var found = RecipeText.Read(blocks);
        if (mode == ReadingModes.BuiltInAi && BuiltInModel.Find(settings.Current.BuiltInModel) is { } model && !models.IsReady(model))
            draft.Notice = "The AI model has not been downloaded yet, so the light text recognition was used. ";
        else if (ReadingModes.UsesAi(mode) || mode == ReadingModes.BuiltInAi)
        {
            if (await (mode == ReadingModes.BuiltInAi ? TryBuiltIn(pictures, cancel) : TryAi(null, pictures, cancel)) is { } read)
            {
                draft.Checks = PictureChecks.Compare(read.Recipe, read.Unsure, seen);
                if (PictureChecks.MissesMost(read.Recipe, draft.Checks, found))
                {
                    read.Recipe.Ingredients = found.Recipe.Ingredients;
                    draft.Checks = PictureChecks.Of(found);
                    draft.Notice = "The AI model skipped much of the ingredient list, so the list comes from the light text recognition.";
                }
                else if (!read.Recipe.HasStructure()) draft.Notice = NoList;
                source.OriginalText = read.Text ?? source.OriginalText;
                Take(draft, read.Recipe, source);
                return;
            }
            draft.Notice = AiFailed;
        }

        Take(draft, found.Recipe, source);
        draft.Checks = PictureChecks.Of(found);
        if (seen.Count == 0) draft.Notice += NoText;
        else if (!found.Recipe.HasStructure()) draft.Notice += NoList;
    }

    async Task<List<SeenPicture>> ReadHere(List<byte[]> pictures, CancellationToken cancel)
    {
        await _heavy.WaitAsync(cancel);
        try
        {
            return await reader.Read(pictures, cancel);
        }
        finally
        {
            _heavy.Release();
        }
    }

    /// <summary>The AI's answer, or null when no AI is set up or it did not manage.</summary>
    async Task<AiReader.Answer?> TryAi(string? text, List<byte[]> pictures, CancellationToken cancel)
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

    /// <summary>The same with the model inside this server. It only copies text, and the text is sorted like any other.</summary>
    async Task<AiReader.Answer?> TryBuiltIn(List<byte[]> pictures, CancellationToken cancel)
    {
        await _heavy.WaitAsync(cancel);
        try
        {
            var text = await CopyText(settings.Current, pictures, cancel);
            return text == "" ? null : new(RecipeText.Read(text).Recipe, [], [], text);
        }
        catch (ImportException e)
        {
            logger.LogWarning(e, "The built-in AI model could not read an import: {Reason}", e.Message);
            return null;
        }
        finally
        {
            _heavy.Release();
        }
    }

    async Task<string> CopyText(ReadingSettings chosen, List<byte[]> pictures, CancellationToken cancel)
    {
        var model = BuiltInModel.Find(chosen.BuiltInModel);
        if (model is null || !models.IsReady(model)) throw new ImportException("The model has not been downloaded yet.");
        List<string> pages = [];
        foreach (var picture in pictures)
            pages.Add(CopiedText.Clean(await runner.Copy(models.PathOf(model.Text), models.PathOf(model.Vision), Pictures.Jpeg(picture, ModelSide), cancel)));
        return NorwegianLetters.RestoreText(string.Join("\n\n", pages));
    }

    /// <summary>Lets the built-in model read a small picture.</summary>
    public async Task<AiTestResult> TestBuiltIn(ReadingSettings chosen, CancellationToken cancel)
    {
        await _heavy.WaitAsync(cancel);
        try
        {
            var text = await CopyText(chosen, [await File.ReadAllBytesAsync(AiReader.TestPicture, cancel)], cancel);
            return text.Contains("250", StringComparison.Ordinal) ? new(true, "It works. The model read the test picture.") : new(false, "The model runs, but it could not read the test picture.");
        }
        catch (ImportException e)
        {
            return new(false, e.Message);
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
