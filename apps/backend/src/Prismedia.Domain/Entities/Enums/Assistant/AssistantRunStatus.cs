namespace Prismedia.Domain.Entities;

/// <summary>Lifecycle of one assistant run: a single turn of chat or one managed-series cycle.</summary>
public enum AssistantRunStatus {
    /// <summary>Accepted and waiting for the worker to claim it.</summary>
    [Code("queued")]
    Queued,

    /// <summary>The worker is executing the agent loop.</summary>
    [Code("running")]
    Running,

    /// <summary>Paused until a person approves or rejects a proposed action.</summary>
    [Code("awaiting-approval")]
    AwaitingApproval,

    /// <summary>Finished with an answer.</summary>
    [Code("completed")]
    Completed,

    /// <summary>Stopped by an error, an exhausted budget or an interrupted worker.</summary>
    [Code("failed")]
    Failed,

    /// <summary>Stopped because a person cancelled it.</summary>
    [Code("cancelled")]
    Cancelled,

    /// <summary>Finish the current step, then release the worker.</summary>
    [Code("pausing")]
    Pausing,

    /// <summary>Stopped at a checkpoint until the owner resumes or cancels.</summary>
    [Code("paused")]
    Paused
}
