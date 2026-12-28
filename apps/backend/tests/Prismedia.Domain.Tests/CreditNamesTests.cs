using Prismedia.Domain.Media;

namespace Prismedia.Domain.Tests;

public sealed class CreditNamesTests {
    [Theory]
    [InlineData("Artist One;Artist Two", "Artist One, Artist Two")]
    [InlineData("Artist One; Artist Two ;Artist Three", "Artist One, Artist Two, Artist Three")]
    [InlineData("Artist One;artist one;", "Artist One")]
    [InlineData("Earth, Wind & Fire", "Earth, Wind & Fire")]
    [InlineData("Solo Artist", "Solo Artist")]
    [InlineData(" ; ", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ToDisplayReplacesFileSeparatorsAndKeepsSingleCreditsIntact(string? credit, string? expected) =>
        Assert.Equal(expected, CreditNames.ToDisplay(credit));

    [Fact]
    public void SplitKeepsInvertedNamesWhole() =>
        Assert.Equal(["Gaiman, Neil", "Pratchett, Terry"], CreditNames.Split("Gaiman, Neil; Pratchett, Terry"));
}
