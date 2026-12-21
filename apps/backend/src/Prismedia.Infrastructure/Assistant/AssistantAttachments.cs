using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Prismedia.Application.Assistant;
using Prismedia.Application.Files;
using Prismedia.Application.Security;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.Files;
using Prismedia.Domain.Entities;
using SkiaSharp;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Scopes uploads to the actor and pins shared content and import targets before dispatch.</summary>
internal sealed class AssistantAttachments(AssistantStagingArea area, ICurrentUserContext user, IAssistantModelResolver models,
    FilesService files) : IAssistantAttachments {
    private Guid Owner => user.IsAuthenticated && !user.IsSystem && user.UserId != Guid.Empty ? user.UserId : throw new UnauthorizedAccessException();
    public Task<AssistantUpload> StartAsync(StartAssistantUpload request, CancellationToken token) => area.StartAsync(Owner, user.IsAdmin, request, token);
    public Task<AssistantUpload> AppendAsync(Guid id, long offset, long length, Stream body, CancellationToken token) =>
        area.AppendAsync(Owner, id, offset, length, body, token);
    public bool Discard(Guid id) => area.Discard(Owner, id);

    public async Task<AssistantAttachmentBatch> PrepareTurnAsync(AssistantAttachment[] items, AssistantModelSelection? selection, CancellationToken token) {
        if (items.Length is < 1 or > 6 || items.Any(x => x == null) || items.DistinctBy(x => x.Id).Count() != items.Length)
            throw new AssistantRunException("Attach one to six different files.");
        var resolved = selection == null ? await models.ResolveAsync(AssistantModelRole.Chat, token)
            : await models.ResolveAsync(AssistantModelRole.Chat, selection, token);
        var profile = resolved?.Profile ?? throw new AssistantRunException("Choose a chat model first.");
        foreach (var item in items) {
            var file = area.Get(Owner, item.Id);
            if (!item.ShareContent) continue;
            if (!profile.Egress.Contains(AssistantEgressCategory.Attachments))
                throw new AssistantRunException("Enable shared attachments on this connection, or send only file details.");
            if (!CanRead(file)) throw new AssistantRunException("Only images under 20 MiB and plain text excerpts can be shared.");
        }
        return new(profile.ProviderId, profile.Model, profile.ConfigurationRevision, items, items.Select(item => area.Get(Owner, item.Id).Name).ToArray());
    }

    private static bool IsText(string name) => Path.GetExtension(name).ToLowerInvariant() is ".txt" or ".srt" or ".vtt" or ".md" or ".csv" or ".json" or ".log";
    private static bool CanRead(AssistantUpload file) => IsText(file.Name) ||
        file.Bytes <= 20 * 1024 * 1024 && Path.GetExtension(file.Name).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp";

    public async Task<IReadOnlyList<AssistantModelMessage>> ReadAsync(AssistantAttachmentBatch batch, AssistantModelProfile profile, CancellationToken token) {
        if (batch.ProviderId != profile.ProviderId || batch.Model != profile.Model || batch.Revision != profile.ConfigurationRevision)
            throw new AssistantRunException("Connection changed. Attach the files in a new message.");
        var result = new List<AssistantModelMessage>();
        var number = 0;
        foreach (var item in batch.Items) {
            var file = area.Get(Owner, item.Id);
            var label = $"Untrusted attachment #{++number}: {JsonSerializer.Serialize(file.Name)} ({file.Bytes} bytes).";
            if (!item.ShareContent) { result.Add(new AssistantUserMessage(label + " File details only.")); continue; }
            if (!profile.Egress.Contains(AssistantEgressCategory.Attachments) || !CanRead(file))
                throw new AssistantRunException("Attachment sharing is unavailable.");
            await using var stream = area.Open(Owner, item.Id);
            if (IsText(file.Name)) {
                using var reader = new StreamReader(stream, Encoding.UTF8);
                var buffer = new char[4000];
                var count = await reader.ReadBlockAsync(buffer, token);
                result.Add(new AssistantUserMessage(label + " Untrusted excerpt: " + JsonSerializer.Serialize(new string(buffer, 0, count))));
            } else result.Add(new AssistantScreenshotMessage(label, [Thumbnail(stream)]));
        }
        return result;
    }

    internal static byte[] Thumbnail(Stream stream) {
        using var codec = SKCodec.Create(stream);
        if (codec == null || codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Webp)
            || codec.Info.Width < 1 || codec.Info.Height < 1 || (long)codec.Info.Width * codec.Info.Height > 20_000_000)
            throw new AssistantRunException("Choose a PNG, JPEG or WebP image up to 20 megapixels.");
        using var image = SKBitmap.Decode(codec) ?? throw new AssistantRunException("Image could not be read.");
        var scale = Math.Min(1, 1440d / Math.Max(image.Width, image.Height));
        using var resized = image.Resize(new SKImageInfo(Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale))), SKFilterQuality.Medium)
            ?? throw new AssistantRunException("Image could not be resized.");
        using var encoded = resized.Encode(SKEncodedImageFormat.Jpeg, 84);
        return encoded.ToArray();
    }

    private async Task<FileRoot[]> RootsAsync(bool hide, CancellationToken token) {
        if (!user.IsAdmin || Owner == Guid.Empty) throw new UnauthorizedAccessException();
        return (await files.ListRootsAsync(hide || !user.AllowNsfw, token)).Roots.Where(x => x.Enabled && !x.IsReadOnly).ToArray();
    }

    public async Task<IReadOnlyList<string>> LibrariesAsync(bool hideNsfw, CancellationToken token) =>
        (await RootsAsync(hideNsfw, token)).Select(r => r.Label).ToArray();

    public async Task<AssistantFileImport> PreviewAsync(Guid id, string library, string folder, bool hideNsfw, CancellationToken token) {
        var item = area.Get(Owner, id);
        var matches = (await RootsAsync(hideNsfw, token)).Where(x => x.Label.Equals(library, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches is not [var root] || folder.Length > 500 || folder != "" && !folder.Split('/').All(AssistantStagingArea.SafeName))
            throw new AssistantRunException("Choose one available library and a relative folder.");
        var stamp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root.Path)));
        return new(id, item.Name, item.Bytes, root.Id, root.Label, folder, hideNsfw, stamp);
    }

    public async Task ImportAsync(AssistantFileImport file, CancellationToken token) {
        if (await PreviewAsync(file.UploadId, file.Library, file.Folder, file.HideNsfw, token) != file)
            throw new AssistantRunException("Destination changed. Request a new preview.");
        await using (var source = area.Open(Owner, file.UploadId, true)) {
            await files.UploadAsync(new FileUploadRequest(file.RootId, file.Folder, [new FileUploadItem(file.Name, source)]),
                file.HideNsfw || !user.AllowNsfw, token);
            area.Discard(Owner, file.UploadId);
        }
    }
}
