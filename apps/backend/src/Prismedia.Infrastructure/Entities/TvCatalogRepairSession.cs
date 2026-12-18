using Microsoft.EntityFrameworkCore;
using Npgsql;
using Prismedia.Application.Entities;
using Prismedia.Infrastructure.Database;
using Prismedia.Infrastructure.Persistence;

namespace Prismedia.Infrastructure.Entities;

/// <summary>Provides an isolated, short-lived catalog repair without starting the API or worker.</summary>
public static class TvCatalogRepairSession {
    /// <summary>
    /// Runs one preview or confirmation under the usual lifecycle lease. Maps transient persistence
    /// failures to application conflicts so callers can ask for another preview without retrying a write.
    /// </summary>
    public static async Task<T> RunAsync<T>(string connection, Func<TvCatalogRepairOperations, Task<T>> operation) {
        var options = new DbContextOptionsBuilder<PrismediaDbContext>()
            .UseNpgsql(PostgresConnectionString.Normalize(connection)).Options;
        await using var db = new PrismediaDbContext(options);
        var lease = new EfEntityLifecycleMutationLease(db, new EfEntityHierarchyReader(db));
        try {
            return await operation(new TvCatalogRepair(db, lease));
        } catch (PostgresException exception) when (exception.SqlState is PostgresErrorCodes.LockNotAvailable
                   or PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected) {
            throw new TvCatalogBusyException(exception);
        } catch (DbUpdateConcurrencyException exception) {
            throw new EntityConcurrencyConflictException("The catalog changed during the repair.", exception);
        }
    }
}
