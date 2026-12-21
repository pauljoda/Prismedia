using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>A validated turn. A retry cannot forward its attachments to a different model or connection.</summary>
public sealed record AssistantAttachmentBatch(Guid ProviderId, string Model, DateTimeOffset Revision, AssistantAttachment[] Items, string[] Names);

/// <summary>Private temporary files. All reads and writes are scoped to the current principal.</summary>
public interface IAssistantAttachments {
    /// <summary>Reserve a server-generated file identity.</summary>
    Task<AssistantUpload> StartAsync(StartAssistantUpload request, CancellationToken token);
    /// <summary>Append a bounded chunk, or return the existing offset if a retry already landed.</summary>
    Task<AssistantUpload> AppendAsync(Guid id, long offset, long length, Stream body, CancellationToken token);
    /// <summary>Discard a transfer without affecting any imported copy.</summary>
    bool Discard(Guid id);
    /// <summary>Bind only complete, accessible uploads to a permitted connection.</summary>
    Task<AssistantAttachmentBatch> PrepareTurnAsync(AssistantAttachment[] files, AssistantModelSelection? selection, CancellationToken token);
    /// <summary>Return bounded, redacted inputs for this turn only.</summary>
    Task<IReadOnlyList<AssistantModelMessage>> ReadAsync(AssistantAttachmentBatch batch, AssistantModelProfile profile, CancellationToken token);
    /// <summary>List available destination labels without revealing server paths.</summary>
    Task<IReadOnlyList<string>> LibrariesAsync(bool hideNsfw, CancellationToken token);
    /// <summary>Plan a move to a uniquely named, writable library.</summary>
    Task<AssistantFileImport> PreviewAsync(Guid id, string library, string folder, bool hideNsfw, CancellationToken token);
    /// <summary>Publish an approved upload through normal Files checks and discovery.</summary>
    Task ImportAsync(AssistantFileImport file, CancellationToken token);
}

/// <summary>Server-downscaled images explicitly shared by the signed-in user.</summary>
public sealed record AssistantScreenshotMessage(string Text, IReadOnlyList<byte[]> Thumbnails) : AssistantImageMessage(Text, Thumbnails);
