namespace Prismedia.Domain.Media;

/// <summary>Non-destructive picture settings for a single entity. The source file is always preserved.</summary>
public readonly record struct VisualFilter {
    #region Variables

    public int Shadows { get; }
    public int Brightness { get; }
    public int Contrast { get; }
    public int Saturation { get; }
    public int Warmth { get; }
    public int Hue { get; }

    #endregion

    #region Constructors

    /// <summary>Creates a whole profile. Zero on every axis intentionally overrides any parent profile.</summary>
    public VisualFilter(int shadows, int brightness, int contrast, int saturation, int warmth, int hue) {
        Shadows = Slider(shadows, nameof(shadows));
        Brightness = Slider(brightness, nameof(brightness));
        Contrast = Slider(contrast, nameof(contrast));
        Saturation = Slider(saturation, nameof(saturation));
        Warmth = Slider(warmth, nameof(warmth));
        Hue = Slider(hue, nameof(hue), 180);
    }

    #endregion

    #region Actions - Validation

    private static int Slider(int value, string name, int bound = 100) =>
        value >= -bound && value <= bound ? value : throw new ArgumentOutOfRangeException(name);

    #endregion
}
