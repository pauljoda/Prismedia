using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Prismedia.Contracts.Media;
using Prismedia.Contracts.Plugins;
using Prismedia.Infrastructure.Plugins;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Media.Processing;
using Prismedia.Infrastructure.Persistence.Entities;
using SkiaSharp;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>One re-encoded image. Neither the original metadata nor the remote address enters history.</summary>
internal sealed record PreparedImage(EntityFileRole Role, int Width, int Height, byte[] Jpeg, double Detail) {
    internal string Hash => Convert.ToHexString(SHA256.HashData(Jpeg));
    internal string? Thumbnail() {
        using var bitmap = SKBitmap.Decode(Jpeg);
        var scale = Math.Min(1d, 320d / Math.Max(Height, Width));
        using var small = bitmap.Resize(new SKImageInfo((int)(Width * scale), (int)(Height * scale)), SKFilterQuality.High);
        using var data = small?.Encode(SKEncodedImageFormat.Jpeg, 80);
        return data == null ? null : Convert.ToBase64String(data.ToArray());
    }
}
internal sealed record SavedImage(Guid Id, string Role, int Width, int Height, string Hash);

/// <summary>Fetches a bounded raster from a public HTTPS origin before the catalog transaction.</summary>
internal sealed class MonitorArtwork(AssetPathService assets) {
    private readonly HttpClient client = Client;
    internal MonitorArtwork(AssetPathService assets, HttpClient transport) : this(assets) => client = transport;
    private const int Limit = 8 * 1024 * 1024;
    private static readonly HttpClient Client = new(new SocketsHttpHandler {
        AllowAutoRedirect = false, UseProxy = false, UseCookies = false, ConnectCallback = ConnectAsync,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    }) { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = Limit };

    // Pin the connection to an approved IPv4 address. The TLS host remains the original DNS name.
    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken token) {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, AddressFamily.InterNetwork, token);
        var address = addresses.FirstOrDefault(IsPublic) ?? throw new HttpRequestException("Artwork host unavailable.");
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try {
            await socket.ConnectAsync(address, 443, token);
            return new NetworkStream(socket, ownsSocket: true);
        } catch {
            socket.Dispose();
            throw;
        }
    }

    internal static bool IsPublic(IPAddress address) => address.GetAddressBytes() switch {
        [0 or 10 or 127 or >= 224, ..] or [100, >= 64 and <= 127, ..] or [169, 254, ..]
            or [172, >= 16 and <= 31, ..] or [192, 0 or 168, ..] or [192, 88, 99, _]
            or [198, 18 or 19, ..] or [198, 51, 100, _] or [203, 0, 113, _] => false,
        [_, _, _, _] => true,
        _ => false
    };

    // Fetch at most three distinct sources. Provider hints decide which to inspect, never the final dimensions.
    internal async Task<PreparedImage?> ChooseAsync(EntityKind kind, IReadOnlyList<ImageCandidate> images, CancellationToken token) {
        var presentation = EntityKindRegistry.Describe(kind).Presentation;
        var target = Math.Min(1d, (double)presentation.ThumbnailWidth / presentation.ThumbnailHeight);
        double Fit(int width, int height) => Math.Exp(-3 * Math.Abs(Math.Log(width / (height * target))));
        var shortlist = images.Take(80).Where(i => ImageKindRoleResolver.RoleFor(i.Kind) is EntityFileRole.Poster or EntityFileRole.Cover)
            .Where(i => !string.IsNullOrWhiteSpace(i.Url)).DistinctBy(i => i.Url)
            .OrderByDescending(i => i.Width is > 0 && i.Height is > 0 ? Fit(i.Width.Value, i.Height.Value) : .5)
            .ThenByDescending(i => i.Rank).Take(3);
        PreparedImage? best = null;
        var bestScore = double.MinValue;
        foreach (var candidate in shortlist) {
            var image = await FetchAsync(candidate.Url, ImageKindRoleResolver.RoleFor(candidate.Kind), token);
            if (image == null || image.Width > image.Height * 1.12 || image.Detail < .005) continue;
            var resolution = Math.Min(1, Math.Min(image.Width / 800d, image.Height / 1000d));
            var score = 5 * Fit(image.Width, image.Height) + 3 * resolution + Math.Min(1, image.Detail * 5);
            if (score <= bestScore) continue;
            best = image;
            bestScore = score;
        }
        return best;
    }

    // Local contrast across a fixed grid discounts flat placeholders and costs the same for large originals.
    private static double Detail(SKBitmap bitmap) {
        double sum = 0;
        for (var y = 1; y < 48; y++) {
            for (var x = 1; x < 48; x++) {
                var pixel = bitmap.GetPixel(x * bitmap.Width / 48, y * bitmap.Height / 48);
                var near = bitmap.GetPixel((x - 1) * bitmap.Width / 48, (y - 1) * bitmap.Height / 48);
                sum += Math.Abs(pixel.Red - near.Red) + Math.Abs(pixel.Green - near.Green) + Math.Abs(pixel.Blue - near.Blue);
            }
        }
        return sum / (47 * 47 * 3 * 255);
    }

    internal async Task<PreparedImage?> FetchAsync(string url, EntityFileRole role, CancellationToken token) {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.Port != 443 || uri.HostNameType != UriHostNameType.Dns || uri.UserInfo.Length != 0 || uri.IsLoopback) return null;
        try {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, token);
            if (response.StatusCode != HttpStatusCode.OK) return null;
            return Normalize(await response.Content.ReadAsByteArrayAsync(token), role);
        } catch (HttpRequestException) { return null; }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
    }

    internal static PreparedImage? Normalize(byte[] bytes, EntityFileRole role) {
        if (bytes.Length is 0 or > Limit) return null;
        using var stream = new SKMemoryStream(bytes);
        using var codec = SKCodec.Create(stream);
        if (codec == null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Webp or SKEncodedImageFormat.Png))
            return null;
        var (width, height) = (codec.Info.Width, codec.Info.Height);
        if (width < 240 || height < 240 || (long)width * height > 16_000_000 || width > height * 2L || height > width * 3L) return null;
        using var bitmap = new SKBitmap(width, height);
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success) return null;
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data is { Size: > 0 and <= Limit } ? new(role, width, height, data.ToArray(), Detail(bitmap)) : null;
    }

    internal static string Url(Guid entity, Guid id) => $"{AssetPaths.AssetsUrlPrefix}plugins/artwork/{entity}/{id:N}.jpg";
    private string PathFor(Guid entity, Guid id) => assets.ResolveAssetDiskPath(Url(entity, id))!;

    internal async Task<(SavedImage, EntityFileRow)> PublishAsync(Guid entity, PreparedImage image, DateTimeOffset now, CancellationToken token) {
        var id = Guid.NewGuid();
        var path = PathFor(entity, id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
        try {
            await using (output) await output.WriteAsync(image.Jpeg, token);
        } catch {
            Remove(entity, id);
            throw;
        }
        return (new(id, image.Role.ToCode(), image.Width, image.Height, image.Hash),
            new() { Id = id, EntityId = entity, Role = image.Role, Path = Url(entity, id), MimeType = MediaContentTypes.ImageJpeg,
                SizeBytes = image.Jpeg.Length, Source = FileSourceKind.Custom.ToCode(), CreatedAt = now, UpdatedAt = now });
    }

    internal async Task<bool> UnchangedAsync(EntityFileRow row, SavedImage image, CancellationToken token) {
        if (row.Path != Url(row.EntityId, image.Id) || row.Role.ToCode() != image.Role || row.MimeType != MediaContentTypes.ImageJpeg
            || row.Source != FileSourceKind.Custom.ToCode()) return false;
        var file = new FileInfo(PathFor(row.EntityId, image.Id));
        if (!file.Exists || file.LinkTarget != null || file.Length != row.SizeBytes || file.Length > Limit) return false;
        await using var input = file.OpenRead();
        return Convert.ToHexString(await SHA256.HashDataAsync(input, token)) == image.Hash;
    }

    internal void Remove(Guid entity, Guid id) {
        try { File.Delete(PathFor(entity, id)); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
