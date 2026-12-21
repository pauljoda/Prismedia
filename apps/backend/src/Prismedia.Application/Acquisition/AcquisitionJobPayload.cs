using System.Text.Json;

namespace Prismedia.Application.Acquisition;

/// <summary>
/// Payload for acquisition background jobs (search, monitor, import): the acquisition id they act on.
/// <see cref="AllowFormatChange"/> rides only on a manual retry-import — the user's explicit consent for
/// an upgrade that swaps the owned file's format; absent (false) on every automatic enqueue.
/// <see cref="ManualRetry"/> marks any user-initiated retry-import ("import anyway"): it bypasses the
/// wrong-content hold (the user reviewed the payload) but never the dangerous-file hold.
/// <see cref="ManualReview"/> prevents a user-triggered search from auto-queueing a result, while
/// <see cref="CustomQuery"/> replaces the generated query ladder with the exact reviewed term.
/// <see cref="ManualFileMappings"/> carries exact reviewed file-to-Entity choices into the import worker;
/// unlike a generic retry, non-empty mappings may import verified safe media from a payload that also
/// contains a dangerous companion file, while the dangerous path itself remains blocked.
/// </summary>
public sealed record AcquisitionJobPayload(
    Guid AcquisitionId,
    bool AllowFormatChange = false,
    bool ManualRetry = false,
    bool ManualReview = false,
    string? CustomQuery = null,
    IReadOnlyList<ManualImportFileMapping>? ManualFileMappings = null, Guid? ContentMonitorId = null) {
    public static string Serialize(
        Guid acquisitionId,
        bool allowFormatChange = false,
        bool manualRetry = false,
        bool manualReview = false,
        string? customQuery = null,
        IReadOnlyList<ManualImportFileMapping>? manualFileMappings = null, Guid? contentMonitorId = null) =>
        JsonSerializer.Serialize(new AcquisitionJobPayload(
            acquisitionId,
            allowFormatChange,
            manualRetry,
            manualReview,
            string.IsNullOrWhiteSpace(customQuery) ? null : customQuery.Trim(),
            manualFileMappings, contentMonitorId));

    public static AcquisitionJobPayload Parse(string payloadJson) =>
        JsonSerializer.Deserialize<AcquisitionJobPayload>(payloadJson)
            ?? throw new InvalidOperationException("Acquisition job payload is missing or invalid.");
}
