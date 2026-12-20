using System.Text.Json;
using Prismedia.Infrastructure.Security;

namespace Prismedia.Infrastructure.Assistant;

internal sealed record ChatGptRegistration(string ClientId, string Subject, string Label, ChatGptGrant? Grant,
    bool Paused = false, DateTimeOffset? RetryAfter = null, string? PauseReason = null);

internal sealed record ChatGptGrant(string Access, string Refresh, string? Identity, string Scope, DateTimeOffset Expires) {
    internal bool Authorized => Scope.Split(' ').Contains(ChatGptProtocol.Direct);
}

/// <summary>Local encrypted profiles outside the provider database. The API and worker share the same lock.</summary>
public sealed class ChatGptVault(string dataDirectory, ProviderCredentialProtector protector) {
    private const string Purpose = "personal-chatgpt-v1";
    private readonly string directory = Path.Combine(dataDirectory, "private", "chatgpt");
    private string Profile(Guid id) => Path.Combine(directory, id.ToString("N"));

    // FileShare.None also coordinates the separate worker process. Never remove the lock inode.
    internal async Task<FileStream> LockAsync(CancellationToken token) {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        for (var attempt = 0; ; attempt++) {
            token.ThrowIfCancellationRequested();
            try { return File.Open(Path.Combine(directory, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 250) { await Task.Delay(80, token); }
        }
    }

    internal string Host() {
        var path = Path.Combine(directory, "host");
        if (!File.Exists(path)) Replace(path, Guid.NewGuid().ToString());
        return "urn:uuid:" + Guid.Parse(File.ReadAllText(path));
    }

    internal ChatGptRegistration? Read(Guid id) {
        if (!File.Exists(Profile(id))) return null;
        return JsonSerializer.Deserialize<ChatGptRegistration>(protector.Unprotect(id, Purpose,
            File.ReadAllText(Profile(id)), ProviderCredentialProtector.CurrentVersion));
    }

    internal void Save(Guid id, ChatGptRegistration profile) =>
        Replace(Profile(id), protector.Protect(id, Purpose, JsonSerializer.Serialize(profile)));

    private static void Replace(string path, string content) {
        var temp = path + ".tmp";
        try {
            using (var file = File.Open(temp, FileMode.Create, FileAccess.Write, FileShare.None)) {
                file.Write(System.Text.Encoding.UTF8.GetBytes(content));
                file.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        } finally { File.Delete(temp); }
    }
}
