using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant.Tools;

/// <summary>One-based attachment number and an existing library label. Folder is relative to the library.</summary>
public sealed record ImportAttachmentArgs(int Number, string? Library = null, string? Folder = null);

/// <summary>Only offers a move for an item explicitly attached to this message.</summary>
public sealed class ImportAttachmentTool(IAssistantAttachments storage, IAssistantProposalStore proposals, TimeProvider clock)
    : AssistantTool<ImportAttachmentArgs> {
    /// <inheritdoc />
    protected override bool AdminOnly => true;
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.ImportAttachment;
    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Command;
    /// <inheritdoc />
    protected override string Description => "Propose moving a numbered attachment into a library. Omit library to list destinations. Use an optional relative folder. Always requires approval.";

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(ImportAttachmentArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        if (!context.Authority.IsAdmin || arguments.Number < 1 || arguments.Number > context.Attachments.Count)
            return AssistantToolOutcome.Failed("Choose an attachment from this message.");
        if (string.IsNullOrWhiteSpace(arguments.Library)) {
            var names = await storage.LibrariesAsync(context.HideNsfw, cancellationToken);
            return new(System.Text.Json.JsonSerializer.Serialize(names), Output(names));
        }
        try {
            var file = await storage.PreviewAsync(context.Attachments[arguments.Number - 1].Id, arguments.Library,
                arguments.Folder ?? string.Empty, context.HideNsfw, cancellationToken);
            var destination = string.IsNullOrEmpty(file.Folder) ? file.Library : $"{file.Library}/{file.Folder}";
            var summary = $"Move {file.Name} ({file.Bytes:N0} bytes) into {destination}";
            var item = new AssistantProposal(Guid.CreateVersion7(clock.GetUtcNow()), context.RunId, context.UserId,
                AssistantActionKind.ImportAttachment, summary, [], new AssistantProposalValues(Import: file), AssistantProposalStatus.Pending, null);
            await proposals.AddAsync(item, cancellationToken);
            var view = item.ToView();
            context.Proposed(view);
            return new("Waiting for approval. No files have moved.", Output(view));
        } catch (AssistantRunException error) { return AssistantToolOutcome.Failed(error.Message); }
    }
}
