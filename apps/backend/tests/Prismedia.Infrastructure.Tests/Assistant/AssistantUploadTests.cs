using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Assistant;
using SkiaSharp;

namespace Prismedia.Infrastructure.Tests.Assistant;

public sealed class AssistantUploadTests : IDisposable {
    private sealed class Clock : TimeProvider {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    public void Dispose() => folder.Delete(true);

    [Fact]
    public async Task RetryResumesExactlyOnceAndAbandonedDataExpires() {
        var clock = new Clock();
        var area = new AssistantStagingArea(folder.FullName, clock);
        var owner = Guid.NewGuid();
        foreach (var invalid in new[] { "../name", "path/file", "a\\b", ".hidden", "a\nb", "a\u202eb" })
            await Assert.ThrowsAsync<AssistantRunException>(() => area.StartAsync(owner, true, new(invalid, 1), default));
        var upload = await area.StartAsync(owner, false, new("sample.mkv", 6), default);
        Assert.Throws<AssistantRunException>(() => area.Open(owner, upload.Id));
        await Assert.ThrowsAsync<AssistantRunException>(() => area.AppendAsync(owner, upload.Id, 0, 3, new MemoryStream([1]), default));
        Assert.Equal(0, area.Get(owner, upload.Id, false).Received);
        await area.AppendAsync(owner, upload.Id, 0, 3, new MemoryStream([1, 2, 3]), default);
        var replay = await area.AppendAsync(owner, upload.Id, 0, 3, new MemoryStream([4, 5, 6]), default);
        Assert.Equal(3, replay.Received);
        await area.AppendAsync(owner, upload.Id, 3, 3, new MemoryStream([4, 5, 6]), default);
        Assert.Throws<AssistantRunException>(() => area.Open(Guid.NewGuid(), upload.Id));
        area.Discard(Guid.NewGuid(), upload.Id);
        await using (var input = area.Open(owner, upload.Id)) {
            var contents = new byte[6];
            await input.ReadExactlyAsync(contents);
            Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, contents);
        }
        clock.Now = clock.Now.AddHours(25);
        Assert.Throws<AssistantRunException>(() => area.Open(owner, upload.Id));
        area.Sweep();
        Assert.Empty(folder.GetFiles("*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task SharingRequiresBothConsentAndTheOriginalConnection() {
        var area = new AssistantStagingArea(folder.FullName, TimeProvider.System);
        var user = TestUserContext.Admin();
        var storage = new AssistantAttachments(area, user, null!, null!);
        var file = await storage.StartAsync(new("private.txt", 5000), default);
        await storage.AppendAsync(file.Id, 0, 5000, new MemoryStream(Enumerable.Repeat((byte)'q', 5000).ToArray()), default);
        var profile = new AssistantModelProfile(Guid.NewGuid(), "Local", AssistantProviderKind.OpenAiCompatible, "test",
            new HashSet<AssistantEgressCategory> { AssistantEgressCategory.Attachments });
        var batch = new AssistantAttachmentBatch(profile.ProviderId, profile.Model, default, [new(file.Id, false)], [file.Name]);
        var details = Assert.IsType<AssistantUserMessage>(Assert.Single(await storage.ReadAsync(batch, profile, default)));
        Assert.DoesNotContain("qq", details.Text);
        batch = batch with { Items = [new(file.Id, true)] };
        await Assert.ThrowsAsync<AssistantRunException>(() => storage.ReadAsync(batch, profile with { ProviderId = Guid.NewGuid() }, default));
        await Assert.ThrowsAsync<AssistantRunException>(() => storage.ReadAsync(batch, profile with { Egress = new HashSet<AssistantEgressCategory>() }, default));
        var text = Assert.IsType<AssistantUserMessage>(Assert.Single(await storage.ReadAsync(batch, profile, default)));
        Assert.Contains(new string('q', 4000), text.Text);
        Assert.DoesNotContain(new string('q', 4001), text.Text);
        using var original = new SKBitmap(1920, 1080);
        using var encoded = original.Encode(SKEncodedImageFormat.Png, 90);
        using var image = SKBitmap.Decode(AssistantAttachments.Thumbnail(new MemoryStream(encoded.ToArray())));
        Assert.Equal(1440, image.Width);
        Assert.Equal(810, image.Height);
    }
}
