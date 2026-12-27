namespace SonkinRecipes.Server.Data;

/// <summary>The one folder that holds everything worth backing up.</summary>
public sealed class DataFolder
{
    public DataFolder(IConfiguration configuration)
    {
        Root = Path.GetFullPath(configuration["DataPath"] ?? "data");
        Directory.CreateDirectory(Images);
        Directory.CreateDirectory(Keys);
    }

    public string Root { get; }
    public string Database => Path.Combine(Root, "recipes.db");
    public string Images => Path.Combine(Root, "images");
    public string Keys => Path.Combine(Root, "keys");
}
