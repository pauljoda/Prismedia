namespace Prismedia.Contracts.Entities;

/// <summary>Preview a single curation change across an ordered selection of library items.</summary>
public sealed record PreviewBulkEditRequest(Guid[] EntityIds, Guid[] AddTagIds, Guid[] RemoveTagIds, bool MarkOrganized);

/// <summary>One result per requested ID, in request order.</summary>
public sealed record BulkEditPreview(BulkEditPreviewItem[] Items);

/// <summary>The opaque revision binds the proposed edit to this item and administrator. Skipped items omit private data.</summary>
public sealed record BulkEditPreviewItem(Guid EntityId, string? Revision, bool WillChange, bool Skipped, string? Title);

/// <summary>Apply one previewed change. Keep the operation ID stable across retries and the entire selection.</summary>
public sealed record ApplyBulkEditRequest(Guid OperationId, Guid EntityId, string Revision,
    Guid[] AddTagIds, Guid[] RemoveTagIds, bool MarkOrganized);

/// <summary>Reverse one item using the current administrator's durable receipt.</summary>
public sealed record UndoBulkEditRequest(Guid OperationId, Guid EntityId);

/// <summary>Reports the original outcome on retry. A skip indicates an unavailable or conflicting item.</summary>
public sealed record BulkEditResult(bool Changed, bool Skipped);
