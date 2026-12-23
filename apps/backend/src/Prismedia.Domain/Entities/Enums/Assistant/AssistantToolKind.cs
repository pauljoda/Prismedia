namespace Prismedia.Domain.Entities;

/// <summary>
/// Identity of a tool in the assistant registry. The code is the name the model and external
/// agents call; it is never retyped elsewhere.
/// </summary>
public enum AssistantToolKind {
    /// <summary>Searches dialogue, overviews and titles across the caller's visible library for a described moment.</summary>
    [Code("search_moments")]
    SearchMoments,

    /// <summary>Finds series, films and videos in the library by title or alternative title.</summary>
    [Code("find_titles")]
    FindTitles,

    /// <summary>Rechecks titles shown in an earlier reply of this conversation.</summary>
    [Code("recall_titles")]
    RecallTitles,

    /// <summary>Reads one Entity's title, numbering, overview, parent and file summary.</summary>
    [Code("get_entity")]
    GetEntity,

    /// <summary>Lists the seasons or episodes beneath a series or season with numbering and ownership.</summary>
    [Code("list_children")]
    ListChildren,

    /// <summary>Reads timed dialogue around a moment in one video.</summary>
    [Code("read_transcript")]
    ReadTranscript,

    /// <summary>Looks up a series' episodes in configured metadata providers, including ones not in the library.</summary>
    [Code("search_provider_episodes")]
    SearchProviderEpisodes,

    /// <summary>Finds a title in metadata providers from a pasted link or a name.</summary>
    [Code("find_provider_titles")]
    FindProviderTitles,

    /// <summary>Proposes requesting one provider title that may not be in the library yet.</summary>
    [Code("request_provider_title")]
    RequestProviderTitle,

    /// <summary>Investigates a series' catalog: numbering, duplicate owners, shared files and stale acquisition state.</summary>
    [Code("investigate_series")]
    InvestigateSeries,

    /// <summary>Prepares a request for eligible gaps identified by a series check in the same run.</summary>
    [Code("request_missing_episodes")]
    RequestMissingEpisodes,

    /// <summary>Probes one file's streams and display geometry.</summary>
    [Code("probe_file")]
    ProbeFile,

    /// <summary>Explains whether a playback problem comes from the file or from a player.</summary>
    [Code("diagnose_playback")]
    DiagnosePlayback,

    /// <summary>Fully decodes one file and records a receipt tied to its exact bytes.</summary>
    [Code("verify_file")]
    VerifyFile,

    /// <summary>Extracts aspect-correct still frames from a file at given times.</summary>
    [Code("extract_frames")]
    ExtractFrames,

    /// <summary>Compares a candidate file with the owned original on aligned frames, audio and duration.</summary>
    [Code("compare_files")]
    CompareFiles,

    /// <summary>Previews a catalog repair such as archiving a duplicate season.</summary>
    [Code("preview_catalog_repair")]
    PreviewCatalogRepair,

    /// <summary>Lists the person's own collections that titles can be added to.</summary>
    [Code("list_collections")]
    ListCollections,

    /// <summary>Proposes marking titles watched or unwatched.</summary>
    [Code("mark_watched")]
    MarkWatched,

    /// <summary>Proposes adding titles to or removing them from favorites.</summary>
    [Code("set_favorite")]
    SetFavorite,

    /// <summary>Proposes setting or clearing a rating.</summary>
    [Code("rate_titles")]
    RateTitles,

    /// <summary>Proposes adding titles to a collection, new or existing.</summary>
    [Code("add_to_collection")]
    AddToCollection,

    /// <summary>Proposes requesting wanted titles.</summary>
    [Code("request_titles")]
    RequestTitles,

    /// <summary>Lists what the person is part-way through.</summary>
    [Code("continue_watching")]
    ContinueWatching,

    /// <summary>Lists what the person finished most recently.</summary>
    [Code("recently_watched")]
    RecentlyWatched,

    /// <summary>Lists what was added to the library most recently.</summary>
    [Code("recently_added")]
    RecentlyAdded,

    /// <summary>Searches the app's own commands and views by what they do.</summary>
    [Code("find_app_actions")]
    FindAppActions,

    /// <summary>Reads one app command's parameters and request shape.</summary>
    [Code("describe_app_action")]
    DescribeAppAction,

    /// <summary>Reads app state through one of the app's own read commands, as the person.</summary>
    [Code("read_app")]
    ReadApp,

    /// <summary>Proposes running one of the app's own commands that changes something.</summary>
    [Code("propose_app_action")]
    ProposeAppAction,

    /// <summary>Looks up a small set of matching preferences and effective values.</summary>
    [Code("find_settings")]
    FindSettings,

    /// <summary>Previews one validated preference change for administrator approval.</summary>
    [Code("propose_setting")]
    ProposeSetting,

    /// <summary>Explicit chat attachments, separate from library media.</summary>
    [Code("propose_import_attachment")]
    ImportAttachment,

    /// <summary>Looks up the caller's previous decisions and authorized background activity.</summary>
    [Code("read_activity")]
    ReadActivity,

    /// <summary>Lists library items that fit a description: kind, genre, people, state, length or year.</summary>
    [Code("browse_library")]
    BrowseLibrary,

    /// <summary>Totals the person's own watching, listening and reading over a period.</summary>
    [Code("read_stats")]
    ReadStats,

    /// <summary>Proposes taking titles out of one of the person's collections.</summary>
    [Code("remove_from_collection")]
    RemoveFromCollection,

    /// <summary>Proposes correcting a title's name, description, release date or tags.</summary>
    [Code("edit_details")]
    EditDetails
}
