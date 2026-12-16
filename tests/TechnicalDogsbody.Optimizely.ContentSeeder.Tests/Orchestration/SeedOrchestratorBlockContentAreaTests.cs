using TechnicalDogsbody.Optimizely.ContentSeeder.Providers.Media;
using System.Globalization;
using System.Reflection;
using EPiServer;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using EPiServer.DataAccess;
using EPiServer.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TechnicalDogsbody.Optimizely.ContentSeeder.Abstractions;
using TechnicalDogsbody.Optimizely.ContentSeeder.Definitions;
using TechnicalDogsbody.Optimizely.ContentSeeder.Infrastructure;
using TechnicalDogsbody.Optimizely.ContentSeeder.Options;
using TechnicalDogsbody.Optimizely.ContentSeeder.Orchestration;
using Xunit;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace TechnicalDogsbody.Optimizely.ContentSeeder.Tests.Orchestration;

/// <summary>
/// A shared block whose own content area is filled with other shared blocks, such as a carousel holding cards.
/// </summary>
public class SeedOrchestratorBlockContentAreaTests
{
    // Blocks are saved through IContentRepository.Save(IContent), so the stubs have to be IContent as well.
    private class StubBlock : BlockData, IContent
    {
        public string Name { get; set; } = string.Empty;
        public ContentReference ContentLink { get; set; } = ContentReference.EmptyReference;
        public ContentReference ParentLink { get; set; } = ContentReference.EmptyReference;
        public Guid ContentGuid { get; set; } = Guid.NewGuid();
        public new int ContentTypeID { get; set; }
        public bool IsDeleted { get; set; }
    }

    private sealed class StubCarousel : StubBlock
    {
        public ContentArea? Cards { get; set; }
    }

    private sealed class StubCard : StubBlock
    {
        public IList<ContentReference>? Categories { get; set; }
        public ContentReference? Single { get; set; }
    }

    private sealed class StubPage : PageData
    {
        public override string Name { get; set; } = string.Empty;
        public override int ContentTypeID { get; set; }
        public override ContentReference ParentLink { get; set; } = ContentReference.EmptyReference;
        public override Guid ContentGuid { get; set; } = Guid.NewGuid();
        public override ContentReference ContentLink { get; set; } = ContentReference.EmptyReference;
        public IList<ContentReference>? Categories { get; set; }
    }

    private sealed class LambdaSeedDefinition(string id, Func<SeedTree> build) : ISeedDefinition
    {
        public string Id => id;
        public SeedTree Build() => build();
    }

    private delegate bool TryGetPage(ContentReference link, CultureInfo culture, out PageData page);

    private delegate bool TryGetBlock(ContentReference link, CultureInfo culture, out BlockData block);

    private sealed record Harness(SeedOrchestrator Sut, Dictionary<int, IContent> Saved, List<IContent> Saves, List<(IContent Content, SaveAction Action)> Actions);

    private static Harness Build(SeedTree tree)
    {
        var saved = new Dictionary<int, IContent>();
        var saves = new List<IContent>();
        var actions = new List<(IContent, SaveAction)>();
        int nextId = 200;

        var repo = new Mock<IContentRepository>();
        repo.Setup(r => r.GetDefault<StubCarousel>(It.IsAny<ContentReference>())).Returns(() => new StubCarousel());
        repo.Setup(r => r.GetDefault<StubCard>(It.IsAny<ContentReference>())).Returns(() => new StubCard());
        repo.Setup(r => r.GetDefault<StubPage>(It.IsAny<ContentReference>(), It.IsAny<CultureInfo>())).Returns(() => new StubPage());
        repo.Setup(r => r.Save(It.IsAny<IContent>(), It.IsAny<SaveAction>(), It.IsAny<AccessLevel>()))
            .Returns((IContent content, SaveAction action, AccessLevel _) =>
            {
                actions.Add((content, action));
                if (ContentReference.IsNullOrEmpty(content.ContentLink))
                    content.ContentLink = new ContentReference(nextId++);
                saved[content.ContentLink.ID] = content;
                saves.Add(content);
                return content.ContentLink;
            });
        repo.Setup(r => r.TryGet(It.IsAny<ContentReference>(), It.IsAny<CultureInfo>(), out It.Ref<BlockData>.IsAny))
            .Returns(new TryGetBlock((ContentReference link, CultureInfo _, out BlockData block) =>
            {
                block = saved.TryGetValue(link.ID, out var content) ? (BlockData)content : null!;
                return block is not null;
            }));
        // The folder the shared blocks are placed in.
        repo.Setup(r => r.GetDefault<ContentFolder>(It.IsAny<ContentReference>())).Returns(() => new ContentFolder());

        var loader = new Mock<IContentLoader>();
        loader.Setup(l => l.TryGet(It.IsAny<ContentReference>(), It.IsAny<CultureInfo>(), out It.Ref<PageData>.IsAny))
            .Returns(new TryGetPage((ContentReference link, CultureInfo _, out PageData page) =>
            {
                page = saved.TryGetValue(link.ID, out var content) ? (PageData)content : null!;
                return page is not null;
            }));
        loader.Setup(l => l.GetChildren<ContentFolder>(It.IsAny<ContentReference>())).Returns([]);

        var tracker = new Mock<ISeedTracker>();
        tracker.Setup(t => t.InsertAsync(It.IsAny<ContentSeederRecord>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        tracker.Setup(t => t.MarkCompleteAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        tracker.Setup(t => t.GetByDefinitionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        tracker.Setup(t => t.SetDefinitionFingerprintAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var types = new Mock<IContentTypeRepository>();
        types.Setup(r => r.Load(It.IsAny<Type>())).Returns(new ContentType { ID = 1 });

        var provider = new Mock<IContentGenerationProvider>();
        provider.Setup(p => p.PopulateAsync(
                It.IsAny<object>(), It.IsAny<IEnumerable<PropertyInfo>>(), It.IsAny<string>(), It.IsAny<Type?>(),
                It.IsAny<IReadOnlyDictionary<string, (int Width, int Height)>?>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var sut = new SeedOrchestrator(
            repo.Object, loader.Object, types.Object, tracker.Object, provider.Object,
            Mock.Of<IImageContentFactory>(f => f.DeleteSeededImagesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()) == Task.CompletedTask),
            new NoSectionSeeder(),
            OptionsFactory.Create(new ContentSeederOptions { MasterLanguage = "en" }),
            [new LambdaSeedDefinition("def", () => tree)],
            NullLogger<SeedOrchestrator>.Instance, new SeedDefinitionAccessor(), new NullVideoProvider(NullLogger<SeedOrchestrator>.Instance));

        return new Harness(sut, saved, saves, actions);
    }

    private static ContentAreaAssignment Cards(params string[] ids) => new(nameof(StubCarousel.Cards), ids);

    // ── validation ───────────────────────────────────────────────────────────

    [Fact]
    public void Validate_ABlockAreaNamingAnUnknownBlock_Throws()
    {
        var tree = new SeedTree(blocks: [new BlockDefinition("carousel", typeof(StubCarousel), contentAreaAssignments: [Cards("missing")])]);

        var ex = Assert.Throws<InvalidOperationException>(tree.Validate);

        Assert.Contains("missing", ex.Message);
    }

    [Fact]
    public void Validate_ABlockAreaHoldingItself_Throws()
    {
        var tree = new SeedTree(blocks: [new BlockDefinition("carousel", typeof(StubCarousel), contentAreaAssignments: [Cards("carousel")])]);

        Assert.Throws<InvalidOperationException>(tree.Validate);
    }

    [Fact]
    public void Validate_ABlockAreaNamingAPageKey_IsAllowed()
    {
        var tree = new SeedTree(
            blocks: [new BlockDefinition("carousel", typeof(StubCarousel), contentAreaAssignments: [Cards("home")])],
            nodes: [new SeedNode(typeof(StubPage), key: "home")]);

        tree.Validate();
    }

    [Fact]
    public void Validate_ABlockAreaNamingAnUnknownPageKey_Throws()
    {
        var tree = new SeedTree(
            blocks: [new BlockDefinition("carousel", typeof(StubCarousel), contentAreaAssignments: [Cards("nope")])],
            nodes: [new SeedNode(typeof(StubPage), key: "home")]);

        Assert.Throws<InvalidOperationException>(tree.Validate);
    }

    // ── fingerprint ──────────────────────────────────────────────────────────

    [Fact]
    public void Fingerprint_ChangesWhenABlockAreaChanges_AndIsUnchangedWithout()
    {
        SeedTree Tree(params string[] ids) => new(blocks:
        [
            new BlockDefinition("card", typeof(StubCard)),
            new BlockDefinition("carousel", typeof(StubCarousel), contentAreaAssignments: ids.Length == 0 ? null : [Cards(ids)]),
        ]);

        string none = SeedTreeFingerprint.Compute(Tree(), "en", ["en"]);
        string with = SeedTreeFingerprint.Compute(Tree("card"), "en", ["en"]);

        Assert.NotEqual(none, with);
        Assert.Equal(with, SeedTreeFingerprint.Compute(Tree("card"), "en", ["en"]));
    }

    // ── seeding ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task ABlockAreaIsFilledWithBlocksInOrder_IncludingOneDeclaredAfterIt()
    {
        var tree = new SeedTree(blocks:
        [
            new BlockDefinition("carousel", typeof(StubCarousel), contentAreaAssignments: [Cards("card-b", "card-a")]),
            new BlockDefinition("card-a", typeof(StubCard)),
            new BlockDefinition("card-b", typeof(StubCard)),
        ]);
        var harness = Build(tree);

        await harness.Sut.SeedAsync();

        var carousel = harness.Saved.Values.OfType<StubCarousel>().Last();
        var cards = harness.Saved.Values.OfType<StubCard>().OrderBy(c => c.ContentLink.ID).ToList();
        Assert.Equal(2, cards.Count);
        Assert.Equal(
            [cards[1].ContentLink.ID, cards[0].ContentLink.ID], // card-b was created after card-a, so has the higher id
            carousel.Cards!.Items.Select(i => i.ContentLink.ID));
    }

    [Fact]
    public async Task ABlockAreaCanHoldAKeyedPage_AlongsideBlocks()
    {
        var tree = new SeedTree(
            blocks:
            [
                new BlockDefinition("carousel", typeof(StubCarousel), contentAreaAssignments: [Cards("card", "article")]),
                new BlockDefinition("card", typeof(StubCard)),
            ],
            nodes: [new SeedNode(typeof(StubPage), key: "article")]);
        var harness = Build(tree);

        await harness.Sut.SeedAsync();

        var carousel = harness.Saved.Values.OfType<StubCarousel>().Last();
        var card = harness.Saved.Values.OfType<StubCard>().Single();
        var page = harness.Saved.Values.OfType<StubPage>().Single();
        Assert.Equal(
            [card.ContentLink.ID, page.ContentLink.ID],
            carousel.Cards!.Items.Select(i => i.ContentLink.ID));
    }

    [Fact]
    public async Task ABlockListReference_TakesEveryReferenceMade_InOrder()
    {
        var tree = new SeedTree(blocks:
        [
            new BlockDefinition("card", typeof(StubCard),
                references:
                [
                    new ContentReferenceAssignment(nameof(StubCard.Categories), "cat-b"),
                    new ContentReferenceAssignment(nameof(StubCard.Categories), "cat-a"),
                    new ContentReferenceAssignment(nameof(StubCard.Single), "cat-a"),
                ]),
            new BlockDefinition("cat-a", typeof(StubCard)),
            new BlockDefinition("cat-b", typeof(StubCard)),
        ]);
        var harness = Build(tree);

        await harness.Sut.SeedAsync();

        var all = harness.Saved.Values.OfType<StubCard>().ToList();
        var card = all.Single(c => c.Categories is { Count: > 0 });
        var others = all.Where(c => c != card).OrderBy(c => c.ContentLink.ID).ToList(); // cat-a first, then cat-b
        Assert.Equal([others[1].ContentLink.ID, others[0].ContentLink.ID], card.Categories!.Select(c => c.ID));
        Assert.Equal(others[0].ContentLink.ID, card.Single!.ID);
    }

    [Fact]
    public void Validate_ABlockReferenceToAnUnknownKey_Throws()
    {
        var tree = new SeedTree(blocks:
        [
            new BlockDefinition("card", typeof(StubCard), references: [new ContentReferenceAssignment(nameof(StubCard.Categories), "nope")]),
        ]);

        Assert.Throws<InvalidOperationException>(tree.Validate);
    }

    [Fact]
    public async Task APageListReference_TakesEveryReferenceMade()
    {
        var tree = new SeedTree(
            blocks: [new BlockDefinition("cat-a", typeof(StubCard)), new BlockDefinition("cat-b", typeof(StubCard))],
            nodes:
            [
                new SeedNode(typeof(StubPage),
                    references:
                    [
                        new ContentReferenceAssignment(nameof(StubPage.Categories), "cat-a"),
                        new ContentReferenceAssignment(nameof(StubPage.Categories), "cat-b"),
                    ]),
            ]);
        var harness = Build(tree);

        await harness.Sut.SeedAsync();

        var page = harness.Saved.Values.OfType<StubPage>().Single();
        Assert.Equal(2, page.Categories!.Count);
        Assert.Equal(
            harness.Saved.Values.OfType<StubCard>().Select(c => c.ContentLink.ID).OrderBy(i => i),
            page.Categories.Select(c => c.ID).OrderBy(i => i));
    }

    [Fact]
    public async Task ABlockAreaAlreadyFilled_IsKept()
    {
        var tree = new SeedTree(blocks:
        [
            new BlockDefinition("carousel", typeof(StubCarousel),
                configure: (block, _) =>
                {
                    var area = new ContentArea();
                    area.Items.Add(new ContentAreaItem { ContentLink = new ContentReference(42) });
                    ((StubCarousel)block).Cards = area;
                },
                contentAreaAssignments: [Cards("card")]),
            new BlockDefinition("card", typeof(StubCard)),
        ]);
        var harness = Build(tree);

        await harness.Sut.SeedAsync();

        var carousel = harness.Saved.Values.OfType<StubCarousel>().Single();
        Assert.Equal(42, Assert.Single(carousel.Cards!.Items).ContentLink.ID);
        // The two blocks, then the carousel again: it was held back as a draft, so it is published as it is.
        Assert.Equal(3, harness.Saves.OfType<StubBlock>().Count());
        Assert.Equal(SaveAction.Publish, harness.Actions.Last().Action);
    }

    [Fact]
    public async Task ABlockWithDeferredLinks_IsSavedAsADraftFirst_ThenPublishedOnceTheyAreSet()
    {
        var tree = new SeedTree(blocks:
        [
            new BlockDefinition("carousel", typeof(StubCarousel), contentAreaAssignments: [Cards("card")]),
            new BlockDefinition("card", typeof(StubCard)),
        ]);
        var harness = Build(tree);

        await harness.Sut.SeedAsync();

        var carouselSaves = harness.Actions.Where(a => a.Content is StubCarousel).ToList();
        Assert.Equal(2, carouselSaves.Count);
        Assert.Equal(SaveAction.Save | SaveAction.SkipValidation, carouselSaves[0].Action);
        Assert.Empty(((StubCarousel)carouselSaves[0].Content).Cards?.Items ?? []);
        Assert.Equal(SaveAction.Publish, carouselSaves[1].Action);
        Assert.Single(((StubCarousel)carouselSaves[1].Content).Cards!.Items);
        // A block with nothing deferred is still published straight away.
        Assert.Equal(SaveAction.Publish, harness.Actions.Single(a => a.Content is StubCard).Action);
    }

    [Fact]
    public async Task ABlockWithNoAreaAssignments_IsSavedOnce()
    {
        var harness = Build(new SeedTree(blocks: [new BlockDefinition("card", typeof(StubCard))]));

        await harness.Sut.SeedAsync();

        Assert.Single(harness.Saves.OfType<StubBlock>());
    }
}
