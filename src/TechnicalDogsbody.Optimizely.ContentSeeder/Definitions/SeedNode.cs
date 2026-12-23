using TechnicalDogsbody.Optimizely.ContentSeeder.Options;

namespace TechnicalDogsbody.Optimizely.ContentSeeder.Definitions;

/// <summary>
/// Declares a page type node (and its children) within a SeedTree. A CMS connector can derive from this to add its own
/// placements, such as Visual Builder sections.
/// </summary>
public class SeedNode
{
    /// <summary>CLR type of the page content type. Must implement IContent.</summary>
    public Type Type { get; }

    /// <summary>
    /// Number of independent instances to create. Each receives separate PopulateAsync + Configure calls.
    /// Zero is valid and produces no content or tracking records.
    /// </summary>
    public int Count { get; }

    /// <summary>ContentArea assignments applied to the master language version only.</summary>
    public IReadOnlyList<ContentAreaAssignment> ContentAreaAssignments { get; }

    /// <summary>
    /// Optional callback invoked with (pageInstance, instanceIndex) after PopulateAsync and before save.
    /// </summary>
    public Action<object, int>? Configure { get; }

    /// <summary>
    /// Explicit per-property image dimensions. Key is the property name (e.g. "HeroImage");
    /// value is (Width, Height) in pixels.
    /// Only reference properties listed here will have a media asset created. Unlisted properties are left null.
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

    /// <summary>Child page nodes created under each instance of this page.</summary>
    public IReadOnlyList<SeedNode> Children { get; }

    /// <summary>
    /// The named rule set this page uses (see <c>ForContentType&lt;T&gt;(name, ...)</c>), or null for the default rules.
    /// Applies to this page's own content only; children do not inherit it.
    /// </summary>
    public string? Instance { get; }

    /// <summary>
    /// A name other pages use to point at this page (see <see cref="References"/>), or null. Unique within the tree, and
    /// only allowed when <see cref="Count"/> is 1, so the key always means exactly one page.
    /// </summary>
    public string? Key { get; }

    /// <summary>
    /// Content reference properties set to other seeded content (a keyed page or a shared block). They are applied after
    /// the whole page tree exists, so a page can point at a sibling or a page further down the tree.
    /// </summary>
    public IReadOnlyList<ContentReferenceAssignment> References { get; }

    /// <summary>Where this page was declared in the seed definition's source, used to point at it when seeding fails.</summary>
    public SourceLocation Source { get; }

    /// <summary>
    /// A page to seed: its content type, how many copies to create, and the pages beneath it.
    /// </summary>
    internal SeedNode(
        Type type,
        int count = 1,
        IReadOnlyList<ContentAreaAssignment>? contentAreaAssignments = null,
        Action<object, int>? configure = null,
        IReadOnlyDictionary<string, (int Width, int Height)>? imageSizes = null,
        IReadOnlyList<SeedNode>? children = null,
        IReadOnlyDictionary<string, VideoSource>? videos = null,
        string? instance = null,
        IReadOnlyDictionary<string, ImageProvider>? imageProviders = null,
        string? key = null,
        IReadOnlyList<ContentReferenceAssignment>? references = null,
        SourceLocation source = default)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Count must be >= 0.");
        if (key is not null && string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("A page key cannot be blank.", nameof(key));

        Key = key;
        References = references ?? [];
        Source = source;

        Type = type;
        Count = count;
        ContentAreaAssignments = contentAreaAssignments ?? [];
        Configure = configure;
        ImageSizes = imageSizes;
        ImageProviders = ImageSet.Merge(imageSizes, imageProviders);
        Children = children ?? [];
        Videos = videos ?? new Dictionary<string, VideoSource>();
        Instance = DefinitionInstance.Normalise(instance);
    }
}
