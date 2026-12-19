namespace Prismedia.Domain.Entities;

/// <summary>Kind of a recorded piece of evidence. Actions and citations must reference recorded evidence.</summary>
public enum AssistantEvidenceKind {
    /// <summary>A timed subtitle or transcript cue.</summary>
    [Code("subtitle-cue")]
    SubtitleCue,

    /// <summary>A sentence from a stored overview or description.</summary>
    [Code("overview")]
    Overview,

    /// <summary>A title or alternative title match.</summary>
    [Code("title")]
    Title,

    /// <summary>A record returned by a configured metadata provider.</summary>
    [Code("provider-record")]
    ProviderRecord,

    /// <summary>A still frame extracted from a file.</summary>
    [Code("frame")]
    Frame,

    /// <summary>A probe of a file's streams and geometry.</summary>
    [Code("probe")]
    Probe,

    /// <summary>A full decode tied to exact file bytes.</summary>
    [Code("decode-receipt")]
    DecodeReceipt,

    /// <summary>A finding about catalog structure, ownership or acquisition state.</summary>
    [Code("catalog-finding")]
    CatalogFinding
}
