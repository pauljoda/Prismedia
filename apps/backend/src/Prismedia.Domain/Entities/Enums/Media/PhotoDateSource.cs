namespace Prismedia.Domain.Entities;

/// <summary>Where a photo's capture date came from, which decides how far it can be trusted.</summary>
public enum PhotoDateSource {
    /// <summary>The camera recorded the date inside the file.</summary>
    [Code("embedded")]
    Embedded,

    /// <summary>The file holds no date, so its last-modified time stands in.</summary>
    [Code("file-modified")]
    FileModified,

    /// <summary>A person entered the date, so reading the file again never replaces it.</summary>
    [Code("manual")]
    Manual
}
