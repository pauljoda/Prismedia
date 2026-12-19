namespace Prismedia.Domain.Entities;

/// <summary>Where an app command takes one of its parameters.</summary>
public enum AssistantAppParameterLocation {
    /// <summary>Part of the command's path, such as an Entity id.</summary>
    [Code("route")]
    Route,

    /// <summary>A query-string value.</summary>
    [Code("query")]
    Query
}
