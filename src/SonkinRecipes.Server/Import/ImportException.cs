namespace SonkinRecipes.Server.Import;

/// <summary>An import that cannot go on, with a message for the person who started it.</summary>
public sealed class ImportException(string message, Exception? inner = null) : Exception(message, inner);
