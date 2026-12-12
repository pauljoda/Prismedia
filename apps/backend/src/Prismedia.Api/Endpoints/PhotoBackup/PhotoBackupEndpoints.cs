using Microsoft.AspNetCore.Mvc;
using Prismedia.Api.Security;
using Prismedia.Application.PhotoBackup;
using Prismedia.Contracts.Media;
using Prismedia.Contracts.PhotoBackup;
using Prismedia.Contracts.System;

namespace Prismedia.Api.Endpoints;

/// <summary>
/// Photo backup for companion apps. Available to admins and to members who may create libraries, since
/// both can already add content to a library.
/// </summary>
public static class PhotoBackupEndpoints {
    /// <summary>Maps the photo backup routes.</summary>
    public static RouteGroupBuilder MapPhotoBackupEndpoints(this IEndpointRouteBuilder routes) {
        var group = routes.MapGroup("/api/photo-backup")
            .RequireLibraryCreation()
            .WithTags("PhotoBackup");

        group.MapGet("/libraries", async (
            bool? hideNsfw, HttpContext httpContext, PhotoBackupService backup, CancellationToken cancellationToken) =>
            Results.Ok(await backup.ListLibrariesAsync(
                NsfwVisibility.ShouldHide(hideNsfw, httpContext), cancellationToken)))
            .WithName("ListPhotoBackupLibraries")
            .WithSummary("Lists the libraries that can receive backed-up photos.")
            .Produces<PhotoBackupLibrariesResponse>();

        group.MapGet("/folders", async (
            Guid rootId,
            string? path,
            bool? hideNsfw,
            HttpContext httpContext,
            PhotoBackupService backup,
            CancellationToken cancellationToken) =>
            FilesEndpoints.ToResult(await FilesEndpoints.RunAsync(() => backup.ListFoldersAsync(
                rootId, path, NsfwVisibility.ShouldHide(hideNsfw, httpContext), cancellationToken))))
            .WithName("ListPhotoBackupFolders")
            .WithSummary("Lists folders that can hold a device's photos.")
            .Produces<PhotoBackupFoldersResponse>()
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        group.MapPost("/folders", async (
            PhotoBackupFolderCreateRequest request,
            bool? hideNsfw,
            HttpContext httpContext,
            PhotoBackupService backup,
            CancellationToken cancellationToken) =>
            FilesEndpoints.ToResult(await FilesEndpoints.RunAsync(() => backup.CreateFolderAsync(
                request, NsfwVisibility.ShouldHide(hideNsfw, httpContext), cancellationToken))))
            .WithName("CreatePhotoBackupFolder")
            .WithSummary("Creates a device's backup folder.")
            .Produces<PhotoBackupFolder>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict);

        group.MapPost("/files/match", async (
            PhotoBackupMatchRequest request,
            bool? hideNsfw,
            HttpContext httpContext,
            PhotoBackupService backup,
            CancellationToken cancellationToken) =>
            FilesEndpoints.ToResult(await FilesEndpoints.RunAsync(() => backup.MatchAsync(
                request, NsfwVisibility.ShouldHide(hideNsfw, httpContext), cancellationToken))))
            .WithName("MatchPhotoBackupFile")
            .WithSummary("Reports whether an identical photo is already in the backup folder.")
            .Produces<PhotoBackupMatchResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        group.MapPost("/files", async (
            Guid rootId,
            string folder,
            string name,
            string sha256,
            DateTimeOffset? capturedAt,
            bool? hideNsfw,
            HttpContext httpContext,
            PhotoBackupService backup,
            CancellationToken cancellationToken) =>
            FilesEndpoints.ToResult(await FilesEndpoints.RunAsync(() => backup.StoreAsync(
                rootId,
                folder,
                new IncomingPhoto(name, sha256, capturedAt),
                httpContext.Request.Body,
                NsfwVisibility.ShouldHide(hideNsfw, httpContext),
                cancellationToken))))
            .WithName("UploadPhotoBackupFile")
            .WithSummary("Stores one photo or video from the raw request body.")
            .Accepts<Stream>(MediaContentTypes.OctetStream)
            // Phone videos are often several gigabytes, and the body is streamed to disk.
            .WithMetadata(new DisableRequestSizeLimitAttribute())
            .Produces<PhotoBackupFile>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        return group;
    }
}
