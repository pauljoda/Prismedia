using Prismedia.Application.Settings;
using Prismedia.Contracts.System;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Acquisition;

/// <summary>Applies current request and ownership facts to profile rules at both search and automatic grab boundaries.</summary>
public static class AcquisitionRuleContext {
    /// <summary>Builds the same decision context without encoding request-specific facts into a saved profile.</summary>
    public static BookAcquisitionRules Apply(BookAcquisitionRules rules, AcquisitionSearchInput input,
        UpgradeOwnedQuality? owned, ProperDownloadPolicy properPolicy, IReadOnlyList<DownloadProtocol> protocols) {
        rules = rules with {
            TargetTitle = input.WorkTitle,
            TargetSeriesTitle = input.Kind is EntityKind.ComicVolume or EntityKind.ComicInstallment or EntityKind.AudioTrack
                ? input.Series : null,
            TargetInstallmentNumber = input.Kind == EntityKind.ComicInstallment
                ? ComicInstallmentNumber.Parse(input.InstallmentLabel) ?? BookReleaseTokens.ParseInstallment(input.Title) : null,
            TargetAlternativeTitles = input.AlternativeWorkTitles,
            TargetEpisodeTitle = input.EpisodeNumber is null ? null : input.Title,
            TargetTrackTitle = input.Kind == EntityKind.AudioTrack ? input.Title : null,
            TargetAbsoluteEpisodeNumber = input.EpisodeNumber is null ? null : input.AbsoluteEpisodeNumber,
            TargetEpisodeCatalog = input.EpisodeCatalog,
            TargetYear = input.Year, TargetAuthor = input.Author, BookRendition = input.BookRendition,
            ProperPolicy = properPolicy, AllowedProtocols = protocols
        };
        if (input.SeasonNumber is not null) rules = rules with { SeasonNumber = input.SeasonNumber, EpisodeNumber = input.EpisodeNumber };
        if (input.VolumeNumber is not null) rules = rules with { VolumeNumber = input.VolumeNumber };
        return owned is null ? rules : rules with {
            IsUpgradeSearch = true, OwnedQuality = owned.BookRank ?? default, OwnedMediaQuality = owned.MediaQualityCode,
            OwnedMediaRevision = owned.MediaRevision, OwnedFormatScore = owned.FormatScore, OwnedHasSubtitles = owned.HasSubtitles,
            OwnedVideoResolutionTier = owned.VideoResolutionTier, OwnedVideoSourceShared = owned.VideoSourceShared,
            RequireDialogueImprovement = owned.RequireDialogueImprovement,
            OwnedAudiobookShape = owned.AudiobookShape
        };
    }
}

/// <summary>Rechecks a stored candidate before a new automatic downloader handoff.</summary>
public interface IAcquisitionCandidateValidator {
    /// <summary>Returns current rejection reasons; explicit manual grabs and existing handoff reconciliation bypass this boundary.</summary>
    Task<IReadOnlyList<ReleaseRejectionReason>> ValidateAsync(Guid acquisitionId, AcquisitionQueueCandidate candidate, CancellationToken cancellationToken);
}

/// <summary>Uses the search decision engine with fresh profile, request, protocol, and owned-quality facts.</summary>
public sealed class AcquisitionCandidateValidator(
    IAcquisitionStore acquisitions, IBookAcquisitionProfileStore profiles, IDownloadClientConfigStore downloadClients,
    IAcquisitionPolicyRegistry policies, SettingsService settings, IAcquisitionReleaseInventory? inventory = null,
    HeldAcquisitionCandidatePolicy? heldCandidates = null) : IAcquisitionCandidateValidator {
    /// <inheritdoc />
    public async Task<IReadOnlyList<ReleaseRejectionReason>> ValidateAsync(Guid acquisitionId, AcquisitionQueueCandidate candidate, CancellationToken cancellationToken) {
        var input = await acquisitions.GetSearchInputAsync(acquisitionId, cancellationToken)
            ?? throw new AcquisitionConfigurationException(ApiProblemCodes.AcquisitionNotFound, "The request no longer exists.");
        var owned = await acquisitions.GetUpgradeOwnedQualityAsync(acquisitionId, cancellationToken);
        if (owned is { RequireDialogueImprovement: true }
            && !(await Assistant.UpgradeSignals.ReadAsync(settings, cancellationToken)).CanTryDialogue)
            return [ReleaseRejectionReason.NotAnUpgrade];
        var rules = AcquisitionRuleContext.Apply(
            await profiles.GetRulesAsync(input.ProfileId, input.Kind, cancellationToken), input,
            owned,
            (await settings.GetProperDownloadSettingsAsync(cancellationToken)).Policy,
            await downloadClients.GetEnabledProtocolsAsync(cancellationToken));
        var release = new IndexerRelease(candidate.Title, candidate.SizeBytes, candidate.Seeders, candidate.Peers,
            candidate.Protocol, candidate.DownloadUrl, candidate.MagnetUrl, candidate.InfoHash, candidate.InfoUrl,
            candidate.Language, candidate.PublishedAt) { KnownFileNames = inventory?.ReadFileNames(candidate.DownloadUrl) ?? [] };
        var result = policies.Get(input.Kind).DecisionEngineFor(input.Kind).Evaluate(
            [(release, candidate.IndexerConfigId, candidate.IndexerName)], rules, new HashSet<string>()).SingleOrDefault();
        if (input.RecoveryOfAcquisitionId is not null && result is { Accepted: true }) {
            if (heldCandidates is null) return [ReleaseRejectionReason.NotAnUpgrade];
            result = (await heldCandidates.FilterAsync(input, [result], cancellationToken)).Single();
        }
        return result is { Accepted: true } ? [] : result?.Rejections is { Count: > 0 } reasons
            ? reasons : [ReleaseRejectionReason.UnsupportedFormat];
    }
}
