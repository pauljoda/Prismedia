using Prismedia.Application.Assistant.Moments;

namespace Prismedia.Application.Tests.Assistant;

/// <summary>Guards server-side WebVTT parsing for the dialogue index.</summary>
public sealed class WebVttCueParserTests {
    [Fact]
    public void ParsesTimedCuesAndStripsMarkup() {
        const string vtt = """
            WEBVTT

            NOTE produced by a converter

            1
            00:00:01.500 --> 00:00:04.000 align:start
            <i>Pikachu</i>, are you okay?

            00:10:00.000 --> 00:10:02.250
            <c.yellow>He's got a fever.</c>
            We need Nurse Joy!
            """;

        var cues = WebVttCueParser.Parse(vtt);

        Assert.Equal(2, cues.Count);
        Assert.Equal(1.5, cues[0].StartSeconds, 3);
        Assert.Equal(4.0, cues[0].EndSeconds, 3);
        Assert.Equal("Pikachu, are you okay?", cues[0].Text);
        Assert.Equal(600, cues[1].StartSeconds, 3);
        Assert.Contains("fever", cues[1].Text);
        Assert.Contains("Nurse Joy", cues[1].Text);
        Assert.DoesNotContain("<", cues[1].Text);
    }

    [Fact]
    public void AcceptsShortTimestampsAndSkipsEmptyCues() {
        const string vtt = "WEBVTT\n\n01:02.000 --> 01:03.000\nHello\n\n01:04.000 --> 01:05.000\n<i></i>\n";

        var cue = Assert.Single(WebVttCueParser.Parse(vtt));

        Assert.Equal(62, cue.StartSeconds, 3);
    }
}
