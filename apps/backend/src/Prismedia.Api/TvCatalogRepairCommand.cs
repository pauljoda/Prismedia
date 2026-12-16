using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Prismedia.Infrastructure.Database;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence;

namespace Prismedia.Api;

internal static class TvCatalogRepairCommand {
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    internal static async Task<int> RunAsync(string[] args) {
        if (args is not ["preview", _] and not ["apply", _, _]
            || !Guid.TryParse(args[1], out var seriesId)) {
            return Usage();
        }
        // stdin keeps library identifiers and the confirmation out of process arguments.
        var input = (await Console.In.ReadToEndAsync()).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        TvCatalogRepair.ProbeRequest? probe = null;
        if (input is ["probe", var probeFileId, var probeHash] && Guid.TryParse(probeFileId, out var probeId)
            && IsSha256(probeHash)) probe = new(seriesId, probeId, probeHash);
        var seasonId = Guid.Empty;
        if (probe is null && (input.Length is not (1 or 2 or 3 or 6) || !Guid.TryParse(input[0], out seasonId))) return Usage();
        Guid? duplicate = null;
        if (probe is null && input.Length >= 2) {
            if (!Guid.TryParse(input[1], out var duplicateId)) return Usage();
            duplicate = duplicateId;
        }
        var keepReview = input.Length == 3 && input[2] == "keep-review";
        if (probe is null && input.Length == 3 && !keepReview) return Usage();
        TvCatalogRepair.SourceMove? sourceMove = null;
        if (input.Length == 6) {
            if (!Guid.TryParse(input[2], out var fileId) || !Guid.TryParse(input[3], out var fromId)
                || !Guid.TryParse(input[4], out var toId) || !IsSha256(input[5])) return Usage();
            sourceMove = new(fileId, fromId, toId, input[5]);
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
        var lease = new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db));
        try {
            var repair = new TvCatalogRepair(db, lease);
            var confirmation = args.Length == 3 ? args[2] : null;
            if (probe is not null) {
                var probeResult = await repair.ReconcileProbeAsync(probe, confirmation, CancellationToken.None);
                Console.WriteLine(JsonSerializer.Serialize(probeResult, Json));
                return probeResult.Blocker is null ? 0 : 1;
            }
            var result = await repair.RunAsync(new(seriesId, seasonId, duplicate, sourceMove, keepReview),
                confirmation, CancellationToken.None);
            Console.WriteLine(JsonSerializer.Serialize(result, Json));
            return result.Blocker is null ? 0 : 1;
        } catch (PostgresException exception) when (exception.SqlState is PostgresErrorCodes.LockNotAvailable
                   or PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected) {
            Console.Error.WriteLine("The queue or catalog is busy. Preview the repair again in a quiet window.");
            return 1;
        } catch (DbUpdateConcurrencyException) {
            Console.Error.WriteLine("The catalog changed during the repair. Preview the repair again.");
            return 1;
        }
    }

    private static bool IsSha256(string value) => value.Length == 64 && value.All(Uri.IsHexDigit);

    private static int Usage() {
        Console.Error.WriteLine("Usage: repair-tv-catalog preview SERIES_ID | repair-tv-catalog apply SERIES_ID CONFIRMATION");
        Console.Error.WriteLine("Supply RETAINED_SEASON_ID and optional DUPLICATE_SEASON_ID on stdin.");
        Console.Error.WriteLine("After a duplicate, optionally supply keep-review or FILE_ID OLD_EPISODE_ID NEW_EPISODE_ID SHA256.");
        Console.Error.WriteLine("To reconcile a redundant technical probe after a rename, supply probe FILE_ID SHA256.");
        return 2;
    }
}
