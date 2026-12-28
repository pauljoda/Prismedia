namespace Prismedia.Domain.Media;

/// <summary>
/// Reads credit lines from media files, where several people often share one value separated by
/// semicolons (for example "Artist One;Artist Two").
/// </summary>
public static class CreditNames {
    private const char FileSeparator = ';';
    private const string DisplaySeparator = ", ";

    /// <summary>
    /// Splits a file credit into its individual names, in file order and without repeats. Only
    /// semicolons separate names: commas and ampersands are often part of a single credit, such as
    /// "Earth, Wind &amp; Fire" or "Le Guin, Ursula K.".
    /// </summary>
    /// <param name="credit">Credit exactly as the file declares it.</param>
    /// <returns>The individual names, or an empty list when the credit holds none.</returns>
    public static IReadOnlyList<string> Split(string? credit) =>
        credit is null
            ? []
            : credit
                .Split(FileSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

    /// <summary>Formats a file credit for people to read, such as "Artist One, Artist Two".</summary>
    /// <param name="credit">Credit exactly as the file declares it.</param>
    /// <returns>The readable credit, or <see langword="null"/> when it holds no names.</returns>
    public static string? ToDisplay(string? credit) =>
        Split(credit) is { Count: > 0 } names ? string.Join(DisplaySeparator, names) : null;
}
