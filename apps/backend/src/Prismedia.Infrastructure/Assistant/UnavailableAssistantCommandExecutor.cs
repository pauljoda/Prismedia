using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>
/// Stand-in outside the API. Approved app commands only ever run in the API, in the approving
/// person's own request.
/// </summary>
public sealed class UnavailableAssistantCommandExecutor : IAssistantCommandExecutor {
    /// <inheritdoc />
    public Task<AssistantCommandResult> ExecuteAsync(AssistantAppCommand command, CancellationToken cancellationToken) =>
        Task.FromResult(new AssistantCommandResult(false, 503, "App commands run only in the API."));
}
