using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Assistant proposals in PostgreSQL.</summary>
public sealed class EfAssistantProposalStore(PrismediaDbContext db, TimeProvider clock) : IAssistantProposalStore {
    /// <inheritdoc />
    public async Task AddAsync(AssistantProposal proposal, CancellationToken cancellationToken) {
        db.AssistantProposals.Add(new AssistantProposalRow {
            Id = proposal.Id,
            RunId = proposal.RunId,
            UserId = proposal.UserId,
            Action = proposal.Action,
            Status = proposal.Status,
            Summary = proposal.Summary,
            TargetsJson = JsonSerializer.Serialize(proposal.Targets, AssistantJson.Options),
            ValuesJson = JsonSerializer.Serialize(proposal.Values, AssistantJson.Options),
            Result = proposal.Result,
            CreatedAt = clock.GetUtcNow()
        });
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
    }

    /// <inheritdoc />
    public async Task<AssistantProposal?> GetAsync(Guid id, CancellationToken cancellationToken) {
        var row = await db.AssistantProposals.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        return row is null
            ? null
            : new AssistantProposal(row.Id, row.RunId, row.UserId, row.Action, row.Summary,
                JsonSerializer.Deserialize<AssistantProposalTarget[]>(row.TargetsJson, AssistantJson.Options) ?? [],
                JsonSerializer.Deserialize<AssistantProposalValues>(row.ValuesJson, AssistantJson.Options) ?? new AssistantProposalValues(),
                row.Status, row.Result,
                row.UndoJson is null ? null : JsonSerializer.Deserialize<AssistantProposalUndo>(row.UndoJson, AssistantJson.Options));
    }

    /// <inheritdoc />
    public async Task<bool> TransitionAsync(
        Guid id,
        AssistantProposalStatus from,
        AssistantProposalStatus to,
        string? result,
        CancellationToken cancellationToken,
        AssistantProposalUndo? undo = null,
        IReadOnlyList<AssistantProposalTarget>? targets = null) {
        var now = clock.GetUtcNow();
        var undoJson = undo is null ? null : JsonSerializer.Serialize(undo, AssistantJson.Options);
        var targetsJson = targets is null ? null : JsonSerializer.Serialize(targets, AssistantJson.Options);
        return await db.AssistantProposals.Where(item => item.Id == id && item.Status == from).ExecuteUpdateAsync(update => update
            .SetProperty(item => item.Status, to)
            .SetProperty(item => item.Result, result)
            .SetProperty(item => item.UndoJson, item => undoJson ?? item.UndoJson)
            .SetProperty(item => item.TargetsJson, item => targetsJson ?? item.TargetsJson)
            .SetProperty(item => item.DecidedAt, now), cancellationToken) == 1;
    }
}
