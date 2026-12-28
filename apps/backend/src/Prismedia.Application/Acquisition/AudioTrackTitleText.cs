using System.Text.RegularExpressions;

namespace Prismedia.Application.Acquisition;

/// <summary>
/// Normalizes scanned audio filenames for strict matching to metadata-authored track titles.
/// Track-number prefixes and scanner-added bitrate suffixes are presentation decorations rather
/// than title identity, so imports may reuse the stable wanted track without copying filename noise.
/// </summary>
public static partial class AudioTrackTitleText {
    /// <summary>Returns a canonical title suitable for exact wanted-track reconciliation.</summary>
    public static string Normalize(string? value) {
        if (string.IsNullOrWhiteSpace(value)) {
            return string.Empty;
        }

        var withoutQuotes = QuotationMarks().Replace(value.Trim(), string.Empty);
        var withoutBitrate = TrailingBitrate().Replace(withoutQuotes, string.Empty);
        // Music metadata providers commonly append "(score)" to distinguish the score section of a
        // soundtrack, while the matching release files omit that catalog-only role marker. It does not
        // distinguish the recording itself, unlike version labels such as demo, reprise, or karaoke.
        var withoutCatalogRole = TrailingScoreRole().Replace(withoutBitrate, string.Empty);
        var withoutTrackNumber = LeadingTrackNumber().Replace(withoutCatalogRole, string.Empty);
        var filesystemSafe = ImportPlanBuilder.SanitizeSegment(withoutTrackNumber);
        return ReleaseTitleText.Normalize(filesystemSafe);
    }

    /// <summary>
    /// Whether a scanned filename safely identifies one metadata-authored track title. Exact normalized
    /// equality is preferred; a numbered filename may also carry a leading artist credit before the exact
    /// title, which is common in Soulseek folders and remains unambiguous only when the caller finds one match.
    /// Unnumbered artist prefixes require an exact match to the supplied artist. Individual recording
    /// requests can also require that match for numbered files; an album artist may differ from its performers.
    /// A known <paramref name="album"/> also admits names that lead with the release itself, such as
    /// <c>Artist - Album - 01 - Title</c>.
    /// </summary>
    public static bool MatchesMetadataTitle(string? metadataTitle, string? scannedTitle, string? artist = null,
        bool requireArtistMatch = false, string? album = null) {
        if (MatchesTitle(metadataTitle, scannedTitle, artist, requireArtistMatch)) {
            return true;
        }
        var withoutRelease = WithoutReleasePrefix(scannedTitle, artist, album);
        return !string.Equals(withoutRelease, scannedTitle, StringComparison.Ordinal)
            && MatchesTitle(metadataTitle, withoutRelease, artist, requireArtistMatch);
    }

    private static bool MatchesTitle(string? metadataTitle, string? scannedTitle, string? artist, bool requireArtistMatch) {
        var metadata = ReleaseTitleText.Tokens(Normalize(metadataTitle));
        var scanned = ReleaseTitleText.Tokens(Normalize(scannedTitle));
        if (metadata.Count == 0 || scanned.Count < metadata.Count) {
            return false;
        }
        if (metadata.SequenceEqual(scanned, StringComparer.Ordinal)) {
            return true;
        }
        // Compact scene filenames omit spaces around the artist/title separator. An exact known
        // artist followed by the exact requested title proves the same identity without guessing where
        // to split artist names or song titles that contain hyphens. Version labels remain significant.
        var artistTokens = ReleaseTitleText.Tokens(Normalize(artist));
        if (artistTokens.Count > 0
            && scanned.SequenceEqual(artistTokens.Concat(metadata), StringComparer.Ordinal)) {
            return true;
        }

        var numbered = LeadingTrackNumber().IsMatch(scannedTitle ?? string.Empty);
        if (!numbered && string.IsNullOrWhiteSpace(artist)) {
            return false;
        }

        var withoutBitrate = TrailingBitrate().Replace(scannedTitle!, string.Empty);
        var withoutTrackNumber = LeadingTrackNumber().Replace(withoutBitrate, string.Empty);
        var artistAndTitle = ArtistTitleSeparator().Split(withoutTrackNumber, 2);
        if (artistAndTitle.Length < 2) {
            return false;
        }
        // Standalone Soulseek files often omit album numbering. Accept their prefix only when it
        // matches the requested artist, so a similarly named song by another artist cannot bind here.
        if ((!numbered || requireArtistMatch) && !ReleaseTitleText.Tokens(Normalize(artist))
                .SequenceEqual(ReleaseTitleText.Tokens(Normalize(artistAndTitle[0])), StringComparer.Ordinal)) {
            return false;
        }

        var separatedTitle = ReleaseTitleText.Tokens(Normalize(artistAndTitle[^1]));
        return metadata.SequenceEqual(separatedTitle, StringComparer.Ordinal);
    }

    /// <summary>
    /// Removes the known album, with the known artist and release year beside it, from the start of a
    /// filename so the track number and title that follow can be read. The prefix must be exactly those
    /// names and end at a dash; any other wording leaves the filename untouched rather than guessed at.
    /// The album alone counts only before a track number, because "Album - Reprise" can be a real title.
    /// </summary>
    public static string? WithoutReleasePrefix(string? value, string? artist, string? album) {
        var albumTokens = PrefixTokens(album);
        if (string.IsNullOrWhiteSpace(value) || albumTokens.Length == 0) {
            return value;
        }

        var artistTokens = PrefixTokens(artist);
        var segments = ReleaseTitleText.TokenSegments(NonNameCharacters().Replace(value, " "))
            .Select(segment => (Token: PrefixToken(segment.Value), segment.End))
            .Where(segment => segment.Token.Length > 0)
            .ToArray();
        string[][] prefixes = artistTokens.Length == 0
            ? [albumTokens]
            : [[.. artistTokens, .. albumTokens], [.. albumTokens, .. artistTokens], albumTokens];
        foreach (var prefix in prefixes) {
            var length = MatchPrefix(segments.Select(segment => segment.Token).ToArray(), prefix);
            if (length == 0 || length >= segments.Length) {
                continue;
            }
            var remainder = value[segments[length - 1].End..];
            var separator = ReleasePrefixSeparator().Match(remainder);
            if (!separator.Success || separator.Length == remainder.Length) {
                continue;
            }
            var withoutPrefix = remainder[separator.Length..];
            if (!ReferenceEquals(prefix, albumTokens) || LeadingTrackNumber().IsMatch(withoutPrefix)) {
                return withoutPrefix;
            }
        }
        return value;
    }

    /// <summary>The token count of a matching prefix, allowing release years between or after its names.</summary>
    private static int MatchPrefix(IReadOnlyList<string> tokens, IReadOnlyList<string> prefix) {
        var matched = 0;
        for (var index = 0; index < tokens.Count; index++) {
            if (matched < prefix.Count && tokens[index] == prefix[matched]) {
                matched++;
                if (matched == prefix.Count) {
                    return index + 1 < tokens.Count && ReleaseYear().IsMatch(tokens[index + 1]) ? index + 2 : index + 1;
                }
            } else if (matched == 0 || !ReleaseYear().IsMatch(tokens[index])) {
                return 0;
            }
        }
        return 0;
    }

    private static string[] PrefixTokens(string? value) => string.IsNullOrWhiteSpace(value)
        ? []
        : ReleaseTitleText.TokenSegments(NonNameCharacters().Replace(value, " ")).Select(segment => PrefixToken(segment.Value))
            .Where(token => token.Length > 0).ToArray();

    // Filenames spell "&" either way.
    private static string PrefixToken(string value) => value == "&" ? "and" : ReleaseTitleText.Normalize(value);

    /// <summary>
    /// Reads the one-based track number decorating the start of a release filename, or null when the
    /// filename has no leading number. Provider track positions are zero-based, so callers compare this
    /// value with <c>position + 1</c>.
    /// </summary>
    public static int? ReadLeadingTrackNumber(string? value) {
        if (string.IsNullOrWhiteSpace(value)) {
            return null;
        }

        var match = LeadingTrackNumber().Match(value);
        return match.Success && int.TryParse(match.Groups["number"].Value, out var number)
            ? number
            : null;
    }

    [GeneratedRegex("[\"“”„‟«»‹›]", RegexOptions.CultureInvariant)]
    private static partial Regex QuotationMarks();

    [GeneratedRegex(@"\s*\[\s*\d+(?:\.\d+)?\s*kbps\s*\]\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrailingBitrate();

    [GeneratedRegex(@"\s*[\[(]\s*score\s*[\])]\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrailingScoreRole();

    [GeneratedRegex(@"^\s*(?<number>\d{1,3})(?:\s*[-._]\s*|\s+)", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingTrackNumber();

    [GeneratedRegex(@"^[\s_)\]}]*[-–—][\s_]*", RegexOptions.CultureInvariant)]
    private static partial Regex ReleasePrefixSeparator();

    // One-for-one replacement keeps offsets into the original filename valid.
    [GeneratedRegex("[<>\"“”„‟«»‹›/\\\\|?*–—]", RegexOptions.CultureInvariant)]
    private static partial Regex NonNameCharacters();

    [GeneratedRegex(@"^(?:19|20)\d{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex ReleaseYear();

    [GeneratedRegex(@"\s+(?:-|–|—)\s+", RegexOptions.CultureInvariant)]
    private static partial Regex ArtistTitleSeparator();
}
