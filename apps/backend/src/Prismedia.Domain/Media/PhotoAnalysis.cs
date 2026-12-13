namespace Prismedia.Domain.Media;

/// <summary>What was measured from a photo's picture, as opposed to what its file says.</summary>
/// <param name="Signature">Summary of what the photo looks like.</param>
/// <param name="Sharpness">
/// Crispness of the sharpest parts from 0 to 100, or null when the photo has too little detail to judge.
/// </param>
public sealed record PhotoAnalysis(PhotoSignature Signature, int? Sharpness) {
    /// <summary>Raise this when a measurement changes, so every photo is measured again after the upgrade.</summary>
    public const int AnalyzerVersion = 1;

    /// <summary>
    /// Photos below this sharpness look blurred even at the size of a screen. Chosen so that soft but
    /// intact photos are never called blurry, because the list exists to suggest photos to delete.
    /// </summary>
    public const int BlurryBelow = 38;
}
