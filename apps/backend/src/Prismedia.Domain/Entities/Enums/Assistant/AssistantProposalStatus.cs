namespace Prismedia.Domain.Entities;

/// <summary>Where a proposed assistant action stands.</summary>
public enum AssistantProposalStatus {
    /// <summary>Waiting for the person to approve or decline it.</summary>
    [Code("pending")]
    Pending,

    /// <summary>Approved and applied.</summary>
    [Code("applied")]
    Applied,

    /// <summary>Declined; nothing changed.</summary>
    [Code("declined")]
    Declined,

    /// <summary>Approved, but applying it failed.</summary>
    [Code("failed")]
    Failed,

    /// <summary>Applied, then reversed by the person.</summary>
    [Code("undone")]
    Undone,

    /// <summary>Approval claimed, but the server has not confirmed completion.</summary>
    [Code("applying")]
    Applying
}
