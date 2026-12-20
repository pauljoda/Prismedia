namespace Prismedia.Application.Settings;

/// <summary>Stores one validated override only while its preview still matches the database.</summary>
public interface IConditionalSettingWriter {
    /// <summary>Atomically compares and changes an override. Null denotes the absence of an override.</summary>
    /// <param name="key">Registry key.</param>
    /// <param name="expectedJson">Required original override, or null for the default.</param>
    /// <param name="replacementJson">New override, or null to restore the default.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>False if another edit superseded the preview.</returns>
    Task<bool> TryReplaceAsync(string key, string? expectedJson, string? replacementJson, CancellationToken cancellationToken);
}
