namespace Prismedia.Contracts.Assistant;

/// <summary>Starts a private upload without any destination in the library.</summary>
public sealed record StartAssistantUpload(string Name, long Bytes);

/// <summary>Authoritative offset for continuing a large transfer after a lost response.</summary>
public sealed record AssistantUpload(Guid Id, string Name, long Bytes, long Received, DateTimeOffset ExpiresAt);

/// <summary>A file explicitly attached to one turn. Sharing its contents is a separate choice.</summary>
public sealed record AssistantAttachment(Guid Id, bool ShareContent);

/// <summary>A staged item and the exact library destination submitted for approval.</summary>
public sealed record AssistantFileImport(Guid UploadId, string Name, long Bytes, Guid RootId, string Library, string Folder,
    bool HideNsfw, string DestinationStamp);
