using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Photos;
using Prismedia.Contracts.Photos;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Entities;

/// <summary>Review reads for photos, over the same photos the timeline shows.</summary>
public sealed partial class EfEntityReadService : IPhotoReviewReader {
    /// <inheritdoc />
    public async Task<PhotoReviewListsResponse> CountReviewListsAsync(PhotoQuery query, CancellationToken cancellationToken) {
        var photos = (await FilterPhotosAsync(query, cancellationToken)).Query;
        var looks = await ReadLooksAsync(photos, cancellationToken);
        var counts = new List<PhotoReviewListCount>();
        foreach (var list in Enum.GetValues<PhotoReviewList>()) {
            counts.Add(new PhotoReviewListCount(list, IsGrouped(list)
                ? Group(looks, list).Count
                : await InReviewList(photos, list).CountAsync(cancellationToken)));
        }
        return new PhotoReviewListsResponse(counts);
    }

    /// <inheritdoc />
    public async Task<PhotoGroupsResponse> ListPhotoGroupsAsync(
        PhotoQuery query,
        PhotoReviewList list,
        int limit,
        CancellationToken cancellationToken) {
        var (photos, enforceLibraryVisibility) = await FilterPhotosAsync(query, cancellationToken);
        var groups = Group(await ReadLooksAsync(photos, cancellationToken), list);
        var page = groups.Take(Math.Clamp(limit, 1, MaxPageSize)).ToArray();
        var ids = page.SelectMany(group => group).Distinct().ToArray();
        var rows = await _db.Entities.AsNoTracking().Where(entity => ids.Contains(entity.Id)).ToArrayAsync(cancellationToken);
        var thumbnails = (await ProjectThumbnailsAsync(rows, query.HideNsfw, enforceLibraryVisibility, cancellationToken))
            .ToDictionary(thumbnail => thumbnail.Id);
        var facts = await ReadGroupFactsAsync(ids, cancellationToken);

        return new PhotoGroupsResponse(
            page.Select(group => new PhotoGroup(BestFirst(
                    group.Where(id => thumbnails.ContainsKey(id) && facts.ContainsKey(id))
                        .Select(id => facts[id] with { Photo = thumbnails[id] }),
                    list)))
                .ToArray(),
            groups.Count);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> ListNewPhotoIdsAsync(PhotoQuery query, CancellationToken cancellationToken) {
        var photos = (await FilterPhotosAsync(query, cancellationToken)).Query;
        return await InReviewList(photos, PhotoReviewList.New).Select(photo => photo.Id).ToArrayAsync(cancellationToken);
    }

    /// <summary>Lists that hold groups of photos instead of single ones.</summary>
    private static bool IsGrouped(PhotoReviewList list) => list is PhotoReviewList.Similar or PhotoReviewList.Duplicates;

    private IQueryable<EntityRow> InReviewList(IQueryable<EntityRow> photos, PhotoReviewList list) => list switch {
        PhotoReviewList.New => photos.Where(photo => !photo.IsOrganized),
        PhotoReviewList.Untagged => photos.Where(photo => !PhotoTagLinks.Any(link => link.EntityId == photo.Id)),
        PhotoReviewList.NoDate => photos.Where(photo => !_db.ImageDetails.Any(detail =>
            detail.EntityId == photo.Id && detail.TakenAtLocal != null && detail.DateSource != PhotoDateSource.FileModified)),
        PhotoReviewList.NoPlace => photos.Where(photo => !_db.ImageDetails.Any(detail =>
            detail.EntityId == photo.Id && (detail.Latitude != null || detail.IsScreenshot))),
        PhotoReviewList.Screenshots => photos.Where(photo => !_db.PhotoReviews.Any(review => review.EntityId == photo.Id && review.KeptAt != null) &&
            _db.ImageDetails.Any(detail => detail.EntityId == photo.Id && detail.IsScreenshot)),
        PhotoReviewList.Blurry => photos.Where(photo => !_db.PhotoReviews.Any(review => review.EntityId == photo.Id && review.KeptAt != null) &&
            _db.PhotoAnalyses.Any(analysis => analysis.EntityId == photo.Id && analysis.Sharpness < PhotoAnalysis.BlurryBelow)),
        _ => throw new ArgumentOutOfRangeException(nameof(list), list, "The list holds groups, not single photos.")
    };

    private async Task<IReadOnlyList<ReviewLook>> ReadLooksAsync(IQueryable<EntityRow> photos, CancellationToken cancellationToken) {
        var rows = await (
                from photo in photos
                join detail in _db.ImageDetails on photo.Id equals detail.EntityId into details
                from detail in details.DefaultIfEmpty()
                join analysis in _db.PhotoAnalyses on photo.Id equals analysis.EntityId into analyses
                from analysis in analyses.DefaultIfEmpty()
                join technical in _db.EntityTechnical on photo.Id equals technical.EntityId into technicals
                from technical in technicals.DefaultIfEmpty()
                join fingerprint in _db.EntityFileFingerprints.Where(row => row.Algorithm == FingerprintAlgorithm.Oshash)
                    on photo.Id equals fingerprint.EntityId into fingerprints
                from fingerprint in fingerprints.DefaultIfEmpty()
                join review in _db.PhotoReviews on photo.Id equals review.EntityId into reviews
                from review in reviews.DefaultIfEmpty()
                orderby detail.TakenAtLocal == null, detail.TakenAtLocal descending, photo.CreatedAt descending, photo.Id
                select new {
                    photo.Id,
                    IsCompared = review.ComparedAt != null,
                    detail.TakenAtLocal,
                    detail.DateSource,
                    analysis.Signature,
                    technical.Width,
                    technical.Height,
                    technical.DurationSeconds,
                    FileHash = fingerprint.Value
                })
            .ToArrayAsync(cancellationToken);
        return rows.Select(row => new ReviewLook(
                new PhotoLook(
                    row.Id,
                    row.DateSource == PhotoDateSource.FileModified ? null : row.TakenAtLocal,
                    // The moving part of a live photo looks like its still, so clips only match identical files.
                    row.DurationSeconds is null && row.Signature is { } signature ? PhotoSignature.FromBytes(signature) : null,
                    row.FileHash,
                    row.Width,
                    row.Height),
                row.IsCompared))
            .ToArray();
    }

    /// <summary>Groups that hold a photo nobody has compared. A new copy brings the photos it resembles back.</summary>
    private static IReadOnlyList<IReadOnlyList<Guid>> Group(IReadOnlyList<ReviewLook> looks, PhotoReviewList list) {
        var photos = looks.Select(look => look.Photo).ToArray();
        var open = looks.Where(look => !look.IsCompared).Select(look => look.Photo.Id).ToHashSet();
        var groups = list == PhotoReviewList.Duplicates ? PhotoLookalikes.Copies(photos) : PhotoLookalikes.RepeatedShots(photos);
        return groups.Where(group => group.Any(open.Contains)).ToArray();
    }

    private async Task<Dictionary<Guid, PhotoGroupMember>> ReadGroupFactsAsync(Guid[] ids, CancellationToken cancellationToken) {
        var rows = await (
                from photo in _db.Entities.AsNoTracking()
                where ids.Contains(photo.Id)
                join file in _db.EntityFiles.Where(row => row.Role == EntityFileRole.Source) on photo.Id equals file.EntityId
                join detail in _db.ImageDetails on photo.Id equals detail.EntityId into details
                from detail in details.DefaultIfEmpty()
                join analysis in _db.PhotoAnalyses on photo.Id equals analysis.EntityId into analyses
                from analysis in analyses.DefaultIfEmpty()
                join technical in _db.EntityTechnical on photo.Id equals technical.EntityId into technicals
                from technical in technicals.DefaultIfEmpty()
                join rollup in _db.EntityRollups on photo.Id equals rollup.EntityId into rollups
                from rollup in rollups.DefaultIfEmpty()
                join root in _db.LibraryRoots on rollup.EffectiveLibraryRootId equals root.Id into roots
                from root in roots.DefaultIfEmpty()
                select new {
                    photo.Id,
                    file.Path,
                    file.SizeBytes,
                    detail.TakenAtLocal,
                    detail.DateSource,
                    HasPlace = detail.Latitude != null,
                    analysis.Sharpness,
                    technical.Width,
                    technical.Height,
                    Library = root.Label,
                    LibraryPath = root.Path,
                    Tags = PhotoTagLinks.Count(link => link.EntityId == photo.Id)
                })
            .ToArrayAsync(cancellationToken);
        return rows.DistinctBy(row => row.Id).ToDictionary(
            row => row.Id,
            row => new PhotoGroupMember(
                null!,
                row.DateSource == PhotoDateSource.FileModified ? null : row.TakenAtLocal,
                row.Width,
                row.Height,
                row.SizeBytes,
                row.LibraryPath is null ? null : Folder(row.Library, row.LibraryPath, row.Path),
                row.Sharpness,
                row.HasPlace,
                row.Tags));
    }

    private static string Folder(string library, string libraryPath, string filePath) {
        var folder = Path.GetRelativePath(libraryPath, Path.GetDirectoryName(filePath) ?? libraryPath);
        return folder == "." ? library : Path.Combine(library, folder);
    }

    /// <summary>
    /// Puts the photo most worth keeping first. Among copies that is the most complete file; among shots of
    /// one scene it is the one the viewer liked, then the sharpest, with the others in the order they were taken.
    /// </summary>
    private static IReadOnlyList<PhotoGroupMember> BestFirst(IEnumerable<PhotoGroupMember> members, PhotoReviewList list) {
        if (list == PhotoReviewList.Duplicates) {
            return members
                .OrderByDescending(member => (long)(member.Width ?? 0) * (member.Height ?? 0))
                .ThenByDescending(member => member.TakenAt is not null)
                .ThenByDescending(member => member.HasPlace)
                .ThenByDescending(member => member.TagCount)
                .ThenByDescending(member => member.SizeBytes)
                .ThenBy(member => member.Folder, StringComparer.Ordinal)
                .ToArray();
        }

        var shots = members.ToList();
        var best = shots
            .OrderByDescending(member => member.Photo.IsFavorite)
            .ThenByDescending(member => member.Photo.Rating ?? 0)
            .ThenByDescending(member => member.Sharpness)
            .ThenByDescending(member => member.SizeBytes)
            .FirstOrDefault();
        if (best is null) return shots;
        shots.Remove(best);
        return [best, .. shots];
    }

    private sealed record ReviewLook(PhotoLook Photo, bool IsCompared);
}
