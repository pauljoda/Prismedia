namespace Prismedia.Contracts.Assistant;

/// <summary>Identifies the source version and destination of a single user-initiated scene check.</summary>
public sealed record AssistantSceneConsent(Guid ProviderId, string ProviderName, string Model, string SourceStamp, bool UsesPlan);

/// <summary>Approved check of the cited moment, or a sparse overview when the result has no time.</summary>
public sealed record AssistantSceneRequest(AssistantSceneConsent Consent, double? Seconds, bool ShowNsfw);
