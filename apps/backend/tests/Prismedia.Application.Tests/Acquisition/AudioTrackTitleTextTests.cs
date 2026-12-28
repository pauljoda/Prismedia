using Prismedia.Application.Acquisition;

namespace Prismedia.Application.Tests.Acquisition;

public sealed class AudioTrackTitleTextTests {
    [Theory]
    [InlineData("Pharrell Williams - Happy", "Pharrell Williams", true)]
    [InlineData("01-pharrell_williams-happy", "Pharrell Williams", true)]
    [InlineData("pharrell_williams-happy", "Pharrell Williams", true)]
    [InlineData("01-pharrell_williams-happy_(instrumental)", "Pharrell Williams", false)]
    [InlineData("01-other_artist-happy", "Pharrell Williams", false)]
    [InlineData("01 Other Artist - Happy", "Pharrell Williams", false)]
    [InlineData("01-pharrell_williams-not_happy", "Pharrell Williams", false)]
    [InlineData("01-pharrell_williams-happy", null, false)]
    [InlineData("Other Artist - Happy", "Pharrell Williams", false)]
    [InlineData("Pharrell Williams - Not Happy", "Pharrell Williams", false)]
    [InlineData("Pharrell Williams - Happy (Live)", "Pharrell Williams", false)]
    [InlineData("Pharrell Williams - Happy", null, false)]
    public void StandaloneArtistPrefixRequiresTheRequestedArtistAndExactTitle(string filename, string? artist, bool expected) =>
        Assert.Equal(expected, AudioTrackTitleText.MatchesMetadataTitle("Happy", filename, artist, requireArtistMatch: true));

    [Theory]
    [InlineData("Helynt - Mario & Chill 2 - 01 - Fossil Falls", "01 - Fossil Falls")]
    [InlineData("Helynt - Mario & Chill 2 (2023) - 01 - Fossil Falls", "01 - Fossil Falls")]
    [InlineData("Helynt - 2023 - Mario & Chill 2 - 01. Fossil Falls", "01. Fossil Falls")]
    [InlineData("helynt-mario_and_chill_2-01-fossil_falls", "01-fossil_falls")]
    [InlineData("Mario & Chill 2 - 01 Fossil Falls", "01 Fossil Falls")]
    [InlineData("Mario & Chill 2 - Helynt - 01 Fossil Falls", "01 Fossil Falls")]
    [InlineData("Helynt - Mario & Chill - 01 - Fossil Falls", "Helynt - Mario & Chill - 01 - Fossil Falls")]
    [InlineData("Other - Mario & Chill 2 - 01 - Fossil Falls", "Other - Mario & Chill 2 - 01 - Fossil Falls")]
    [InlineData("Helynt – Mario & Chill 2 – 01 – Fossil Falls", "01 – Fossil Falls")]
    [InlineData("Helynt — Mario & Chill 2 — Fossil Falls", "Fossil Falls")]
    [InlineData("Mario & Chill 2 Reprise", "Mario & Chill 2 Reprise")]
    [InlineData("Mario & Chill 2 - Reprise", "Mario & Chill 2 - Reprise")]
    [InlineData("Mario & Chill 2", "Mario & Chill 2")]
    [InlineData("01 - Fossil Falls", "01 - Fossil Falls")]
    public void OnlyTheExactReleaseIsRemovedFromTheStartOfAFilename(string filename, string expected) =>
        Assert.Equal(expected, AudioTrackTitleText.WithoutReleasePrefix(filename, "Helynt", "Mario & Chill 2"));

    [Theory]
    [InlineData("AC/DC", "Who Made Who?", "AC_DC - Who Made Who_ - 03 - Ride On")]
    [InlineData("Weezer", "Weezer", "Weezer - Weezer - 03 - Ride On")]
    [InlineData(null, "Album", "Album - 03 - Ride On")]
    public void ReleasePrefixToleratesFilesystemSpelling(string? artist, string album, string filename) =>
        Assert.True(AudioTrackTitleText.MatchesMetadataTitle("Ride On", filename, artist, album: album));

    [Theory]
    [InlineData(
        "Bow Down (Inspired by \"Dragon Ball\")",
        "01. Bow Down (Inspired by Dragon Ball )")]
    [InlineData(
        "Demons (Inspired by \"My Hero Academia\")",
        "01. Demons (Inspired by My Hero Academia )")]
    [InlineData(
        "Say My Name (Inspired by \"Dragon Ball\")",
        "01. Say My Name (Inspired by Dragon Ball )")]
    [InlineData(
        "Set It On Fire (Inspired by \"Demon Slayer: Mugen Train\")",
        "01. Set It On Fire (Inspired by Demon Slayer_ Mugen Train )")]
    [InlineData(
        "Who's Standing Now?",
        "01. Who's Standing Now ")]
    [InlineData(
        "Re/Align.",
        "01 - Re Align_")]
    [InlineData(
        "Find Your Way (Inspired by “Avatar: The Last Airbender”)",
        "01. Find Your Way (Inspired by Avatar_ The Last Airbender )")]
    [InlineData(
        "Find Your Way (Inspired by “Avatar: The Last Airbender”)",
        "01 Find Your Way (Inspired by “Avatar - The Last Airbender”) [798 kbps]")]
    [InlineData(
        "Vuelie (score)",
        "11 - Vuelie")]
    public void NormalizeMatchesOnlyFilesystemSafeTitleDecoration(string wantedTitle, string scannedTitle) {
        Assert.Equal(
            AudioTrackTitleText.Normalize(wantedTitle),
            AudioTrackTitleText.Normalize(scannedTitle));
    }

    [Fact]
    public void NormalizePreservesPunctuationThatTheImportSanitizerAllows() {
        Assert.NotEqual(
            AudioTrackTitleText.Normalize("Light It Up!"),
            AudioTrackTitleText.Normalize("Light It Up"));
    }

    [Theory]
    [InlineData("Happy", "04 Pharrell Williams - Happy", true)]
    [InlineData("Happy - From Despicable Me 2", "04 Pharrell Williams - Happy - From Despicable Me 2", true)]
    [InlineData("The Trolls (score)", "13 - The Trolls", true)]
    [InlineData("Happy", "Pharrell Williams - Happy", false)]
    [InlineData("Happy", "04 Pharrell Williams - Not Happy", false)]
    public void MetadataMatchAllowsOnlyNumberedArtistPrefixedFilenames(
        string metadataTitle,
        string scannedTitle,
        bool expected) {
        Assert.Equal(expected, AudioTrackTitleText.MatchesMetadataTitle(metadataTitle, scannedTitle));
    }
}
