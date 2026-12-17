namespace Prismedia.Infrastructure.Persistence.Entities;

/// <summary>Shared picture correction owned by one entity. Absence of a row enables inheritance.</summary>
public sealed class EntityVisualFilterRow {
    public Guid EntityId { get; set; }
    public int Shadows { get; set; }
    public int Brightness { get; set; }
    public int Contrast { get; set; }
    public int Saturation { get; set; }
    public int Warmth { get; set; }
    public int Hue { get; set; }
}
