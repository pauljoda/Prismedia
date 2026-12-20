using Prismedia.Application.Acquisition;

namespace Prismedia.Application.Assistant;

/// <summary>Protects only assistant-owned upgrades. Ordinary acquisition behavior is unchanged.</summary>
public interface IEpisodeRecovery {
    /// <summary>Binds one approval and original hash to the prepared acquisition before decoding begins.</summary>
    Task<string?> PrepareAsync(Guid childId, UpgradeReplaceTarget target, AtomicUpgradeCheckpoint checkpoint, MediaUpgradePayloadInspection? inspection, CancellationToken token);
    /// <summary>Records local media evidence outside the catalog transaction and returns a hold reason on failure.</summary>
    Task<string?> ReviewMediaAsync(Guid childId, AtomicUpgradeCheckpoint checkpoint, CancellationToken token);
    /// <summary>Rechecks the approved plan and both hashes after verification, just before the swap.</summary>
    Task<string?> ValidateAsync(Guid childId, AtomicUpgradeCheckpoint checkpoint, CancellationToken token);
    /// <summary>Checks the installed and retained bytes under the acquisition transaction.</summary>
    Task InstalledAsync(Guid childId, AtomicUpgradeCheckpoint checkpoint, CancellationToken token);
    /// <summary>Returns true when the original belongs to the protected 30-day bin.</summary>
    Task<bool> RetainAsync(Guid childId, AtomicUpgradeCheckpoint checkpoint, CancellationToken token);
    /// <summary>Restores only the unchanged, exclusively owned episode from a verified original.</summary>
    Task<bool> RestoreAsync(Guid seriesId, Guid childId, bool hideNsfw, CancellationToken token);
    /// <summary>Expires only receipts whose recorded recovery deadline has elapsed.</summary>
    Task ExpireAsync(CancellationToken token);
}

/// <summary>Reads only the measured moments from a verified recovery pair.</summary>
public interface IEpisodeEvidence {
    /// <summary>Returns no media when either file, ownership, visibility or retention has changed.</summary>
    Task<Contracts.Assistant.EpisodeEvidence?> CompareAsync(Guid seriesId, Guid childId, bool hideNsfw, CancellationToken token);
}
