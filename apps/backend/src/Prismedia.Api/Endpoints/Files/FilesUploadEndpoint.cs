using Microsoft.AspNetCore.Mvc;
using Prismedia.Application.Files;
using Prismedia.Contracts.Files;
using Prismedia.Contracts.System;

namespace Prismedia.Api.Endpoints;

internal static class FilesUploadEndpoint {
    internal static RouteGroupBuilder MapFilesUploadEndpoint(this RouteGroupBuilder group) {
        group.MapPost("/upload", async (
            HttpRequest request,
            FilesService files,
            CancellationToken cancellationToken) => {
            if (!request.HasFormContentType) {
                return Results.BadRequest(new ApiProblem(ApiProblemCodes.InvalidUpload, "Files upload expects multipart form data."));
            }

            var form = await request.ReadFormAsync(cancellationToken);
            if (!Guid.TryParse(form["rootId"], out var rootId)) {
                return Results.BadRequest(new ApiProblem(ApiProblemCodes.InvalidUpload, "Files upload requires a rootId."));
            }

            var targetPath = form["targetPath"].FirstOrDefault();
            var relativePaths = form["relativePaths"].ToArray();
            var uploadItems = form.Files.Select((file, index) =>
                new FileUploadItem(
                    index < relativePaths.Length && !string.IsNullOrWhiteSpace(relativePaths[index])
                        ? relativePaths[index]!
                        : file.FileName,
                    file.OpenReadStream())).ToArray();

            try {
                return FilesEndpoints.ToResult(await FilesEndpoints.RunAsync(() =>
                    files.UploadAsync(
                        new FileUploadRequest(rootId, targetPath, uploadItems),
                        NsfwVisibility.ShouldHide(null, request.HttpContext),
                        cancellationToken)));
            } finally {
                foreach (var item in uploadItems) {
                    await item.Content.DisposeAsync();
                }
            }
        })
            .WithName("UploadFiles")
            .WithSummary("Uploads files into a watched-root folder.")
            .WithMetadata(new RequestFormLimitsAttribute { MultipartBodyLengthLimit = UploadLimits.MultipartMediaBytes })
            .WithMetadata(new RequestSizeLimitAttribute(UploadLimits.MultipartMediaBytes))
            .DisableAntiforgery()
            .Produces<FileOperationResponse>();

        return group;
    }
}
