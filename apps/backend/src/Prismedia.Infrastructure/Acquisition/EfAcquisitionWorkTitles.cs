using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Acquisition;
using Prismedia.Infrastructure.Persistence;

namespace Prismedia.Infrastructure.Acquisition;

/// <summary>Reads formal titles only while their captured native provider identity still belongs to the work.</summary>
internal static class EfAcquisitionWorkTitles {
    internal static async Task<IReadOnlyList<string>> ReadAsync(PrismediaDbContext db, Guid workId,
        CancellationToken cancellationToken) {
        return await db.CurrentAlternativeTitles()
            .Where(title => title.EntityId == workId)
            .OrderBy(title => title.Title).Select(title => title.Title)
            .Take(AcquisitionWorkTitles.MaximumTitles).ToArrayAsync(cancellationToken);
    }
}
