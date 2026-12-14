using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Entities;
using Prismedia.Application.Requests;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Requests;

public sealed partial class WantedEntityWriter {
    /// <summary>One existing child with everything a request can recognize it by.</summary>
    private sealed record ExistingChild(
        EntityRow Row,
        IReadOnlySet<ExternalIdentity> Identities,
        string TitleKey,
        int? Number);

    /// <summary>
    /// Finds the existing child each request stands for, in request order, or null when the child has
    /// to be created. Evidence is applied to the whole batch from strongest to weakest, so a weak match
    /// never takes a child that another request identifies better: the reviewed target, the provider
    /// identity, the title together with the number, the title alone, and last the number alone.
    /// </summary>
    /// <remarks>
    /// Two siblings can carry the same identity, for example when both were identified as one episode.
    /// The sibling that owns a file then stands for the request. Failing here instead would stop the
    /// search for every other child of the same parent.
    /// </remarks>
    private async Task<IReadOnlyList<ExistingChild?>> MatchExistingChildrenAsync(
        Guid parentEntityId,
        EntityKind parentKind,
        EntityKind kind,
        IReadOnlyList<WantedEntityEnsureRequest> requests,
        CancellationToken cancellationToken) {
        var children = await LoadExistingChildrenAsync(
            parentEntityId,
            SiblingNumberPositionCode(kind, parentKind),
            kind,
            requests,
            cancellationToken);
        var matches = new ExistingChild?[requests.Count];
        var claimed = new HashSet<Guid>();

        for (var index = 0; index < requests.Count; index++) {
            var request = requests[index];
            var identified = children.Where(child => child.Identities.Contains(request.Identity)).ToArray();
            var preferred = children.FirstOrDefault(child => child.Row.Id == request.PreferredEntityId);
            if (preferred is not null && identified.Length > 0 && !identified.Contains(preferred)) {
                // The review chose one child while the identity belongs to another. Only a person can
                // settle that, so neither is picked.
                throw new ExternalIdentityAmbiguityException(kind, new ExternalIdentityResolution(
                    identified.Append(preferred)
                        .Select(child => new ExternalIdentityMatch(child.Row.Id, [request.Identity]))
                        .ToArray()));
            }

            matches[index] = preferred ?? identified.FirstOrDefault();
            claimed.UnionWith(identified.Select(child => child.Row.Id));
            if (preferred is not null) {
                claimed.Add(preferred.Row.Id);
            }
        }

        var titleKeys = requests.Select(request => TitleMatchKey(kind, request.Title)).ToArray();
        ClaimRemaining((index, child) => SameTitle(index, child) && SameNumber(index, child));
        ClaimRemaining(SameTitle);
        ClaimRemaining((index, child) => SameNumber(index, child) && !IsIdentifiedAsAnother(index, child));
        return matches;

        void ClaimRemaining(Func<int, ExistingChild, bool> isMatch) {
            for (var index = 0; index < requests.Count; index++) {
                if (matches[index] is not null) {
                    continue;
                }

                var child = children.FirstOrDefault(candidate =>
                    !claimed.Contains(candidate.Row.Id) && isMatch(index, candidate));
                if (child is not null) {
                    matches[index] = child;
                    claimed.Add(child.Row.Id);
                }
            }
        }

        bool SameTitle(int index, ExistingChild child) =>
            titleKeys[index].Length > 0 && child.TitleKey == titleKeys[index];

        bool SameNumber(int index, ExistingChild child) =>
            requests[index].SiblingNumber is { } number && child.Number == number;

        // A child that already carries another value from the same provider is a different item, even
        // when its file is numbered like the requested one.
        bool IsIdentifiedAsAnother(int index, ExistingChild child) =>
            child.Identities.Any(identity => identity.Namespace == requests[index].Identity.Namespace);
    }

    /// <summary>
    /// Loads every child of one kind beneath the parent. Children that own a file come first, then the
    /// oldest, so the first candidate for any evidence is the one the library should keep using.
    /// </summary>
    private async Task<IReadOnlyList<ExistingChild>> LoadExistingChildrenAsync(
        Guid parentEntityId,
        string? numberPositionCode,
        EntityKind kind,
        IReadOnlyList<WantedEntityEnsureRequest> requests,
        CancellationToken cancellationToken) {
        var kindCode = kind.ToCode();
        var rows = await db.Entities
            .Where(row => row.KindCode == kindCode && row.ParentEntityId == parentEntityId)
            .ToArrayAsync(cancellationToken);
        if (rows.Length == 0) {
            return [];
        }

        var ids = rows.Select(row => row.Id).ToArray();
        var namespaces = requests.Select(request => request.Identity.Namespace).Distinct().ToArray();
        var identities = (await db.EntityExternalIds.AsNoTracking()
                .Where(row => ids.Contains(row.EntityId)
                    && namespaces.Contains(row.Provider.Trim().ToLower()))
                .ToArrayAsync(cancellationToken))
            .Select(row => (row.EntityId, Identity: TryIdentity(row.Provider, row.Value)))
            .Where(pair => pair.Identity is not null)
            .ToLookup(pair => pair.EntityId, pair => pair.Identity!);
        var numbers = numberPositionCode is null
            ? []
            : await db.EntityPositions.AsNoTracking()
                .Where(row => ids.Contains(row.EntityId) && row.Code == numberPositionCode)
                .ToDictionaryAsync(row => row.EntityId, row => row.Value, cancellationToken);
        var sourceBackedIds = await sourceOwnership.ResolveAsync(ids, cancellationToken);

        return rows
            .OrderByDescending(row => sourceBackedIds.Contains(row.Id))
            .ThenBy(row => row.CreatedAt)
            .ThenBy(row => row.Id)
            .Select(row => new ExistingChild(
                row,
                identities[row.Id].ToHashSet(),
                TitleMatchKey(kind, row.Title),
                numbers.TryGetValue(row.Id, out var number) ? number : FallbackNumber(row)))
            .ToArray();

        // Scans leave the sort order at zero when a file has no number, so zero is not evidence.
        int? FallbackNumber(EntityRow row) =>
            numberPositionCode is not null && row.SortOrder is > 0 ? row.SortOrder : null;
    }

    /// <summary>
    /// The position that numbers a child inside this parent, or null when its number is no evidence. An
    /// episode number only identifies an episode inside a season; directly beneath a series every season
    /// repeats it.
    /// </summary>
    private static string? SiblingNumberPositionCode(EntityKind kind, EntityKind parentKind) =>
        kind == EntityKind.VideoEpisode && parentKind != EntityKind.VideoSeason
            ? null
            : EntityKindRegistry.Describe(kind).SiblingNumberPositionCode;
}
