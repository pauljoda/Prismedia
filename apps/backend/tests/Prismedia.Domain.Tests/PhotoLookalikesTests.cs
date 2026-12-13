using Prismedia.Domain.Media;

namespace Prismedia.Domain.Tests;

/// <summary>
/// People delete photos on the strength of these groups, so a burst must never be presented as copies of one
/// picture, and pictures that merely share a shape must stay apart.
/// </summary>
public sealed class PhotoLookalikesTests {
    private static readonly DateTime Noon = new(2026, 7, 4, 12, 0, 0);

    [Fact]
    public void CopiesAreTheSamePictureAtAnotherSizeOrWithoutItsDate() {
        var original = Look(Scene(1), Noon, 4000, 3000);
        var resized = Look(Scene(1, nudge: 2), Noon, 1600, 1200);
        var sentByMessage = Look(Scene(1, nudge: 1), null, 1280, 960);
        var other = Look(Scene(2), null, 1280, 960);
        var cropped = Look(Scene(1), null, 1000, 1000);

        var groups = PhotoLookalikes.Copies([original, other, resized, sentByMessage, cropped]);

        Assert.Equal([original.Id, resized.Id, sentByMessage.Id], Assert.Single(groups));
    }

    [Fact]
    public void ShotsOfABurstAreNotCopiesEvenWhenAnUndatedCopyLooksLikeEachOfThem() {
        var first = Look(Scene(1), Noon, 4000, 3000);
        var second = Look(Scene(1, nudge: 1), Noon.AddSeconds(1), 4000, 3000);
        var sameSecond = Look(Scene(1, nudge: 2), Noon.AddSeconds(1), 4000, 3000);
        var copyOfFirst = Look(Scene(1), null, 1600, 1200);

        Assert.Equal([first.Id, copyOfFirst.Id], Assert.Single(PhotoLookalikes.Copies([first, second, sameSecond, copyOfFirst])));
        Assert.Equal([first.Id, second.Id, sameSecond.Id], Assert.Single(PhotoLookalikes.RepeatedShots([first, second, sameSecond, copyOfFirst]))
            .OrderBy(id => Array.IndexOf([first.Id, second.Id, sameSecond.Id], id)));
    }

    [Fact]
    public void IdenticalFilesAreCopiesWhateverElseIsKnownAboutThem() {
        var measured = Look(Scene(1), Noon, 4000, 3000) with { FileHash = "same" };
        var unmeasured = new PhotoLook(Guid.NewGuid(), null, null, "same", null, null);

        Assert.Equal([measured.Id, unmeasured.Id], Assert.Single(PhotoLookalikes.Copies([measured, unmeasured])));
    }

    [Fact]
    public void PlainPicturesAndRecoloredOnesAreNotCopies() {
        var dark = Enumerable.Range(0, 3).Select(_ => Look(Plain(4), null, 4000, 3000)).ToArray();
        var blue = Look(Scene(1), null, 4000, 3000);
        var red = Look(Scene(1, swapColors: true), null, 4000, 3000);

        Assert.Empty(PhotoLookalikes.Copies([.. dark, blue, red]));
    }

    [Fact]
    public void RepeatedShotsEndWithAPauseOrAnotherScene() {
        var lake = new[] { 0, 10, 25 }.Select(second => Look(Scene(1, nudge: second / 10), Noon.AddSeconds(second), 4000, 3000)).ToArray();
        var flower = new[] { 30, 32 }.Select(second => Look(Scene(5), Noon.AddSeconds(second), 4000, 3000)).ToArray();
        var later = Look(Scene(5), Noon.AddMinutes(5), 4000, 3000);

        var groups = PhotoLookalikes.RepeatedShots([later, .. flower.Reverse(), .. lake]);

        Assert.Equal(2, groups.Count);
        Assert.Equal(flower.Select(photo => photo.Id), groups[0]);
        Assert.Equal(lake.Select(photo => photo.Id), groups[1]);
    }

    [Fact]
    public void AStoredSignatureComparesLikeTheOriginal() {
        var signature = Scene(3);
        var restored = PhotoSignature.FromBytes(signature.ToBytes());

        Assert.NotNull(restored);
        Assert.Equal(0, signature.DistanceTo(restored));
        Assert.True(signature.IsSamePictureAs(restored));
        Assert.Null(PhotoSignature.FromBytes([1, 2, 3]));
    }

    private static PhotoLook Look(PhotoSignature signature, DateTime? takenAt, int width, int height) =>
        new(Guid.NewGuid(), takenAt, signature, null, width, height);

    /// <summary>A picture with its own pattern. A nudge changes it as little as compression would.</summary>
    private static PhotoSignature Scene(int seed, int nudge = 0, bool swapColors = false) {
        var random = new Random(seed);
        var cells = new byte[PhotoSignature.CellsPerSide * PhotoSignature.CellsPerSide * 3];
        for (var index = 0; index < cells.Length; index += 3) {
            var level = random.Next(20, 200);
            cells[index + (swapColors ? 2 : 0)] = (byte)(level / 2 + nudge);
            cells[index + 1] = (byte)(level + nudge);
            cells[index + (swapColors ? 0 : 2)] = (byte)(level + 40 + nudge);
        }
        return PhotoSignature.FromCells(cells);
    }

    private static PhotoSignature Plain(byte level) =>
        PhotoSignature.FromCells(Enumerable.Repeat(level, PhotoSignature.CellsPerSide * PhotoSignature.CellsPerSide * 3).ToArray());
}
