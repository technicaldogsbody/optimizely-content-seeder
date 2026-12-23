using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text;
using EPiServer;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using EPiServer.DataAccess;
using EPiServer.DataAnnotations;
using EPiServer.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TechnicalDogsbody.Optimizely.ContentSeeder.Abstractions;
using TechnicalDogsbody.Optimizely.ContentSeeder.Definitions;
using TechnicalDogsbody.Optimizely.ContentSeeder.Infrastructure;
using TechnicalDogsbody.Optimizely.ContentSeeder.Options;
using TechnicalDogsbody.Optimizely.ContentSeeder.Providers.Media;
using static TechnicalDogsbody.Optimizely.ContentSeeder.Orchestration.ContentProperties;
using static TechnicalDogsbody.Optimizely.ContentSeeder.Orchestration.ContentRepositoryMethods;

namespace TechnicalDogsbody.Optimizely.ContentSeeder.Orchestration;

/// <summary>
/// Seeds shared blocks: the master-language block, then its language branches. Shared section items use the
/// same path, since a shared section is content like any block.
/// </summary>
internal sealed class BlockSeeder(
    IContentRepository contentRepository,
    IContentTypeRepository contentTypeRepository,
    IContentGenerationProvider contentGenerationProvider,
    ISeedTracker seedTracker,
    SaveActions saves,
    VideoApplier videos,
    LanguageTranslator translator,
    SeededFolders folders,
    ContentSeederOptions options,
    ILogger logger)
{
    // Blocks saved as a draft because a content area or reference is filled in later (see ApplyContentAreas), by block id and
    // language. The saved instance is kept, since a draft cannot be loaded back by the content loader before it is published.
    private readonly Dictionary<string, BlockData> _awaitingLinks = new(StringComparer.Ordinal);

    private static string DraftKey(string blockId, string language) => $"{blockId}|{language}";

    // A block with deferred links is saved without validation: its own rules (a minimum number of items on a content area,
    // say) cannot hold until the links are set. Validation runs when it is published, once they are.
    private static SaveAction DeferredSave => SaveAction.Save | SaveAction.SkipValidation;

    private static bool HasDeferredLinks(BlockDefinition blockDef)
        => blockDef.ContentAreaAssignments.Count > 0 || blockDef.References.Count > 0;

    /// <summary>
    /// Creates one language version of a shared block, translated from the master or generated for the language, then tracks it as complete.
    /// </summary>
    internal async Task CreateBlockLanguageBranchAsync(
        BlockDefinition blockDef,
        ContentReference masterRef,
        string seedDefinitionId,
        string masterLanguage,
        string language,
        Guid seedRunId,
        CancellationToken ct,
        string trackingContentType = ContentSeederRecord.ContentTypes.Block)
    {
        ct.ThrowIfCancellationRequested();
        using var _ = SeedInstanceScope.Enter(blockDef.Instance);

        var contentType = contentTypeRepository.Load(blockDef.Type)
            ?? throw new InvalidOperationException(
                $"ContentSeeder: No content type registered for block type '{blockDef.Type.FullName}'.");

        var createBranch = _createLanguageBranch.MakeGenericMethod(blockDef.Type);

        var branch = (BlockData)createBranch.Invoke(contentRepository, [masterRef, Cultures.Resolve(language, logger)])!;
        var branchContent = branch as IContent
            ?? throw new InvalidOperationException($"Language branch for block '{blockDef.Id}' does not implement IContent.");

        // Use the concrete type (not the Castle proxy) to discover only user-defined properties.
        // The proxy re-exposes all EPiServer interface members (Language, Status, etc.) as public
        // properties, which causes Bogus to overwrite EPiServer's internal fields.
        // For language branches only populate [CultureSpecific] properties (and the culture-specific properties of local
        // blocks). Block properties without it
        // (images, numbers, links…) are "common": EPiServer shares them from the master language version and
        // refuses to save them on a branch ("Cannot save non-culture specific property").
        var props = GetLanguageVersionProperties(blockDef.Type);
        await translator.PopulateBranchAsync(branch, masterRef, masterLanguage, props, language, blockDef.Type, blockDef.ImageSizes, blockDef.Videos, ct, blockDef.ImageProviders).ConfigureAwait(false);
        LanguageTranslator.ConfigureLanguageVersion(branch, blockDef.Configure, 0, blockDef.Type);

        // EPiServer validates that Name is non-empty before saving; CreateLanguageBranch does
        // not copy the master name into the branch, so set it explicitly if missing.
        if (string.IsNullOrWhiteSpace(branchContent.Name))
            branchContent.Name = $"{blockDef.Type.Name}-{blockDef.Id}";

        // Restore ContentTypeID — providers must never overwrite it.
        branchContent.ContentTypeID = contentType.ID;

        var trackRecord = new ContentSeederRecord
        {
            Id = Guid.NewGuid(),
            SeedDefinitionId = seedDefinitionId,
            BlockDefinitionId = blockDef.Id,
            ContentGuid = branchContent.ContentGuid,
            ContentId = masterRef.ID,
            ContentType = trackingContentType,
            Language = language,
            CreatedUtc = DateTime.UtcNow,
            UpdatedUtc = DateTime.UtcNow,
            SeedRunId = seedRunId,
            IsPartial = true
        };
        await seedTracker.InsertAsync(trackRecord, ct).ConfigureAwait(false);

        bool linksLater = HasDeferredLinks(blockDef);
        var branchRef = contentRepository.Save(
            branchContent,
            linksLater ? DeferredSave : saves.ActionFor(branchContent, GetContentProperties(blockDef.Type), $"Block {blockDef.Id} ({language})"),
            AccessLevel.NoAccess);
        if (linksLater)
            _awaitingLinks[DraftKey(blockDef.Id, language)] = branch;
        await seedTracker.MarkCompleteAsync(trackRecord.Id, branchRef.ID, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Fills the content areas and content references that block definitions declare, with other shared blocks and keyed
    /// pages. Runs once every block and page exists, so an area can hold a block declared after it or a page created after
    /// the block. A property that already has a value is left alone, so an editor's change is kept and a later Seed only
    /// fills what is still empty. <c>[CultureSpecific]</c> properties are set on every language version; other properties
    /// are shared by the CMS and set on the master only. A block that was held back as a draft is published here.
    /// </summary>
    internal void ApplyContentAreas(
        IEnumerable<BlockDefinition> blocks,
        IReadOnlyDictionary<string, ContentReference> blockRefs,
        PageLinks links,
        string seedDefinitionId,
        string masterLanguage,
        string[] additionalLanguages,
        CancellationToken ct)
    {
        foreach (var blockDef in blocks.Where(HasDeferredLinks))
        {
            using var _ = SeedInstanceScope.Enter(blockDef.Instance);

            foreach (string language in new[] { masterLanguage }.Concat(additionalLanguages))
            {
                ct.ThrowIfCancellationRequested();
                SeedFailure.Run(
                    $"Content areas and references of block '{blockDef.Id}' ({blockDef.Type.Name}) in language '{language}'",
                    seedDefinitionId, blockDef.Source, blockDef.Type,
                    () => ApplyLinksToLanguage(blockDef, blockRefs, links, language, language == masterLanguage));
            }
        }
    }

    private void ApplyLinksToLanguage(
        BlockDefinition blockDef,
        IReadOnlyDictionary<string, ContentReference> blockRefs,
        PageLinks links,
        string language,
        bool isMaster)
    {
        ContentReference Resolve(string property, string key)
        {
            if (blockRefs.TryGetValue(key, out var link) || links.TryGetPage(key, out link))
                return link.ToReferenceWithoutVersion();
            throw new InvalidOperationException(
                $"'{blockDef.Type.Name}.{property}' on block '{blockDef.Id}' references unknown key '{key}'. " +
                "Give the target page that key, or declare a block with that ID in SeedTree.Blocks.");
        }

        // A language version may only set [CultureSpecific] properties; the others are shared from the master.
        bool Applies(PropertyInfo property)
            => isMaster || property.GetCustomAttribute<CultureSpecificAttribute>() is not null;

        var blockRef = blockRefs[blockDef.Id];
        bool wasDraft = _awaitingLinks.Remove(DraftKey(blockDef.Id, language), out var draft);
        var block = draft;
        if (block is null && contentRepository.TryGet<BlockData>(blockRef, Cultures.Resolve(language, logger), out var loaded))
            block = loaded;

        if (block is null)
        {
            logger.LogWarning(
                "ContentSeeder: Block {BlockId} ({Language}) could not be loaded, so its content areas were not set.", blockDef.Id, language);
            return;
        }

        BlockData Writable() => block.CreateWritableClone() as BlockData
            ?? throw new InvalidOperationException($"Failed to get writable clone of block {blockRef}.");

        BlockData? writable = null;
        foreach (var assignment in blockDef.ContentAreaAssignments)
        {
            var property = blockDef.Type.GetProperty(assignment.PropertyName, BindingFlags.Public | BindingFlags.Instance);
            if (property is null || !property.CanWrite || !property.PropertyType.IsAssignableFrom(typeof(ContentArea)))
                throw new InvalidOperationException(
                    $"ContentAreaAssignment names '{blockDef.Type.Name}.{assignment.PropertyName}', which is not a writable ContentArea property.");

            if (!Applies(property))
                continue;

            if (property.GetValue(block) is ContentArea { Items.Count: > 0 })
            {
                logger.LogDebug("Keeping existing content of {Property} on block {BlockId}.", property.Name, blockDef.Id);
                continue;
            }

            var contentArea = new ContentArea();
            foreach (string id in assignment.BlockIds)
            {
                if (!blockRefs.TryGetValue(id, out var itemRef) && !links.TryGetPage(id, out itemRef))
                    throw new InvalidOperationException(
                        $"ContentAreaAssignment on block '{blockDef.Id}.{assignment.PropertyName}' references unknown id '{id}'. " +
                        "Declare a block with this ID in SeedTree.Blocks, or give the target page this key.");
                contentArea.Items.Add(new ContentAreaItem { ContentLink = itemRef.ToReferenceWithoutVersion() });
            }

            writable ??= Writable();
            property.SetValue(writable, contentArea);
        }

        foreach (var group in blockDef.References.GroupBy(r => r.PropertyName))
        {
            var property = blockDef.Type.GetProperty(group.Key, BindingFlags.Public | BindingFlags.Instance);
            if (property is null || !property.CanWrite)
                throw new InvalidOperationException(
                    $"ContentReferenceAssignment names '{blockDef.Type.Name}.{group.Key}', which is not a writable property.");

            bool isList = PageSeeder.IsReferenceList(property);
            if (!isList && !(typeof(ContentReference).IsAssignableFrom(property.PropertyType)
                             && property.PropertyType.IsAssignableFrom(typeof(ContentReference))))
                throw new InvalidOperationException(
                    $"ContentReferenceAssignment names '{blockDef.Type.Name}.{group.Key}', which is a {property.PropertyType.Name}. " +
                    "It must be a ContentReference or an IList<ContentReference>.");

            if (!Applies(property))
                continue;

            var targets = group.Select(r => Resolve(r.PropertyName, r.Key)).ToList();
            if (isList)
            {
                if (property.GetValue(block) is IList<ContentReference> { Count: > 0 })
                    continue;
                writable ??= Writable();
                property.SetValue(writable, targets);
            }
            else
            {
                if (property.GetValue(block) is ContentReference current && !ContentReference.IsNullOrEmpty(current))
                    continue;
                writable ??= Writable();
                property.SetValue(writable, targets[0]);
            }
        }

        // Nothing to set, but the block was held back as a draft: publish it as it is.
        if (writable is null && wasDraft)
            writable = Writable();

        if (writable is null)
            return;

        contentRepository.Save(
            (IContent)writable,
            saves.ActionFor(writable, GetContentProperties(blockDef.Type), $"Block {blockDef.Id} ({language})"),
            AccessLevel.NoAccess);
    }

    /// <summary>
    /// Creates the master-language version of a shared block, populated by the content provider, saves it, and tracks it.
    /// </summary>
    internal async Task<ContentReference> CreateBlockAsync(
        BlockDefinition blockDef,
        string seedDefinitionId,
        string language,
        Guid seedRunId,
        CancellationToken ct,
        string trackingContentType = ContentSeederRecord.ContentTypes.Block)
    {
        ct.ThrowIfCancellationRequested();
        using var _ = SeedInstanceScope.Enter(blockDef.Instance);

        var contentType = contentTypeRepository.Load(blockDef.Type)
            ?? throw new InvalidOperationException(
                $"ContentSeeder: No content type registered for block type '{blockDef.Type.FullName}'. " +
                "Ensure the type has a [ContentType] attribute and the application has initialised.");

        logger.LogDebug("Creating block {BlockId} with ContentTypeID={ContentTypeId} ({TypeName}).",
            blockDef.Id, contentType.ID, blockDef.Type.Name);

        // Shared blocks (and shared sections) go in this seed's own folder, Seeded/{seed id}, under For All Sites.
        var blockFolder = folders.GetOrCreate(
            ContentReference.GlobalBlockFolder, SeededFolders.OwnerPath(options.SeededBlocksFolder, seedDefinitionId));

        // Use GetDefault<TConcreteType>(ContentReference) — the 1-param overload looks up
        // the content type by CLR type internally and sets ContentTypeID correctly.
        var block = (BlockData)_getDefaultOneParam
            .MakeGenericMethod(blockDef.Type)
            .Invoke(contentRepository, [blockFolder])!;

        logger.LogDebug("Block instance ContentTypeID after GetDefault: {ContentTypeId}.",
            (block as IContent)?.ContentTypeID);

        // Use the concrete type (not the Castle proxy) — see CreateBlockLanguageBranchAsync for rationale.
        var props = GetContentProperties(blockDef.Type).ToList();
        logger.LogDebug("Block {BlockId} GetType={BlockType}, props to populate: [{Props}].",
            blockDef.Id, block.GetType().FullName, string.Join(", ", props.Select(p => p.Name)));
        await contentGenerationProvider.PopulateWithImageProvidersAsync(block, props, language, blockDef.Type, blockDef.ImageSizes, blockDef.ImageProviders, ct).ConfigureAwait(false);
        await videos.ApplyVideosAsync(block, blockDef.Videos, ct).ConfigureAwait(false);
        blockDef.Configure?.Invoke(block, 0);

        var blockContent = block as IContent
            ?? throw new InvalidOperationException($"Block created for '{blockDef.Id}' does not implement IContent.");

        // Defensive: always restore ContentTypeID — providers must never overwrite it.
        blockContent.ContentTypeID = contentType.ID;

        if (string.IsNullOrEmpty(blockContent.Name))
            blockContent.Name = $"{blockDef.Type.Name}-{blockDef.Id}";

        var trackRecord = new ContentSeederRecord
        {
            Id = Guid.NewGuid(),
            SeedDefinitionId = seedDefinitionId,
            BlockDefinitionId = blockDef.Id,
            ContentGuid = blockContent.ContentGuid,
            ContentId = 0, // set after save
            ContentType = trackingContentType,
            Language = language,
            CreatedUtc = DateTime.UtcNow,
            UpdatedUtc = DateTime.UtcNow,
            SeedRunId = seedRunId,
            IsPartial = true
        };
        await seedTracker.InsertAsync(trackRecord, ct).ConfigureAwait(false);

        logger.LogDebug(
            "About to Save block {BlockId}: ContentTypeID={ContentTypeId}, ParentLink={ParentLink}, BlockFolder={BlockFolder}, ContentTypeName={ContentTypeName}.",
            blockDef.Id,
            blockContent.ContentTypeID,
            blockContent.ParentLink,
            blockFolder,
            contentType.Name);

        // A block whose content areas or references are filled in later is saved as a draft now, so it is not published
        // while they are still empty (its own rules, such as a minimum number of items, may not hold yet). It is published
        // once they are set.
        bool linksLater = HasDeferredLinks(blockDef);
        var savedRef = contentRepository.Save(
            blockContent,
            linksLater ? DeferredSave : saves.ActionFor(blockContent, GetContentProperties(blockDef.Type), $"Block {blockDef.Id}"),
            AccessLevel.NoAccess);
        if (linksLater)
            _awaitingLinks[DraftKey(blockDef.Id, language)] = block;

        trackRecord.ContentId = savedRef.ID;
        await seedTracker.MarkCompleteAsync(trackRecord.Id, savedRef.ID, ct).ConfigureAwait(false);

        return savedRef;
    }
}
