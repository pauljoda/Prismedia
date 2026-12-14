using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Places;
using Prismedia.Domain.Media;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Places;

/// <summary>Stores the names people gave to towns, for everyone who uses the server.</summary>
public sealed class EfTownNameStore(PrismediaDbContext db) : ITownNameStore {
    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<PlaceName, string>> ListAsync(CancellationToken cancellationToken) =>
        (await db.TownNames.AsNoTracking().ToArrayAsync(cancellationToken)).ToDictionary(TownOf, row => row.Name);

    /// <inheritdoc />
    public async Task SaveAsync(IReadOnlyDictionary<PlaceName, string?> names, CancellationToken cancellationToken) {
        var rows = (await db.TownNames.ToArrayAsync(cancellationToken)).ToDictionary(TownOf);
        foreach (var (town, name) in names) {
            var row = rows.GetValueOrDefault(town);
            if (name is null) {
                if (row is not null) db.TownNames.Remove(row);
            } else if (row is not null) {
                row.Name = name;
            } else {
                db.TownNames.Add(new TownNameRow {
                    Country = town.Country, Region = town.Region ?? string.Empty, Town = town.Town!, Name = name
                });
            }
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    private static PlaceName TownOf(TownNameRow row) => new(row.Town, row.Region.Length == 0 ? null : row.Region, row.Country);
}
