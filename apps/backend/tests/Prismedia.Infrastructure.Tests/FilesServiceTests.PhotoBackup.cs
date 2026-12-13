using System.Security.Cryptography;
using System.Text;
using Prismedia.Application.Files;
using Prismedia.Application.PhotoBackup;
using Prismedia.Application.Security;
using Prismedia.Contracts.PhotoBackup;
using Prismedia.Contracts.System;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Files;

namespace Prismedia.Infrastructure.Tests;

/// <summary>Photo backup never loses or overwrites a file, and never stores the same photo twice.</summary>
public sealed partial class FilesServiceTests {
    private const string PhoneFolder = "Phone";
    private static readonly DateTimeOffset CapturedAt = new(2019, 6, 1, 12, 30, 0, TimeSpan.Zero);
    private readonly RecordingBackupLog _backupLog = new();

    [Fact]
    public async Task BackedUpPhotoIsStoredWithItsCaptureDateAndQueuedForTheGallery() {
        var backup = await CreateBackupAsync();

        var stored = await StoreAsync(backup, "IMG_0001.HEIC", "photo");

        Assert.Equal(new PhotoBackupFile("Phone/IMG_0001.HEIC", AlreadyStored: false), stored);
        var path = Path.Combine(_tempRoot.FullName, PhoneFolder, "IMG_0001.HEIC");
        Assert.Equal("photo", await File.ReadAllTextAsync(path));
        Assert.Equal(CapturedAt.UtcDateTime, File.GetLastWriteTimeUtc(path));
        Assert.Contains(JobType.ScanGallery, Queue.Enqueued.Select(job => job.Type));
    }

    [Fact]
    public async Task DifferentPhotosSharingANameAreBothKeptAndEachIsRecognizedAgain() {
        var backup = await CreateBackupAsync();
        await StoreAsync(backup, "IMG_0001.JPG", "first");

        var second = await StoreAsync(backup, "IMG_0001.JPG", "other");
        var repeated = await StoreAsync(backup, "IMG_0001.JPG", "other");

        Assert.Equal(new PhotoBackupFile("Phone/IMG_0001 (2).JPG", AlreadyStored: false), second);
        Assert.Equal(new PhotoBackupFile("Phone/IMG_0001 (2).JPG", AlreadyStored: true), repeated);
        Assert.Equal("Phone/IMG_0001.JPG", await MatchAsync(backup, "IMG_0001.JPG", "first"));
        Assert.Equal("Phone/IMG_0001 (2).JPG", await MatchAsync(backup, "IMG_0001.JPG", "other"));
        Assert.Equal(5, _backupLog.Folders.Count(folder => folder == (_rootId, PhoneFolder, true)));
        Assert.Null(await MatchAsync(backup, "IMG_0001.JPG", "third"));
        Assert.Equal(5, _backupLog.Folders.Count(folder => folder == (_rootId, PhoneFolder, true)));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_tempRoot.FullName, PhoneFolder)).Length);
    }

    [Fact]
    public async Task PhotoThatArrivesDamagedLeavesNothingBehind() {
        var backup = await CreateBackupAsync();

        var error = await Assert.ThrowsAsync<FileOperationException>(() => backup.StoreAsync(
            _rootId, PhoneFolder, new IncomingPhoto("IMG_0001.JPG", Hash("photo"), CapturedAt),
            new MemoryStream("pho"u8.ToArray()), hideNsfw: false, default));

        Assert.Equal(ApiProblemCodes.InvalidUpload, error.Code);
        Assert.Empty(Directory.GetFiles(Path.Combine(_tempRoot.FullName, PhoneFolder)));
    }

    [Theory]
    [InlineData("../Elsewhere", "IMG_0001.JPG", ApiProblemCodes.InvalidPath)]
    [InlineData("", "IMG_0001.JPG", ApiProblemCodes.InvalidPath)]
    [InlineData("Missing", "IMG_0001.JPG", ApiProblemCodes.NotFound)]
    [InlineData(PhoneFolder, "../IMG_0001.JPG", ApiProblemCodes.InvalidPath)]
    [InlineData(PhoneFolder, "script.sh", ApiProblemCodes.InvalidUpload)]
    public async Task PhotosOnlyEnterAnExistingFolderAsMedia(string folder, string name, string problem) {
        var backup = await CreateBackupAsync();

        var error = await Assert.ThrowsAsync<FileOperationException>(() => StoreAsync(backup, name, "photo", folder));

        Assert.Equal(problem, error.Code);
    }

    [Fact]
    public async Task ExistingFolderNameIsAConflictSoDevicesDoNotMixPhotos() {
        var backup = await CreateBackupAsync();

        await Assert.ThrowsAsync<FileConflictException>(() => backup.CreateFolderAsync(
            new PhotoBackupFolderCreateRequest(_rootId, null, PhoneFolder), hideNsfw: false, default));

        var folders = await backup.ListFoldersAsync(_rootId, null, hideNsfw: false, default);
        Assert.Equal([new PhotoBackupFolder(PhoneFolder, PhoneFolder)], folders.Folders);
    }

    [Fact]
    public async Task MembersBackUpOnlyToImageLibrariesTheyCanOpen() {
        var allowed = await CreateBackupAsync(TestUserContext.Member(_rootId));
        var denied = await CreateBackupAsync(TestUserContext.Member());

        Assert.Equal([_rootId], (await allowed.ListLibrariesAsync(false, default)).Libraries.Select(root => root.Id));
        Assert.Empty((await denied.ListLibrariesAsync(false, default)).Libraries);
        var error = await Assert.ThrowsAsync<FileOperationException>(() => StoreAsync(denied, "IMG_0001.JPG", "photo"));
        Assert.Equal(ApiProblemCodes.RootNotFound, error.Code);

        Persistence.Roots[_rootId] = Persistence.Roots[_rootId] with { IsReadOnly = true };
        Assert.Empty((await allowed.ListLibrariesAsync(false, default)).Libraries);
        Persistence.Roots[_rootId] = Persistence.Roots[_rootId] with { IsReadOnly = false, ScanImages = false };
        Assert.Empty((await allowed.ListLibrariesAsync(false, default)).Libraries);
    }

    private async Task<PhotoBackupService> CreateBackupAsync(ICurrentUserContext? user = null) {
        var files = CreateService();
        var backup = new PhotoBackupService(
            Persistence,
            new LocalPhotoBackupStorage(new TestFileMutationGuard()),
            files,
            user ?? TestUserContext.Admin(),
            _backupLog,
            TimeProvider.System);
        if (!Directory.Exists(Path.Combine(_tempRoot.FullName, PhoneFolder))) {
            Assert.Equal(
                new PhotoBackupFolder(PhoneFolder, PhoneFolder),
                await new PhotoBackupService(
                    Persistence,
                    new LocalPhotoBackupStorage(new TestFileMutationGuard()),
                    files,
                    TestUserContext.Admin(),
                    _backupLog,
                    TimeProvider.System)
                    .CreateFolderAsync(new(_rootId, null, PhoneFolder), hideNsfw: false, default));
            Queue.Enqueued.Clear();
        }

        return backup;
    }

    private Task<PhotoBackupFile> StoreAsync(
        PhotoBackupService backup, string name, string content, string folder = PhoneFolder) =>
        backup.StoreAsync(
            _rootId, folder, new IncomingPhoto(name, Hash(content), CapturedAt),
            new MemoryStream(Encoding.UTF8.GetBytes(content)), hideNsfw: false, default);

    private async Task<string?> MatchAsync(PhotoBackupService backup, string name, string content) =>
        (await backup.MatchAsync(
            new(_rootId, PhoneFolder, name, content.Length, Hash(content)), hideNsfw: false, default)).Path;

    private static string Hash(string content) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant();

    private sealed class RecordingBackupLog : IPhotoBackupLog {
        public List<(Guid RootId, string Path, bool BackedUp)> Folders { get; } = [];

        public Task RecordAsync(Guid rootId, string path, DateTimeOffset? backedUpAt, CancellationToken cancellationToken) {
            Folders.Add((rootId, path, backedUpAt is not null));
            return Task.CompletedTask;
        }
    }
}
