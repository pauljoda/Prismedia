using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Headers;

namespace Prismedia.Api.Tests;

public sealed class StaticSpaFallbackTests : IDisposable {
    private readonly string _cacheRoot = Path.Combine(Path.GetTempPath(), $"prismedia-cache-{Guid.NewGuid():N}");

    [Fact]
    public async Task ServesGeneratedAssetsWhenCacheDirectoryIsCreatedByStartup() {
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.UseSetting("Prismedia:CacheDir", _cacheRoot))
            .WithTestAuth();
        using var client = factory.CreateAuthenticatedClient();

        using var health = await client.GetAsync("/api/health");
        health.EnsureSuccessStatusCode();

        var thumbnailPath = Path.Combine(_cacheRoot, "videos", "example", "thumb.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(thumbnailPath)!);
        await File.WriteAllBytesAsync(thumbnailPath, [(byte)0xff, (byte)0xd8, (byte)0xff, (byte)0xd9]);

        using var response = await client.GetAsync("/assets/videos/example/thumb.jpg");
        var bytes = await response.Content.ReadAsByteArrayAsync();

        response.EnsureSuccessStatusCode();
        Assert.Equal("image/jpeg", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal([(byte)0xff, (byte)0xd8, (byte)0xff, (byte)0xd9], bytes);
    }

    /// <summary>
    /// Asset URLs need no sign-in, so only published artwork may answer there. The same cache also
    /// holds converted video and private working files.
    /// </summary>
    [Theory]
    [InlineData("grid-thumbs/example.jpg", true)]
    [InlineData("plugins/artwork/example/poster.jpg", true)]
    [InlineData("videos/example/thumb.jpg", true)]
    [InlineData("videos/example/trickplay-frames/frame-00001.jpg", false)]
    [InlineData("videos/example/Trickplay-Frames/frame-00001.jpg", false)]
    [InlineData("videos/example/subtitles/track.txt", false)]
    [InlineData("hlsv/example/seg_00000.ts", false)]
    [InlineData("hlsv/example/init.mp4", false)]
    [InlineData("trickplay/example/320/0.jpg", false)]
    [InlineData("book-pages/example/0.jpg", false)]
    [InlineData("keyframes/example.json", false)]
    [InlineData("plugins/requests/example.json", false)]
    public async Task ServesOnlyPublishedCacheFoldersWithoutSignIn(string relativePath, bool published) {
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.UseSetting("Prismedia:CacheDir", _cacheRoot))
            .WithTestAuth();
        using var client = factory.CreateClient();
        var file = Path.Combine(_cacheRoot, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, "cached");

        using var response = await client.GetAsync($"/assets/{relativePath}");

        Assert.Equal(published ? HttpStatusCode.OK : HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task StaticWebRootDoesNotTurnUnknownJsonRoutesIntoSuccessfulSpaResponses() {
        var staticRoot = Path.Combine(_cacheRoot, "static-web");
        Directory.CreateDirectory(staticRoot);
        await File.WriteAllTextAsync(Path.Combine(staticRoot, "index.html"), "<html>Prismedia shell</html>");
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder
                .UseSetting("Prismedia:CacheDir", _cacheRoot)
                .UseSetting("Prismedia:StaticWebRoot", staticRoot))
            .WithTestAuth();
        using var client = factory.CreateAuthenticatedClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/System/Info/Public");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
    }

    public void Dispose() {
        if (Directory.Exists(_cacheRoot)) {
            Directory.Delete(_cacheRoot, recursive: true);
        }
    }
}
