using System.Text.Json;
using Prismedia.Application.Entities;
using Prismedia.Infrastructure.Entities;

namespace Prismedia.Api;

internal static class TvHoldRepairCommand {
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    internal static async Task<int> RunAsync(string[] args) {
        if (args is not [("place" or "close")] and not [("place" or "close"), _]) {
            Console.Error.WriteLine("Usage: repair-tv-hold place|close [CONFIRMATION]. Supply the reviewed JSON manifest on stdin.");
            return 2;
        }
        var connection = Environment.GetEnvironmentVariable("DATABASE_URL")
            ?? Environment.GetEnvironmentVariable("ConnectionStrings__Prismedia");
        if (string.IsNullOrWhiteSpace(connection)) {
            Console.Error.WriteLine("Prismedia's database connection is unavailable.");
            return 2;
        }
        try {
            return await TvCatalogRepairSession.RunAsync(connection, async repair => {
                var input = await Console.In.ReadToEndAsync();
                var confirmation = args.Length == 2 ? args[1] : null;
                if (args[0] == "place" && JsonSerializer.Deserialize<TvCatalogRepairOperations.PlacementRequest>(input, Json) is { } placement) {
                    var result = await repair.PlaceReviewedSeasonAsync(placement, confirmation, CancellationToken.None);
                    Console.WriteLine(JsonSerializer.Serialize(result, Json));
                    return result.Blocker is null ? 0 : 1;
                }
                if (args[0] == "close" && JsonSerializer.Deserialize<TvCatalogRepairOperations.ReviewRequest>(input, Json) is { } review) {
                    var result = await repair.ResolveReviewAsync(review, confirmation, CancellationToken.None);
                    Console.WriteLine(JsonSerializer.Serialize(result, Json));
                    return result.Blocker is null ? 0 : 1;
                }
                Console.Error.WriteLine("The reviewed JSON manifest is missing.");
                return 2;
            });
        } catch (JsonException) {
            Console.Error.WriteLine("The reviewed JSON manifest is invalid.");
            return 2;
        } catch (TvCatalogBusyException) {
            Console.Error.WriteLine("The queue or catalog is busy. Preview again in a quiet window.");
            return 1;
        } catch (EntityConcurrencyConflictException) {
            Console.Error.WriteLine("The catalog changed during the repair. Preview again.");
            return 1;
        }
    }
}
