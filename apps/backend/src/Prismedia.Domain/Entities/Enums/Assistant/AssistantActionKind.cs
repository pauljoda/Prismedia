namespace Prismedia.Domain.Entities;

/// <summary>
/// A change the assistant may propose on a person's behalf. Each kind is applied by the same
/// Application service an ordinary button uses, and only after the person approves it.
/// </summary>
public enum AssistantActionKind {
    /// <summary>Marks titles watched or unwatched for the person.</summary>
    [Code("set-watched")]
    SetWatched,

    /// <summary>Adds titles to, or removes them from, the person's favorites.</summary>
    [Code("set-favorite")]
    SetFavorite,

    /// <summary>Sets or clears the person's rating on titles.</summary>
    [Code("rate")]
    Rate,

    /// <summary>Adds titles to one of the person's collections, creating it first when it is new.</summary>
    [Code("add-to-collection")]
    AddToCollection,

    /// <summary>Requests titles the library knows about but does not have yet.</summary>
    [Code("request")]
    Request,

    /// <summary>
    /// Runs one of the app's own commands, such as changing a setting, exactly as the matching
    /// screen would, with the person's own permissions.
    /// </summary>
    [Code("app-command")]
    AppCommand,

    /// <summary>Changes one server preference if the preview still matches.</summary>
    [Code("set-setting")]
    SetSetting,

    /// <summary>Explicit chat attachments, separate from library media.</summary>
    [Code("import-attachment")]
    ImportAttachment,

    /// <summary>Takes titles out of one of the person's collections.</summary>
    [Code("remove-from-collection")]
    RemoveFromCollection,

    /// <summary>Corrects a title's name, description, release date or tags. Administrators only.</summary>
    [Code("edit-details")]
    EditDetails
}
