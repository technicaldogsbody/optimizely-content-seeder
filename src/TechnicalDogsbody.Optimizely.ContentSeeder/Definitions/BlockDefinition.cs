using System.Runtime.CompilerServices;
using TechnicalDogsbody.Optimizely.ContentSeeder.Options;

namespace TechnicalDogsbody.Optimizely.ContentSeeder.Definitions;

/// <summary>
/// Specifies a shared block to be created and optionally configured.
/// All blocks in SeedTree.Blocks are created before any page nodes.
/// </summary>
public sealed class BlockDefinition
{
    /// <summary>Stable unique identifier within the SeedTree. Referenced by ContentAreaAssignment.BlockIds.</summary>
    public string Id { get; }

    /// <summary>CLR type of the block content type, as the CMS defines it.</summary>
    public Type Type { get; }

    /// <summary>
    /// Optional callback invoked with (blockInstance, 0) after PopulateAsync and before save.
    /// Use for fixed overrides on specific block instances.
    /// </summary>
    public Action<object, int>? Configure { get; }

    /// <summary>
    /// Explicit per-property image dimensions. Key is the property name (e.g. "BackgroundImage");
    /// value is (Width, Height) in pixels.
    /// Only <see cref="EPiServer.Core.ContentReference"/> properties listed here will have a
    /// media asset created. Unlisted properties are left null.
    /// </summary>
    public IReadOnlyDictionary<string, (int Width, int Height)>? ImageSizes { get; }

    /// <summary>
    /// Which image source each image property uses, keyed by property name (see <see cref="ImageProvider"/>). A property in
    /// <see cref="ImageSizes"/> with no entry here uses the configured default (<c>ContentSeeder:ImageProvider</c>).
    /// </summary>
    public IReadOnlyDictionary<string, ImageProvider>? ImageProviders { get; }

    /// <summary>
    /// Where video properties get their value, keyed by property name (see <see cref="VideoSource"/>).
    /// Empty when none are declared.
    /// </summary>
    public IReadOnlyDictionary<string, VideoSource> Videos { get; }

    /// <summary>
    /// The named rule set this block uses (see <c>ForContentType&lt;T&gt;(name, ...)</c>), or null for the default rules.
    /// </summary>
    public string? Instance { get; }

    /// <summary>
    /// Content areas of this block to fill with other shared blocks (by block ID) and keyed pages (by <c>key</c>).
    /// Applied once every block and page exists, so an area can hold a block declared after it or a page. Empty when none are declared.
    /// </summary>
    public IReadOnlyList<ContentAreaAssignment> ContentAreaAssignments { get; }

    /// <summary>
    /// Content reference properties of this block to point at other seeded content: a page's <c>key</c> or a block's id.
    /// A property of type <c>IList&lt;ContentReference&gt;</c>, such as categories, takes every reference made to it.
    /// Applied once every block and page exists. Empty when none are declared.
    /// </summary>
    public IReadOnlyList<ContentReferenceAssignment> References { get; }

    /// <summary>Where this block was declared in the seed definition's source, used to point at it when seeding fails.</summary>
    public SourceLocation Source { get; internal init; }

    /// <summary>
    /// Declares a shared block: its id, its content type, and optional configuration, image sizes and videos.
    /// </summary>
    public BlockDefinition(
        string id,
        Type type,
        Action<object, int>? configure = null,
        IReadOnlyDictionary<string, (int Width, int Height)>? imageSizes = null,
        IReadOnlyDictionary<string, VideoSource>? videos = null,
        string? instance = null,
        IReadOnlyDictionary<string, ImageProvider>? imageProviders = null,
        IReadOnlyList<ContentAreaAssignment>? contentAreaAssignments = null,
        IReadOnlyList<ContentReferenceAssignment>? references = null,
        [CallerFilePath] string? sourceFile = null,
        [CallerLineNumber] int sourceLine = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(type);
        Id = id;
        Type = type;
        Configure = configure;
        ImageSizes = imageSizes;
        ImageProviders = ImageSet.Merge(imageSizes, imageProviders);
        Videos = videos ?? new Dictionary<string, VideoSource>();
        Instance = DefinitionInstance.Normalise(instance);
        ContentAreaAssignments = contentAreaAssignments ?? [];
        References = references ?? [];
        Source = new SourceLocation(sourceFile, sourceLine);
    }
}
