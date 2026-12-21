using Prismedia.Application.Files;
using Prismedia.Contracts.Files;
using Prismedia.Domain.Entities;

namespace Prismedia.Infrastructure.Tests;

/// <summary>An upload appears in the library complete or not at all, and never replaces another file.</summary>
public sealed partial class FilesServiceTests {
    [Fact]
    public async Task AssistantFileMoveRequiresThePreviewedDestinationAndKeepsTheOriginalOnConflict() {
        var spool = Directory.CreateTempSubdirectory();
        try {
            var area = new Infrastructure.Assistant.AssistantStagingArea(spool.FullName, TimeProvider.System);
            var owner = TestUserContext.Admin();
            var attachments = new Infrastructure.Assistant.AssistantAttachments(area, owner, null!, CreateService());
            var file = await attachments.StartAsync(new("movie.mkv", 6), default);
            await attachments.AppendAsync(file.Id, 0, 6, Content("sample"), default);
            var preview = await attachments.PreviewAsync(file.Id, "Test Root", "Incoming", true, default);
            Assert.False(Directory.Exists(IncomingFolder));
            await Assert.ThrowsAsync<Application.Assistant.AssistantRunException>(() =>
                attachments.ImportAsync(preview with { RootId = Guid.NewGuid() }, default));
            Directory.CreateDirectory(IncomingFolder);
            var target = Path.Combine(IncomingFolder, "movie.mkv");
            await File.WriteAllTextAsync(target, "original");
            await Assert.ThrowsAsync<FileConflictException>(() => attachments.ImportAsync(preview, default));
            Assert.Equal("original", await File.ReadAllTextAsync(target));
            Assert.Equal(6, area.Get(owner.UserId, file.Id).Received);
            File.Delete(target);
            await attachments.ImportAsync(preview, default);
            Assert.Equal("sample", await File.ReadAllTextAsync(target));
            Assert.Empty(spool.GetFiles("*", SearchOption.AllDirectories));
        } finally { spool.Delete(true); }
    }

    private string IncomingFolder => Path.Combine(_tempRoot.FullName, "Incoming");

    [Fact]
    public async Task InterruptedUploadLeavesNothingBehindAndCanBeRetried() {
        var service = CreateService();
        using var request = new CancellationTokenSource();
        var visibleWhileCopying = true;
        await using var interrupted = new HookedStream("partial"u8.ToArray(), () => {
            visibleWhileCopying = File.Exists(Path.Combine(IncomingFolder, "movie.mkv"));
            request.Cancel();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            UploadAsync(service, request.Token, ("movie.mkv", interrupted)));

        Assert.False(visibleWhileCopying);
        Assert.Empty(Directory.GetFiles(IncomingFolder));
        Assert.Empty(Queue.Enqueued);

        await UploadAsync(service, default, ("movie.mkv", Content("complete")));

        Assert.Equal("complete", await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(IncomingFolder))));
    }

    [Fact]
    public async Task UploadNeverReplacesAFileThatTookItsNameWhileCopying() {
        var service = CreateService();
        var target = Path.Combine(IncomingFolder, "movie.mkv");
        await using var content = new HookedStream("second"u8.ToArray(), () => File.WriteAllText(target, "first"));

        await Assert.ThrowsAsync<FileConflictException>(() => UploadAsync(service, default, ("movie.mkv", content)));

        Assert.Equal(target, Assert.Single(Directory.GetFiles(IncomingFolder)));
        Assert.Equal("first", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task FilesStoredBeforeABatchFailsAreStillDiscovered() {
        var service = CreateService();
        Directory.CreateDirectory(IncomingFolder);
        await File.WriteAllTextAsync(Path.Combine(IncomingFolder, "taken.mkv"), "existing");

        await Assert.ThrowsAsync<FileConflictException>(() => UploadAsync(
            service, default, ("new.mkv", Content("new")), ("taken.mkv", Content("other"))));

        Assert.Equal("new", await File.ReadAllTextAsync(Path.Combine(IncomingFolder, "new.mkv")));
        Assert.Equal("existing", await File.ReadAllTextAsync(Path.Combine(IncomingFolder, "taken.mkv")));
        Assert.Contains(JobType.ScanLibrary, Queue.Enqueued.Select(job => job.Type));
    }

    [Fact]
    public async Task FilesStoredBeforeADisconnectAreStillDiscovered() {
        var service = CreateService();
        using var request = new CancellationTokenSource();
        await using var interrupted = new HookedStream("partial"u8.ToArray(), request.Cancel);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => UploadAsync(
            service, request.Token, ("first.mkv", Content("first")), ("second.mkv", interrupted)));

        Assert.Equal("first.mkv", Path.GetFileName(Assert.Single(Directory.GetFiles(IncomingFolder))));
        Assert.Contains(JobType.ScanLibrary, Queue.Enqueued.Select(job => job.Type));
    }

    [Fact]
    public async Task UploadClearsOnlyItsOwnAbandonedTemporaryFiles() {
        var service = CreateService();
        Directory.CreateDirectory(IncomingFolder);
        var abandoned = await CreatePartAsync($".prismedia-upload-{Guid.NewGuid():N}.part", days: 2);
        var active = await CreatePartAsync($".prismedia-upload-{Guid.NewGuid():N}.part", days: 0);
        var unrelated = await CreatePartAsync(".prismedia-upload-notes.part", days: 2);

        await UploadAsync(service, default, ("movie.mkv", Content("movie")));

        Assert.False(File.Exists(abandoned));
        Assert.True(File.Exists(active));
        Assert.True(File.Exists(unrelated));

        async Task<string> CreatePartAsync(string name, int days) {
            var path = Path.Combine(IncomingFolder, name);
            await File.WriteAllTextAsync(path, "partial");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-days));
            return path;
        }
    }

    private Task UploadAsync(
        FilesService service, CancellationToken cancellationToken, params (string Name, Stream Content)[] items) =>
        service.UploadAsync(
            new FileUploadRequest(
                _rootId, "Incoming", items.Select(item => new FileUploadItem(item.Name, item.Content)).ToArray()),
            hideNsfw: false,
            cancellationToken);

    private static MemoryStream Content(string text) => new(System.Text.Encoding.UTF8.GetBytes(text));

    /// <summary>Runs a hook after the first byte is read, while the upload is still open.</summary>
    private sealed class HookedStream(byte[] content, Action afterFirstByte) : Stream {
        private readonly MemoryStream _inner = new(content);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) {
            cancellationToken.ThrowIfCancellationRequested();
            // Hand out one byte at a time so an interruption always happens partway through the file.
            var read = await _inner.ReadAsync(buffer[..1], cancellationToken);
            if (_inner.Position == 1) {
                afterFirstByte();
            }

            return read;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
