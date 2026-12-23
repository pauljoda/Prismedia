namespace Prismedia.Domain.Entities;

/// <summary>
/// How entities of one kind take part in non-destructive picture settings: whether they accept a
/// profile, whose profile they fall back to, and which descendants preview it.
/// </summary>
public sealed record EntityPictureEditing {
    #region Static Variables

    /// <summary>For kinds with no picture to adjust.</summary>
    public static EntityPictureEditing None { get; } = new(acceptsProfile: false, [], null, null, false);

    #endregion

    #region Variables

    /// <summary>
    /// Direct structural parents whose profile applies when this entity has none. Inheritance follows
    /// the media hierarchy, never a collection, tag or other association.
    /// </summary>
    public IReadOnlyList<EntityKind> InheritsFrom { get; }

    /// <summary>Descendant kind whose source files preview this entity's profile, or null when it is its own source.</summary>
    public EntityKind? SourceKind { get; }

    /// <summary>Child kind that can sit between this entity and its sources, or null when sources are always direct children.</summary>
    public EntityKind? SourceGroupKind { get; }

    /// <summary>Whether an entity of this kind may own a picture profile.</summary>
    public bool AcceptsProfile { get; }

    /// <summary>Whether this entity's title labels the sources listed beneath it.</summary>
    public bool LabelsSources { get; }

    #endregion

    #region Constructors

    private EntityPictureEditing(
        bool acceptsProfile,
        IReadOnlyList<EntityKind> inheritsFrom,
        EntityKind? sourceKind,
        EntityKind? sourceGroupKind,
        bool labelsSources) {
        InheritsFrom = Array.AsReadOnly(inheritsFrom.ToArray());
        SourceKind = sourceKind;
        SourceGroupKind = sourceGroupKind;
        AcceptsProfile = acceptsProfile;
        LabelsSources = labelsSources;
    }

    #endregion

    #region Actions - Creation

    /// <summary>Describes a kind whose own file is adjusted.</summary>
    /// <param name="inheritsFrom">Direct parent kinds whose profile applies when this one has none.</param>
    public static EntityPictureEditing OwnSource(params EntityKind[] inheritsFrom) =>
        new(acceptsProfile: true, inheritsFrom, null, null, false);

    /// <summary>Describes a structural container whose profile applies to the sources beneath it.</summary>
    /// <param name="sourceKind">Descendant kind that owns the adjusted files.</param>
    /// <param name="sourceGroupKind">Optional child kind that can sit between the container and its sources.</param>
    /// <param name="labelsSources">Whether the container's title labels its sources.</param>
    /// <param name="inheritsFrom">Direct parent kinds whose profile applies when this one has none.</param>
    public static EntityPictureEditing Container(
        EntityKind sourceKind,
        EntityKind? sourceGroupKind = null,
        bool labelsSources = false,
        params EntityKind[] inheritsFrom) =>
        new(acceptsProfile: true, inheritsFrom, sourceKind, sourceGroupKind, labelsSources);

    #endregion
}
