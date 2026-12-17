using Prismedia.Domain.Entities;

namespace Prismedia.Domain.Media;

/// <summary>Non-destructive picture settings for a single entity. The source file is always preserved.</summary>
public readonly record struct VisualFilter {
    public int Shadows { get; }
    public int Brightness { get; }
    public int Contrast { get; }
    public int Saturation { get; }
    public int Warmth { get; }
    public int Hue { get; }

    /// <summary>Creates a whole profile. Zero on every axis intentionally overrides any parent profile.</summary>
    public VisualFilter(int shadows, int brightness, int contrast, int saturation, int warmth, int hue) {
        Shadows = Slider(shadows, nameof(shadows));
        Brightness = Slider(brightness, nameof(brightness));
        Contrast = Slider(contrast, nameof(contrast));
        Saturation = Slider(saturation, nameof(saturation));
        Warmth = Slider(warmth, nameof(warmth));
        Hue = Slider(hue, nameof(hue), 180);
    }

    private static int Slider(int value, string name, int bound = 100) =>
        value >= -bound && value <= bound ? value : throw new ArgumentOutOfRangeException(name);

    /// <summary>Only playable video, still images, and their structural containers accept picture edits.</summary>
    public static bool Supports(EntityKind kind) => kind is EntityKind.Video or EntityKind.Movie
        or EntityKind.VideoEpisode or EntityKind.VideoSeason or EntityKind.VideoSeries
        or EntityKind.Image or EntityKind.Gallery;

    /// <summary>Inheritance follows the media hierarchy, never a collection, tag, or other association.</summary>
    public static bool InheritsFrom(EntityKind item, EntityKind parent) => item switch {
        EntityKind.VideoEpisode => parent is EntityKind.VideoSeason or EntityKind.VideoSeries,
        EntityKind.VideoSeason => parent == EntityKind.VideoSeries,
        EntityKind.Image => parent == EntityKind.Gallery,
        _ => false
    };
}
