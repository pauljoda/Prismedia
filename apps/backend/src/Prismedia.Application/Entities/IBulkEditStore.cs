using Prismedia.Contracts.Entities;

namespace Prismedia.Application.Entities;

/// <summary>Administrator-only preview and transactional per-item edits with owner-scoped, retryable undo.</summary>
public interface IBulkEditStore {
    /// <summary>Check visibility, ownership and current tags without changing the library.</summary>
    Task<BulkEditPreview> PreviewAsync(PreviewBulkEditRequest request, bool hideNsfw, CancellationToken cancellationToken);
    /// <summary>Apply only the previewed change and record its exact inverse in the same transaction.</summary>
    Task<BulkEditResult> ApplyAsync(ApplyBulkEditRequest request, bool hideNsfw, CancellationToken cancellationToken);
    /// <summary>Restore this operation's changes only when no subsequent edit has intervened.</summary>
    Task<BulkEditResult> UndoAsync(UndoBulkEditRequest request, bool hideNsfw, CancellationToken cancellationToken);
}

/// <summary>Selection size and intent checks shared by all bulk curation endpoints.</summary>
public static class BulkEditValidation {
    private const int Limit = 200;

    /// <summary>Selections must be bounded and unambiguous, with no repeated items or contradictory tag changes.</summary>
    public static bool IsValid(PreviewBulkEditRequest request) =>
        request.EntityIds is { Length: > 0 and <= Limit } && UniqueIds(request.EntityIds) &&
        ValidEdit(request.AddTagIds, request.RemoveTagIds, request.MarkOrganized);

    /// <summary>Require an operation identity and a preview token. Stale tokens are handled as per-item skips.</summary>
    public static bool IsValid(ApplyBulkEditRequest request) =>
        request.OperationId != Guid.Empty && request.EntityId != Guid.Empty &&
        !string.IsNullOrWhiteSpace(request.Revision) && request.Revision.Length <= 64 &&
        ValidEdit(request.AddTagIds, request.RemoveTagIds, request.MarkOrganized);

    /// <summary>Only the operation and item identities are accepted as undo instructions.</summary>
    public static bool IsValid(UndoBulkEditRequest request) =>
        request.OperationId != Guid.Empty && request.EntityId != Guid.Empty;

    private static bool ValidEdit(Guid[]? add, Guid[]? remove, bool mark) =>
        add is { Length: <= Limit } && remove is { Length: <= Limit } &&
        add.Length + remove.Length <= Limit && (mark || add.Length + remove.Length > 0) &&
        UniqueIds([.. add, .. remove]);

    private static bool UniqueIds(Guid[] ids) => !ids.Contains(Guid.Empty) && ids.Distinct().Count() == ids.Length;
}
