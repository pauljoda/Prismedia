namespace Prismedia.Contracts.Assistant;

/// <summary>Consent for a personal account. No credential is sent to the browser.</summary>
public sealed record ChatGptPermissions(bool PersonalRuntime, bool AllowAutomation, bool Dialogue, bool Artwork, bool Frames, bool Attachments = false);

/// <summary>Starts a new registration or reauthorizes a saved account.</summary>
public sealed record ChatGptStart(Guid? ProviderId, ChatGptPermissions Permissions);

/// <summary>One-time navigation to OpenAI.</summary>
public sealed record ChatGptAuthorization(string AuthorizationUrl);

/// <summary>Either a local receipt or the one-time loopback return address supplied over HTTPS.</summary>
public sealed record ChatGptFinish(string? Receipt = null, string? CallbackUrl = null);

/// <summary>Local registration status. The label identifies the validated account.</summary>
public sealed record ChatGptAccount(Guid ProviderId, string Label, bool Connected, bool Paused, string? Notice);

/// <summary>Result of updating or revoking a local connection.</summary>
public sealed record ChatGptResult(Guid ProviderId, string? Notice);
