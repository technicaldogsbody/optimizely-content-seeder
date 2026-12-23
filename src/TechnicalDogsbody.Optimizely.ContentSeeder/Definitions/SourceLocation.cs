namespace TechnicalDogsbody.Optimizely.ContentSeeder.Definitions;

/// <summary>
/// Where in source code a page, block or section was declared in a seed definition. It is captured automatically by the
/// compiler when the definition is written, and is used to point at the failing line when seeding fails.
/// </summary>
public readonly record struct SourceLocation(string? File, int Line)
{
    /// <summary>A location that was not captured, for example when a definition is built by reflection.</summary>
    public static SourceLocation Unknown => default;

    /// <summary>True when the file and line are both known.</summary>
    public bool IsKnown => !string.IsNullOrEmpty(File) && Line > 0;

    /// <summary>The location as <c>path:line</c>, or an empty string when unknown.</summary>
    public override string ToString() => IsKnown ? $"{File}:{Line}" : string.Empty;
}
