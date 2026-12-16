using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Prismedia.Infrastructure.Database;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence;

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
        var options = new DbContextOptionsBuilder<PrismediaDbContext>()
            .UseNpgsql(PostgresConnectionString.Normalize(connection)).Options;
        await using var db = new PrismediaDbContext(options);
        var repair = new TvCatalogRepair(db, new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db)));
        var input = await Console.In.ReadToEndAsync();
        var confirmation = args.Length == 2 ? args[1] : null;
        try {
            if (args[0] == "place" && JsonSerializer.Deserialize<TvCatalogRepair.PlacementRequest>(input, Json) is { } placement) {
                var result = await repair.PlaceReviewedSeasonAsync(placement, confirmation, CancellationToken.None);
                Console.WriteLine(JsonSerializer.Serialize(result, Json));
                return result.Blocker is null ? 0 : 1;
            }
            if (args[0] == "close" && JsonSerializer.Deserialize<TvCatalogRepair.ReviewRequest>(input, Json) is { } review) {
                var result = await repair.ResolveReviewAsync(review, confirmation, CancellationToken.None);
                Console.WriteLine(JsonSerializer.Serialize(result, Json));
                return result.Blocker is null ? 0 : 1;
            }
        } catch (JsonException) {
            Console.Error.WriteLine("The reviewed JSON manifest is invalid.");
            return 2;
        } catch (PostgresException exception) when (exception.SqlState is PostgresErrorCodes.LockNotAvailable
                   or PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected) {
            Console.Error.WriteLine("The queue or catalog is busy. Preview again in a quiet window.");
            return 1;
        } catch (DbUpdateConcurrencyException) {
            Console.Error.WriteLine("The catalog changed during the repair. Preview again.");
            return 1;
        }
        Console.Error.WriteLine("The reviewed JSON manifest is missing.");
        return 2;
    }
}
