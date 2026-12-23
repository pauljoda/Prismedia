using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Persistence;

/// <summary>
/// Entity Framework context for the Prismedia persistence model.
/// </summary>
public sealed class PrismediaDbContext : DbContext {
    #region Static Variables

    /// <summary>ICU's language-neutral collation, present in every PostgreSQL build Prismedia supports.</summary>
    private const string AnyScriptCollation = "und-x-icu";

    #endregion

    #region Variables

    public DbSet<EntityKindRow> EntityKinds => Set<EntityKindRow>();

    public DbSet<EntityRow> Entities => Set<EntityRow>();

    public DbSet<EntityAvailabilityRow> EntityAvailability => Set<EntityAvailabilityRow>();

    public DbSet<EntityRollupRow> EntityRollups => Set<EntityRollupRow>();

    public DbSet<EntityDescendantCountRow> EntityDescendantCounts => Set<EntityDescendantCountRow>();

    public DbSet<EntityReferenceCountRow> EntityReferenceCounts => Set<EntityReferenceCountRow>();

    public DbSet<EntityCollectionMemberCountRow> EntityCollectionMemberCounts => Set<EntityCollectionMemberCountRow>();

    public DbSet<EntityVisualFilterRow> EntityVisualFilters => Set<EntityVisualFilterRow>();

    public DbSet<EntityDescriptionRow> EntityDescriptions => Set<EntityDescriptionRow>();
    public DbSet<EntityMetadataFieldRow> EntityMetadataFields => Set<EntityMetadataFieldRow>();

    public DbSet<EntityRelationshipLinkRow> EntityRelationshipLinks => Set<EntityRelationshipLinkRow>();


    public DbSet<EntityUrlRow> EntityUrls => Set<EntityUrlRow>();

    public DbSet<EntityExternalIdRow> EntityExternalIds => Set<EntityExternalIdRow>();

    public DbSet<EntityProviderIdentityRow> EntityProviderIdentities => Set<EntityProviderIdentityRow>();

    public DbSet<EntityAlternativeTitleRow> EntityAlternativeTitles => Set<EntityAlternativeTitleRow>();

    public DbSet<EntityMarkerRow> EntityMarkers => Set<EntityMarkerRow>();

    public DbSet<EntitySubtitleRow> EntitySubtitles => Set<EntitySubtitleRow>();

    public DbSet<EntitySubtitleStateRow> EntitySubtitleStates => Set<EntitySubtitleStateRow>();

    public DbSet<EntityLibraryRootRow> EntityLibraryRoots => Set<EntityLibraryRootRow>();

    public DbSet<EntityFileRow> EntityFiles => Set<EntityFileRow>();

    public DbSet<EntityFileFingerprintRow> EntityFileFingerprints => Set<EntityFileFingerprintRow>();

    public DbSet<EntityPageManifestRow> EntityPageManifests => Set<EntityPageManifestRow>();

    public DbSet<EntityPageEntryRow> EntityPageEntries => Set<EntityPageEntryRow>();

    public DbSet<UserEntityStateRow> UserEntityStates => Set<UserEntityStateRow>();

    public DbSet<UserProgressCheckpointRow> UserProgressCheckpoints => Set<UserProgressCheckpointRow>();

    public DbSet<EntityConsumptionEventRow> EntityConsumptionEvents => Set<EntityConsumptionEventRow>();

    public DbSet<EntityConsumptionDayRow> EntityConsumptionDays => Set<EntityConsumptionDayRow>();

    public DbSet<EntityStatRow> EntityStats => Set<EntityStatRow>();

    public DbSet<EntityDateRow> EntityDates => Set<EntityDateRow>();

    public DbSet<EntityTechnicalRow> EntityTechnical => Set<EntityTechnicalRow>();

    public DbSet<MediaSourceRow> MediaSources => Set<MediaSourceRow>();

    public DbSet<MediaStreamRow> MediaStreams => Set<MediaStreamRow>();

    public DbSet<TrickplayInfoRow> TrickplayInfos => Set<TrickplayInfoRow>();

    public DbSet<EntitySourceRow> EntitySources => Set<EntitySourceRow>();

    public DbSet<EntityPositionRow> EntityPositions => Set<EntityPositionRow>();

    public DbSet<EntityClassificationRow> EntityClassifications => Set<EntityClassificationRow>();

    public DbSet<EntityLifetimeRow> EntityLifetimes => Set<EntityLifetimeRow>();

    public DbSet<VideoSeriesDetailRow> VideoSeriesDetails => Set<VideoSeriesDetailRow>();

    public DbSet<GalleryDetailRow> GalleryDetails => Set<GalleryDetailRow>();

    public DbSet<BookDetailRow> BookDetails => Set<BookDetailRow>();

    public DbSet<BookChapterDetailRow> BookChapterDetails => Set<BookChapterDetailRow>();

    public DbSet<ComicSeriesDetailRow> ComicSeriesDetails => Set<ComicSeriesDetailRow>();

    public DbSet<ComicInstallmentDetailRow> ComicInstallmentDetails => Set<ComicInstallmentDetailRow>();

    public DbSet<BookChapterAudioMappingRow> BookChapterAudioMappings => Set<BookChapterAudioMappingRow>();

    public DbSet<BookReadingChapterRow> BookReadingChapters => Set<BookReadingChapterRow>();

    public DbSet<BookContentStateRow> BookContentStates => Set<BookContentStateRow>();

    public DbSet<AudioTrackDetailRow> AudioTrackDetails => Set<AudioTrackDetailRow>();

    public DbSet<ImageDetailRow> ImageDetails => Set<ImageDetailRow>();
    public DbSet<PhotoAnalysisRow> PhotoAnalyses => Set<PhotoAnalysisRow>();
    public DbSet<PhotoReviewRow> PhotoReviews => Set<PhotoReviewRow>();
    public DbSet<PhotoTripDismissalRow> PhotoTripDismissals => Set<PhotoTripDismissalRow>();
    public DbSet<PhotoTripNameRow> PhotoTripNames => Set<PhotoTripNameRow>();
    public DbSet<TownNameRow> TownNames => Set<TownNameRow>();
    public DbSet<PhotoBackupFolderRow> PhotoBackupFolders => Set<PhotoBackupFolderRow>();

    public DbSet<PersonDetailRow> PersonDetails => Set<PersonDetailRow>();

    public DbSet<TagDetailRow> TagDetails => Set<TagDetailRow>();

    public DbSet<CollectionDetailRow> CollectionDetails => Set<CollectionDetailRow>();

    public DbSet<CollectionItemDetailRow> CollectionItemDetails => Set<CollectionItemDetailRow>();

    public DbSet<LibraryRootRow> LibraryRoots => Set<LibraryRootRow>();

    public DbSet<MediaFileIgnoreRow> MediaFileIgnores => Set<MediaFileIgnoreRow>();

    public DbSet<ScannedFileRow> ScannedFiles => Set<ScannedFileRow>();

    public DbSet<LibraryFileChangeIntentRow> LibraryFileChangeIntents => Set<LibraryFileChangeIntentRow>();

    public DbSet<AppSettingRow> AppSettings => Set<AppSettingRow>();

    public DbSet<UserRow> Users => Set<UserRow>();

    public DbSet<UserSessionRow> UserSessions => Set<UserSessionRow>();

    public DbSet<UserLibraryAccessRow> UserLibraryAccess => Set<UserLibraryAccessRow>();

    public DbSet<BulkEditReceiptRow> BulkEditReceipts => Set<BulkEditReceiptRow>();

    public DbSet<UserSearchPinRow> UserSearchPins => Set<UserSearchPinRow>();

    public DbSet<MetadataMonitorRow> MetadataMonitors => Set<MetadataMonitorRow>();
    public DbSet<MetadataReviewRow> MetadataReviews => Set<MetadataReviewRow>();
    public DbSet<EpisodeUpgradeRow> EpisodeUpgrades => Set<EpisodeUpgradeRow>();
    public DbSet<SeriesOptimizationRow> SeriesOptimizations => Set<SeriesOptimizationRow>();
    public DbSet<SeriesOptimizationEventRow> SeriesOptimizationEvents => Set<SeriesOptimizationEventRow>();
    public DbSet<AssistantProviderRow> AssistantProviders => Set<AssistantProviderRow>();
    public DbSet<AssistantModelAssignmentRow> AssistantModelAssignments => Set<AssistantModelAssignmentRow>();
    public DbSet<AssistantChatModelOptionRow> AssistantChatModelOptions => Set<AssistantChatModelOptionRow>();

    public DbSet<AssistantConversationRow> AssistantConversations => Set<AssistantConversationRow>();

    public DbSet<AssistantMessageRow> AssistantMessages => Set<AssistantMessageRow>();

    public DbSet<AssistantRunRow> AssistantRuns => Set<AssistantRunRow>();

    public DbSet<AssistantRunEventRow> AssistantRunEvents => Set<AssistantRunEventRow>();

    /// <summary>Changes the assistant proposed and their decisions.</summary>
    public DbSet<AssistantProposalRow> AssistantProposals => Set<AssistantProposalRow>();

    public DbSet<SubtitleCueRow> SubtitleCues => Set<SubtitleCueRow>();

    public DbSet<SubtitleCueIndexRow> SubtitleCueIndexes => Set<SubtitleCueIndexRow>();

    public DbSet<UiPreferenceRow> UiPreferences => Set<UiPreferenceRow>();

    public DbSet<BrowserSessionRow> BrowserSessions => Set<BrowserSessionRow>();

    public DbSet<BrowserSessionSettingRow> BrowserSessionSettings => Set<BrowserSessionSettingRow>();

    public DbSet<IntegrationConnectionRow> IntegrationConnections => Set<IntegrationConnectionRow>();

    public DbSet<IntegrationTransferRow> IntegrationTransfers => Set<IntegrationTransferRow>();
    public DbSet<PluginInvocationStateRow> PluginInvocationStates => Set<PluginInvocationStateRow>();
    public DbSet<PluginInvocationLeaseRow> PluginInvocationLeases => Set<PluginInvocationLeaseRow>();
    public DbSet<ExternalLibraryMountRow> ExternalLibraryMounts => Set<ExternalLibraryMountRow>();
    public DbSet<ManagedHoldingRow> ManagedHoldings => Set<ManagedHoldingRow>();
    public DbSet<ManagedControlRow> ManagedControls => Set<ManagedControlRow>();
    public DbSet<ManagedRequestRow> ManagedRequests => Set<ManagedRequestRow>();
    public DbSet<ManagedSourceBindingRow> ManagedSourceBindings => Set<ManagedSourceBindingRow>();
    public DbSet<FulfillmentReservationRow> FulfillmentReservations => Set<FulfillmentReservationRow>();

    public DbSet<ProviderConfigRow> ProviderConfigs => Set<ProviderConfigRow>();

    public DbSet<ProviderCredentialRow> ProviderCredentials => Set<ProviderCredentialRow>();

    public DbSet<IdentifyResultRow> IdentifyResults => Set<IdentifyResultRow>();

    public DbSet<IdentifyQueueItemRow> IdentifyQueueItems => Set<IdentifyQueueItemRow>();

    public DbSet<FingerprintSubmissionRow> FingerprintSubmissions => Set<FingerprintSubmissionRow>();

    public DbSet<DatabaseBackupRow> DatabaseBackups => Set<DatabaseBackupRow>();

    public DbSet<JobRunRow> JobRuns => Set<JobRunRow>();

    public DbSet<JobGraphRow> JobGraphs => Set<JobGraphRow>();

    public DbSet<JobDependencyRow> JobDependencies => Set<JobDependencyRow>();

    public DbSet<JobGraphSignalRow> JobGraphSignals => Set<JobGraphSignalRow>();

    public DbSet<JobResourceStateRow> JobResourceStates => Set<JobResourceStateRow>();

    public DbSet<JobResourceLeaseRow> JobResourceLeases => Set<JobResourceLeaseRow>();

    public DbSet<MediaProcessLeaseRow> MediaProcessLeases => Set<MediaProcessLeaseRow>();

    public DbSet<IndexerConfigRow> IndexerConfigs => Set<IndexerConfigRow>();
    public DbSet<IndexerStatusRow> IndexerStatuses => Set<IndexerStatusRow>();

    public DbSet<IndexerCredentialRow> IndexerCredentials => Set<IndexerCredentialRow>();

    public DbSet<DownloadClientConfigRow> DownloadClientConfigs => Set<DownloadClientConfigRow>();
    public DbSet<RemotePathMappingRow> RemotePathMappings => Set<RemotePathMappingRow>();

    public DbSet<DownloadClientCredentialRow> DownloadClientCredentials => Set<DownloadClientCredentialRow>();

    public DbSet<BookAcquisitionProfileRow> BookAcquisitionProfiles => Set<BookAcquisitionProfileRow>();

    public DbSet<CustomFormatRow> CustomFormats => Set<CustomFormatRow>();

    public DbSet<AcquisitionRow> Acquisitions => Set<AcquisitionRow>();

    public DbSet<ReleaseCandidateRow> ReleaseCandidates => Set<ReleaseCandidateRow>();

    public DbSet<DownloadTransferRow> DownloadTransfers => Set<DownloadTransferRow>();

    public DbSet<DetachedDownloadCleanupRow> DetachedDownloadCleanups => Set<DetachedDownloadCleanupRow>();

    public DbSet<AcquisitionImportHintRow> AcquisitionImportHints => Set<AcquisitionImportHintRow>();

    public DbSet<AcquisitionBlocklistRow> AcquisitionBlocklist => Set<AcquisitionBlocklistRow>();

    public DbSet<AcquisitionHistoryRow> AcquisitionHistory => Set<AcquisitionHistoryRow>();

    public DbSet<WantedSuppressionRow> WantedSuppressions => Set<WantedSuppressionRow>();

    public DbSet<MonitorRow> Monitors => Set<MonitorRow>();

    #endregion

    #region Constructors

    /// <summary>
    /// Creates the context with provider-specific options supplied by dependency injection.
    /// </summary>
    /// <param name="options">EF Core context options, including the PostgreSQL connection and provider configuration.</param>
    public PrismediaDbContext(DbContextOptions<PrismediaDbContext> options)
        : base(options) {
    }

    #endregion

    #region Actions - Title matching

    /// <summary>
    /// Entities of one kind whose title is one of these names, ignoring case in every script. The shipped
    /// database runs in the C locale, where PostgreSQL's own <c>lower</c> leaves letters such as "Á" as they
    /// are, so only plain names can use it and the title index.
    /// </summary>
    /// <param name="kindCode">Kind to look in.</param>
    /// <param name="titles">Names to match. Surrounding spaces are ignored.</param>
    internal IQueryable<EntityRow> EntitiesTitled(string kindCode, params IEnumerable<string> titles) {
        var names = titles.Select(title => title.Trim().ToLowerInvariant()).Distinct().ToLookup(name => System.Text.Ascii.IsValid(name));
        var plain = names[true].ToArray();
        var accented = names[false].ToArray();
        var rows = Entities.Where(row => row.KindCode == kindCode);
        return accented.Length == 0
            ? rows.Where(row => plain.Contains(row.Title.ToLower()))
            : rows.Where(row => plain.Contains(row.Title.ToLower()) || accented.Contains(LowerInAnyScript(row.Title)));
    }

    /// <summary>Lowercases letters outside A to Z as well, whatever locale the database was created in.</summary>
    internal static string LowerInAnyScript(string text) => text.ToLowerInvariant();

    /// <summary>Only accepted names whose provider binding and external identity still belong to the same work.</summary>
    internal IQueryable<EntityAlternativeTitleRow> CurrentAlternativeTitles() =>
        EntityAlternativeTitles.AsNoTracking()
            .Where(title => EntityProviderIdentities.Any(binding => binding.EntityId == title.EntityId
                    && binding.PluginId == title.PluginId && binding.IdentityNamespace == title.IdentityNamespace
                    && binding.IdentityValue == title.IdentityValue)
                && EntityExternalIds.Any(identity => identity.EntityId == title.EntityId
                    && identity.Provider == title.IdentityNamespace && identity.Value == title.IdentityValue));

    /// <summary>
    /// Characters as PostgreSQL counts them. <see cref="string.Length"/> counts an emoji or a rare ideograph
    /// twice, so never compare it with a length measured in the database.
    /// </summary>
    [DbFunction("char_length", IsBuiltIn = true)]
    internal static int CharacterCount(string text) => text.EnumerateRunes().Count();

    /// <summary>UTF-8 storage length, used to recognize titles that may need accent folding.</summary>
    [DbFunction("octet_length", IsBuiltIn = true)]
    internal static int Utf8Length(string text) => System.Text.Encoding.UTF8.GetByteCount(text);

    /// <summary>Maps to PostgreSQL's built-in translate. The same substitution runs locally for query text.</summary>
    [DbFunction("translate", IsBuiltIn = true)]
    internal static string Translate(string text, string from, string to) {
        var result = new System.Text.StringBuilder(text.Length);
        foreach (var character in text) {
            var index = from.IndexOf(character);
            if (index < 0) result.Append(character);
            else if (index < to.Length) result.Append(to[index]);
        }
        return result.ToString();
    }

    #endregion

    #region Actions - Model

    protected override void OnModelCreating(ModelBuilder modelBuilder) {
        modelBuilder.ConfigureBaseEntityModel();
        modelBuilder.ConfigureEntityRelationshipModel();
        modelBuilder.ConfigureEntityAttachmentModel();
        modelBuilder.ConfigurePrismediaModel();
        modelBuilder.HasDbFunction(() => LowerInAnyScript(default!)).HasTranslation(arguments => new SqlFunctionExpression(
            "lower",
            [new CollateExpression(arguments[0], AnyScriptCollation)],
            nullable: true,
            argumentsPropagateNullability: [true],
            typeof(string),
            arguments[0].TypeMapping));

        // job_runs is mutated concurrently by background worker tasks (claim/progress/complete/fail)
        // and by API endpoints (cancel), so it uses the PostgreSQL xmin system column as an optimistic
        // concurrency token to detect and resolve conflicting writes. xmin already exists on every row,
        // so this maps to it without DDL. Guarded to Npgsql so the in-memory test provider is unaffected.
        if (Database.IsNpgsql()) {
            // A uint, store-generated, concurrency-token property is recognized by the Npgsql convention
            // and mapped to the existing xmin system column without emitting any migration DDL.
            modelBuilder.Entity<JobRunRow>()
                .Property<uint>("Version")
                .IsRowVersion();
            modelBuilder.Entity<JobGraphRow>()
                .Property<uint>("Version")
                .IsRowVersion();
            modelBuilder.Entity<JobResourceStateRow>()
                .Property<uint>("Version")
                .IsRowVersion();
            modelBuilder.Entity<EntityRow>()
                .Property<uint>("Version")
                .IsRowVersion();
            modelBuilder.Entity<UserEntityStateRow>()
                .Property<uint>("Version")
                .IsRowVersion();
            modelBuilder.Entity<EntityConsumptionDayRow>()
                .Property<uint>("Version")
                .IsRowVersion();
        }
    }

    #endregion
}
