using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Private per-account spool shared by the API and worker. Names from browsers are never filesystem paths.</summary>
public sealed class AssistantStagingArea(string root, TimeProvider clock) {
    private const long GiB = 1024L * 1024 * 1024;
    private readonly SemaphoreSlim reservations = new(1, 1);

    private string Account(Guid user) => Path.Combine(root, user.ToString("N"));
    private string Payload(Guid user, Guid id) => Path.Combine(Account(user), id.ToString("N"));
    private static AssistantRunException Missing() => new("Attachment expired, missing or incomplete. Attach it again.");
    private static void PrivateDirectory(string path) {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    internal static bool SafeName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 180 &&
        !name.StartsWith('.') && !name.EndsWith('.') && name == name.Trim() && name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) < 0 &&
        !name.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format) &&
        System.Text.Encoding.UTF8.GetByteCount(name) <= 240;

    internal async Task<AssistantUpload> StartAsync(Guid user, bool admin, StartAssistantUpload request, CancellationToken token) {
        if (user == Guid.Empty || !SafeName(request.Name) || request.Bytes < 1 || request.Bytes > (admin ? 250 : 8) * GiB)
            throw new AssistantRunException("Choose a nonempty file with a simple filename within your upload limit.");
        await reservations.WaitAsync(token);
        try {
            PrivateDirectory(root);
            var account = Account(user);
            PrivateDirectory(account);
            var pending = request.Bytes;
            var count = 0;
            foreach (var receipt in Directory.EnumerateFiles(account, "*.json")) {
                if (++count > 31) throw new AssistantRunException("Too many temporary files. Remove an attachment or wait for expiry.");
                var staged = Load(receipt);
                if (staged != null) pending += staged.Bytes;
            }
            if (pending > (admin ? 300 : 12) * GiB) throw new AssistantRunException("Temporary file allowance reached.");
            CheckSpace(request.Bytes);
            var item = new AssistantUpload(Guid.NewGuid(), request.Name, request.Bytes, 0, clock.GetUtcNow().AddHours(24));
            var path = Payload(user, item.Id);
            using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try { await File.WriteAllTextAsync(path + ".json", JsonSerializer.Serialize(item), token); }
            catch { output.Close(); Discard(user, item.Id); throw; }
            return item;
        } finally { reservations.Release(); }
    }

    private void CheckSpace(long bytes) {
        var full = Path.GetFullPath(root);
        var drive = DriveInfo.GetDrives().Where(d => full.StartsWith(d.RootDirectory.FullName, StringComparison.Ordinal))
            .MaxBy(d => d.RootDirectory.FullName.Length);
        if (drive is { IsReady: true } && drive.AvailableFreeSpace < bytes + GiB)
            throw new AssistantRunException("Insufficient temporary space on this server.");
    }

    private static AssistantUpload? Load(string path) {
        try { return JsonSerializer.Deserialize<AssistantUpload>(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or JsonException) { return null; }
    }

    internal AssistantUpload Get(Guid user, Guid id, bool complete = true) {
        var path = Payload(user, id);
        var file = new FileInfo(path);
        if (!file.Exists || file.LinkTarget != null || Load(path + ".json") is not { } item || item.Id != id ||
            item.ExpiresAt <= clock.GetUtcNow() || complete && item.Bytes != file.Length) throw Missing();
        return item with { Received = file.Length };
    }

    internal async Task<AssistantUpload> AppendAsync(Guid user, Guid id, long offset, long length, Stream body, CancellationToken token) {
        var item = Get(user, id, false);
        if (offset < 0 || offset >= item.Bytes || length is <= 0 or > 8 * 1024 * 1024 || length > item.Bytes - offset)
            throw new AssistantRunException("Invalid upload range.");
        if (offset != item.Received) return item;
        CheckSpace(length);
        await using var output = new FileStream(Payload(user, id), FileMode.Open, FileAccess.Write, FileShare.None, 65536, true);
        if (output.Length != offset) return item with { Received = output.Length };
        output.Position = offset;
        try {
            var buffer = new byte[65536];
            for (var left = length; left > 0;) {
                var read = await body.ReadAsync(buffer.AsMemory(0, (int)Math.Min(left, buffer.Length)), token);
                if (read == 0) throw new AssistantRunException("Upload interrupted.");
                await output.WriteAsync(buffer.AsMemory(0, read), token);
                left -= read;
            }
            await output.FlushAsync(token);
            return item with { Received = output.Length };
        } catch { output.SetLength(offset); throw; }
    }

    internal FileStream Open(Guid user, Guid id, bool exclusive = false) {
        Get(user, id);
        return new FileStream(Payload(user, id), FileMode.Open, FileAccess.Read, exclusive ? FileShare.Delete : FileShare.Read, 65536, true);
    }

    internal bool Discard(Guid user, Guid id) {
        try {
            var path = Payload(user, id);
            File.Delete(path);
            File.Delete(path + ".json");
            return true;
        } catch (IOException) { return false; }
    }

    internal void Sweep() {
        if (!Directory.Exists(root)) return;
        foreach (var directory in Directory.EnumerateDirectories(root)) {
            if (!Guid.TryParseExact(Path.GetFileName(directory), "N", out var user) || new DirectoryInfo(directory).LinkTarget != null) continue;
            foreach (var path in Directory.EnumerateFiles(directory)) {
                if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var id)) continue;
                if (Load(Payload(user, id) + ".json") is { } item ? item.ExpiresAt <= clock.GetUtcNow()
                    : File.GetLastWriteTimeUtc(path) < clock.GetUtcNow().AddHours(-24)) Discard(user, id);
            }
            // Do not race the API between reserving a directory and creating its first file.
            if (reservations.Wait(0)) {
                try {
                    if (!Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory, false);
                } catch (IOException) { /* Still in use. */ }
                finally { reservations.Release(); }
            }
        }
    }
}

/// <summary>Expiry runs even if AI is later disabled.</summary>
public sealed class AssistantUploadCleanup(AssistantStagingArea area, ILogger<AssistantUploadCleanup> logger) : BackgroundService {
    protected override async Task ExecuteAsync(CancellationToken stoppingToken) {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
        do {
            try { area.Sweep(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
                logger.LogWarning("Temporary assistant storage was unavailable for cleanup.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
