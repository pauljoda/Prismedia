namespace Prismedia.Domain.Media;

/// <summary>What is known about one photo when looking for others like it.</summary>
/// <param name="Id">Photo identifier.</param>
/// <param name="TakenAt">Capture time, or null when the date only comes from the file.</param>
/// <param name="Signature">What the photo looks like, when measured.</param>
/// <param name="FileHash">Hash of the file's contents, when known.</param>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
public sealed record PhotoLook(
    Guid Id,
    DateTime? TakenAt,
    PhotoSignature? Signature,
    string? FileHash,
    int? Width,
    int? Height);

/// <summary>Finds photos that are copies of each other, and repeated shots of the same scene.</summary>
public static class PhotoLookalikes {
    #region Static Variables

    /// <summary>Longest pause between two shots of one scene.</summary>
    private static readonly TimeSpan LongestPause = TimeSpan.FromSeconds(30);

    /// <summary>Largest relative difference in shape that rounding can cause when a photo is resized.</summary>
    private const double ShapeTolerance = 0.02;

    #endregion

    #region Actions - Copies

    /// <summary>
    /// Groups files that hold the same picture: identical files, and resized or re-saved copies. Photos with
    /// different capture times are never copies, however alike they look.
    /// </summary>
    /// <param name="photos">Photos to compare.</param>
    /// <returns>Groups of two or more, in the order their first photo was given.</returns>
    public static IReadOnlyList<IReadOnlyList<Guid>> Copies(IReadOnlyList<PhotoLook> photos) {
        var groups = new Groups(photos.Count);
        foreach (var identical in Enumerable.Range(0, photos.Count)
            .Where(index => photos[index].FileHash is not null)
            .GroupBy(index => photos[index].FileHash)) {
            foreach (var index in identical.Skip(1)) groups.Join(identical.First(), index);
        }

        var matches = SamePictures(photos);
        // A copy without a date joins the one dated photo it resembles most. Joining all of them would tie
        // separate shots of a burst together through a single copy.
        var closest = new int?[photos.Count];
        foreach (var (first, second) in matches) {
            foreach (var (undated, dated) in new[] { (first, second), (second, first) }) {
                if (photos[undated].TakenAt is null && photos[dated].TakenAt is not null &&
                    (closest[undated] is not { } current || Distance(photos, undated, dated) < Distance(photos, undated, current))) {
                    closest[undated] = dated;
                }
            }
        }
        for (var index = 0; index < photos.Count; index++) {
            if (closest[index] is { } dated) groups.Join(dated, index);
        }
        foreach (var (first, second) in matches) {
            var bothDated = photos[first].TakenAt is not null && photos[second].TakenAt is not null;
            var neitherDated = photos[first].TakenAt is null && photos[second].TakenAt is null;
            if (bothDated || neitherDated && closest[first] is null && closest[second] is null) {
                groups.Join(first, second);
            }
        }
        return groups.List(photos);
    }

    private static List<(int First, int Second)> SamePictures(IReadOnlyList<PhotoLook> photos) {
        var matches = new HashSet<(int, int)>();
        var seen = new Dictionary<(int, ushort), List<int>>();
        for (var index = 0; index < photos.Count; index++) {
            if (photos[index].Signature is not { IsPlain: false } signature) continue;
            foreach (var key in signature.LookupKeys()) {
                if (!seen.TryGetValue(key, out var candidates)) {
                    seen[key] = candidates = [];
                }
                foreach (var candidate in candidates) {
                    if (AreCopies(photos[candidate], photos[index])) matches.Add((candidate, index));
                }
                candidates.Add(index);
            }
        }
        return [.. matches.Order()];
    }

    private static bool AreCopies(PhotoLook first, PhotoLook second) =>
        first.Signature!.IsSamePictureAs(second.Signature!) && HaveSameShape(first, second) &&
        (first.TakenAt is not { } firstTime || second.TakenAt is not { } secondTime ||
            // Cameras record whole seconds, so two frames of a burst can share one. Frames also share their
            // size, while a saved copy is a different size.
            firstTime == secondTime && (first.Width, first.Height) != (second.Width, second.Height));

    private static bool HaveSameShape(PhotoLook first, PhotoLook second) {
        if (first is not { Width: > 0, Height: > 0 } || second is not { Width: > 0, Height: > 0 }) return false;
        var ratio = (double)first.Width.Value * second.Height.Value / ((double)first.Height.Value * second.Width.Value);
        return Math.Abs(ratio - 1) <= ShapeTolerance;
    }

    private static int Distance(IReadOnlyList<PhotoLook> photos, int first, int second) =>
        photos[first].Signature!.DistanceTo(photos[second].Signature!);

    #endregion

    #region Actions - Repeated shots

    /// <summary>Groups shots of one scene taken shortly after each other.</summary>
    /// <param name="photos">Photos to compare. Photos without a capture time are left out.</param>
    /// <returns>Groups of two or more, newest first, each in the order the shots were taken.</returns>
    public static IReadOnlyList<IReadOnlyList<Guid>> RepeatedShots(IReadOnlyList<PhotoLook> photos) {
        var groups = new List<IReadOnlyList<Guid>>();
        var current = new List<PhotoLook>();
        foreach (var photo in photos
            .Where(photo => photo is { TakenAt: not null, Signature: not null })
            .OrderBy(photo => photo.TakenAt)
            .ThenBy(photo => photo.Id)) {
            if (current is [.., var previous] &&
                (photo.TakenAt - previous.TakenAt > LongestPause || !photo.Signature!.IsSameSceneAs(previous.Signature!))) {
                Close();
            }
            current.Add(photo);
        }
        Close();
        groups.Reverse();
        return groups;

        void Close() {
            if (current.Count > 1) groups.Add([.. current.Select(photo => photo.Id)]);
            current.Clear();
        }
    }

    #endregion

    /// <summary>Photos joined into groups, where joining two photos joins everything already with them.</summary>
    private sealed class Groups(int count) {
        private readonly int[] _leader = [.. Enumerable.Range(0, count)];

        public void Join(int first, int second) {
            var (one, other) = (Leader(first), Leader(second));
            _leader[Math.Max(one, other)] = Math.Min(one, other);
        }

        public IReadOnlyList<IReadOnlyList<Guid>> List(IReadOnlyList<PhotoLook> photos) => [.. Enumerable
            .Range(0, _leader.Length)
            .GroupBy(Leader)
            .Where(group => group.Skip(1).Any())
            .Select(group => (IReadOnlyList<Guid>)[.. group.Select(index => photos[index].Id)])];

        private int Leader(int index) {
            while (_leader[index] != index) index = _leader[index] = _leader[_leader[index]];
            return index;
        }
    }
}
