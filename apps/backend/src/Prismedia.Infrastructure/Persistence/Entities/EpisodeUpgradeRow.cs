namespace Prismedia.Infrastructure.Persistence.Entities;

/// <summary>Durable link between the approved plan, its ordinary acquisition child and one recoverable original.</summary>
public sealed class EpisodeUpgradeRow {
    public Guid ChildId { get; set; }
    public Guid ParentId { get; set; }
    public Guid SeriesId { get; set; }
    public Guid EpisodeId { get; set; }
    public Guid Revision { get; set; }
    public string Title { get; set; } = "";
    public string Release { get; set; } = "";
    public bool RequireDialogueImprovement { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? InstalledAt { get; set; }
    public DateTimeOffset? RestoredAt { get; set; }
    public DateTimeOffset? ExpiredAt { get; set; }
    public string? ReceiptJson { get; set; }
}
