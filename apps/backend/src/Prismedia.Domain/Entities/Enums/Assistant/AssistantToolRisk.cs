namespace Prismedia.Domain.Entities;

/// <summary>
/// What a tool can affect. Prismedia, not the model, decides whether a call at this risk may run,
/// needs approval or is refused.
/// </summary>
public enum AssistantToolRisk {
    /// <summary>Reads library state the caller can already see.</summary>
    [Code("read")]
    Read,

    /// <summary>Reads from a configured external provider, sending a query off the server.</summary>
    [Code("read-external")]
    ReadExternal,

    /// <summary>Spends noticeable local compute, such as decoding or frame extraction.</summary>
    [Code("compute")]
    Compute,

    /// <summary>Prepares reversible work outside the library, such as a staged download.</summary>
    [Code("stage")]
    Stage,

    /// <summary>Changes library state in a reversible, receipted way.</summary>
    [Code("mutate")]
    Mutate,

    /// <summary>Removes data. Never runs without a person's approval.</summary>
    [Code("destructive")]
    Destructive,

    /// <summary>
    /// Proposes a reversible change to the person's own state, such as watched, favorite, rating or
    /// their collections. The tool only records a proposal; the person applies it.
    /// </summary>
    [Code("personal")]
    Personal,

    /// <summary>Proposes requesting content. Only people allowed to request content may be offered it.</summary>
    [Code("request-content")]
    RequestContent,

    /// <summary>
    /// Proposes one of the app's own commands. The command runs only after the person approves it,
    /// and then with exactly their permissions.
    /// </summary>
    [Code("command")]
    Command
}
