namespace Prismedia.Domain.Entities;

/// <summary>Something a model can do, as its provider's catalog reports it.</summary>
public enum AssistantModelCapability {
    /// <summary>Calls tools defined by the caller.</summary>
    [Code("tools")]
    Tools,

    /// <summary>Accepts images as input.</summary>
    [Code("image-input")]
    ImageInput,

    /// <summary>Accepts audio as input.</summary>
    [Code("audio-input")]
    AudioInput,

    /// <summary>Accepts video as input.</summary>
    [Code("video-input")]
    VideoInput,

    /// <summary>Thinks before answering, with a selectable effort.</summary>
    [Code("reasoning")]
    Reasoning,

    /// <summary>Returns output that follows a JSON Schema.</summary>
    [Code("structured-output")]
    StructuredOutput
}
