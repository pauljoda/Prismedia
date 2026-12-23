using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore.Query;
using Prismedia.Application.Files;

namespace Prismedia.Infrastructure.Persistence;

/// <summary>
/// A set of filesystem paths to find among stored ones. Database collations do not describe the host
/// filesystem, so equality is decided in memory with <see cref="FileSystemPathComparison"/>. The database
/// only narrows the rows to paths of a possible length, counted the way PostgreSQL counts characters.
/// </summary>
internal sealed class StoredPathLookup {
    #region Variables

    private readonly HashSet<string> paths;
    private readonly int[] characterCounts;

    #endregion

    #region Constructors

    /// <summary>Prepares a lookup for every path given; repeated paths count once.</summary>
    public StoredPathLookup(params IEnumerable<string> paths) {
        this.paths = paths.ToHashSet(FileSystemPathComparison.Comparer);
        characterCounts = this.paths.Select(PrismediaDbContext.CharacterCount).Distinct().ToArray();
    }

    #endregion

    #region Actions - Matching

    /// <summary>Whether a stored path is one of the requested paths on this host's filesystem.</summary>
    public bool Contains(string storedPath) => paths.Contains(storedPath);

    /// <summary>
    /// Keeps every row whose path could be a requested one. The result still holds other paths of the same
    /// length, so confirm each with <see cref="Contains"/> or the comparison the caller needs.
    /// </summary>
    /// <param name="rows">Rows to narrow in the database.</param>
    /// <param name="storedPath">The column that holds the path.</param>
    public IQueryable<TRow> Candidates<TRow>(IQueryable<TRow> rows, Expression<Func<TRow, string>> storedPath) {
        var counts = characterCounts;
        Expression<Func<string, bool>> possible = path => counts.Contains(PrismediaDbContext.CharacterCount(path));
        return rows.Where(Expression.Lambda<Func<TRow, bool>>(
            ReplacingExpressionVisitor.Replace(possible.Parameters[0], storedPath.Body, possible.Body),
            storedPath.Parameters));
    }

    #endregion
}
