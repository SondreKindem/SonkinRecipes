namespace SonkinRecipes.Core;

// What the server and the apps send each other while a recipe is being imported.

public static class ImportStates
{
    public const string Working = "working";
    public const string Ready = "ready";
    public const string Failed = "failed";
}

public sealed record LinkImport(string Url);

public sealed record TextImport(string Text);

/// <summary>A page that somebody opened and copied themselves, because it does not let servers in.</summary>
/// <param name="Html">Null when the clipboard only had text.</param>
/// <param name="Url">Where it was opened, when that is known.</param>
public sealed record CopiedPage(string? Html, string? Text = null, string? Url = null);

/// <summary>An import on its way to becoming a recipe. Saving it turns it into one with the same id.</summary>
public sealed record ImportDraft
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = SourceKinds.Text;
    public string State { get; set; } = ImportStates.Working;

    /// <summary>Why it failed, in words for the person.</summary>
    public string? Error { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Something to know before checking, such as that a simpler way of reading had to be used.</summary>
    public string? Notice { get; set; }

    /// <summary>
    /// What was read. Until the import is ready it only holds what was handed in: the link, the text or the pictures.
    /// The title can be empty, because nothing is made up.
    /// </summary>
    public Recipe Recipe { get; set; } = new();
    public List<LineCheck> Checks { get; set; } = [];

    /// <summary>What the device read in the pictures. Only kept until the import is ready, and never sent back.</summary>
    public List<SeenPicture>? Seen { get; set; }

    /// <summary>The page as somebody copied it. Only kept while it is being read, and never sent back.</summary>
    public string? Page { get; set; }
}

/// <param name="Doubts">How many lines need a second look.</param>
public sealed record ImportSummary(string Id, string Kind, string State, string? Title, string? Url, DateTimeOffset CreatedAt,
    int Doubts = 0, string? CoverId = null, List<string>? Tags = null);

/// <summary>
/// Help for checking one ingredient line: what is doubtful about it, and where in a picture it was read.
/// Group and item are positions in the recipe's ingredients.
/// </summary>
public sealed record LineCheck(int Group, int Item, string? Message, PhotoArea? Area);

/// <summary>A part of a picture, as fractions of its width and height.</summary>
public sealed record PhotoArea(string ImageId, double X, double Y, double Width, double Height)
{
    /// <summary>The whole picture's width divided by its height.</summary>
    public double Shape { get; init; } = 1;

    public PhotoArea Join(PhotoArea other)
    {
        double left = Math.Min(X, other.X), top = Math.Min(Y, other.Y);
        return this with
        {
            X = left,
            Y = top,
            Width = Math.Max(X + Width, other.X + other.Width) - left,
            Height = Math.Max(Y + Height, other.Y + other.Height) - top,
        };
    }
}

/// <summary>How this server reads recipes from pictures.</summary>
public static class ReadingModes
{
    public const string Off = "off";

    /// <summary>Light text recognition inside the server itself.</summary>
    public const string Text = "text";

    /// <summary>A small AI model that this server downloads and runs itself.</summary>
    public const string BuiltInAi = "built-in-ai";

    /// <summary>An AI model that the admin runs, so pictures stay on their own machines.</summary>
    public const string LocalAi = "local-ai";

    /// <summary>An AI model from an outside service, which receives the pictures.</summary>
    public const string HostedAi = "hosted-ai";

    /// <summary>Whether an AI service at some address does the reading.</summary>
    public static bool UsesAi(string mode) => mode is LocalAi or HostedAi;
}

/// <summary>The part of the settings that everyone may see.</summary>
public sealed record ReadingInfo(string Mode, bool InBrowser);

/// <summary>Picture reading settings. The key only travels towards the server.</summary>
public sealed record ReadingSettings
{
    public string Mode { get; set; } = ReadingModes.Text;

    /// <summary>Lets browsers do the light text recognition themselves. Apps do so without being asked.</summary>
    public bool InBrowser { get; set; }

    /// <summary>Which of the models that the server can run itself.</summary>
    public string BuiltInModel { get; set; } = "small";

    /// <summary>Base address of an OpenAI-compatible API, such as http://ollama:11434/v1.</summary>
    public string? AiAddress { get; set; }
    public string? AiModel { get; set; }
    public string? AiKey { get; set; }
    public bool HasAiKey { get; set; }
}

public static class ModelStates
{
    public const string Absent = "absent";
    public const string Downloading = "downloading";
    public const string Ready = "ready";
}

/// <param name="Size">In bytes, like the part that has been downloaded.</param>
/// <param name="Error">Why the last download failed.</param>
public sealed record BuiltInModelInfo(string Id, string Name, long Size, double MemoryGb, string State, long Downloaded, string? Error);

/// <param name="CanRun">False when the server is not run from the Docker image and llama.cpp is not installed.</param>
/// <param name="MemoryGb">All the memory that the server may use.</param>
public sealed record BuiltInModelList(bool CanRun, double MemoryGb, List<BuiltInModelInfo> Models);

public sealed record AiTestResult(bool Works, string Message);
