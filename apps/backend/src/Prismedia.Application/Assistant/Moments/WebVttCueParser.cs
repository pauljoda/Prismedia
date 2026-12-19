using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Prismedia.Application.Assistant.Moments;

/// <summary>One timed line of dialogue.</summary>
public sealed record SubtitleCue(int Ordinal, double StartSeconds, double EndSeconds, string Text);

/// <summary>
/// Parses the normalized WebVTT files Prismedia stores for every subtitle track into plain-text
/// cues. Styling tags are stripped, and cue settings, notes and style blocks are ignored.
/// </summary>
public static partial class WebVttCueParser {
    private const int MaxCueLength = 1000;

    /// <summary>Parses <paramref name="content"/>, skipping malformed cues rather than failing the track.</summary>
    public static IReadOnlyList<SubtitleCue> Parse(string content) {
        var cues = new List<SubtitleCue>();
        var lines = content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var index = 0; index < lines.Length; index++) {
            var match = TimingLine().Match(lines[index]);
            if (!match.Success) continue;
            if (!TryTime(match.Groups["start"].Value, out var start) || !TryTime(match.Groups["end"].Value, out var end) || end < start) continue;
            var text = new StringBuilder();
            for (index++; index < lines.Length && lines[index].Trim().Length > 0; index++) {
                if (text.Length > 0) text.Append(' ');
                text.Append(lines[index].Trim());
            }
            var plain = Whitespace().Replace(System.Net.WebUtility.HtmlDecode(Tags().Replace(text.ToString(), string.Empty)), " ").Trim();
            if (plain.Length == 0) continue;
            cues.Add(new SubtitleCue(cues.Count, start, end, plain.Length > MaxCueLength ? plain[..MaxCueLength] : plain));
        }
        return cues;
    }

    private static bool TryTime(string value, out double seconds) {
        seconds = 0;
        var parts = value.Split(':');
        if (parts.Length is < 2 or > 3) return false;
        var hours = parts.Length == 3 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var h) ? h : 0;
        if (!int.TryParse(parts[^2], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)) return false;
        if (!double.TryParse(parts[^1].Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var secs)) return false;
        seconds = hours * 3600 + minutes * 60 + secs;
        return true;
    }

    [GeneratedRegex(@"^\s*(?<start>[\d:.,]+)\s+-->\s+(?<end>[\d:.,]+)")]
    private static partial Regex TimingLine();

    [GeneratedRegex(@"<[^>]*>|\{\\[^}]*\}")]
    private static partial Regex Tags();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
