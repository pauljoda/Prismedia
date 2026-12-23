using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Gathers a period's facts, lets every rule speak in turn and names what the cards mention.</summary>
public sealed class ActivityReviewService(IActivityReviewStore store, TimeProvider clock) : IActivityReviewService {
    #region Actions - Reviews

    /// <inheritdoc />
    public Task<ActivityReviewResponse> ReviewYearAsync(int year, ViewerCalendar calendar, ActivityReviewFilter filter, CancellationToken cancellationToken) =>
        ReviewAsync(ActivityReviewPeriod.ForYear(year, calendar, clock.GetUtcNow()), calendar, filter, cancellationToken);

    /// <inheritdoc />
    public Task<ActivityReviewResponse> ReviewAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        ViewerCalendar calendar,
        ActivityReviewFilter filter,
        CancellationToken cancellationToken) =>
        ReviewAsync(ActivityReviewPeriod.Between(from, to, calendar), calendar, filter, cancellationToken);

    private async Task<ActivityReviewResponse> ReviewAsync(
        ActivityReviewPeriod period,
        ViewerCalendar calendar,
        ActivityReviewFilter filter,
        CancellationToken cancellationToken) {
        var ledger = new ActivityReviewLedger(await store.LoadHistoryAsync(period, filter, cancellationToken), filter.EventKind, calendar);
        if (ledger.ActiveDays.Count == 0) return Respond(period, ledger, filter, [], []);

        period = period.OpenedOn(ledger.ActiveDays[0].Day);
        var ids = ledger.Titles.Concat(ledger.Parts).Select(subject => subject.Entity.Id).Distinct().ToArray();
        var facts = new ActivityReviewFacts(period, ledger, calendar, filter) {
            Beginning = await store.LoadBeginningAsync(calendar, cancellationToken),
            KnownBefore = await store.LoadKnownBeforeAsync(period, cancellationToken),
            PreviousAmount = await store.LoadAmountAsync(period.Previous(calendar), filter, ledger.Measure, cancellationToken),
            Cast = await store.LoadCastAsync(ids, filter.HideNsfw, cancellationToken),
            Tags = await store.LoadTagsAsync(ids, filter.HideNsfw, cancellationToken)
        };
        var cards = ActivityReviewRule.Story.SelectMany(rule => rule.Tell(facts)).ToArray();
        return Respond(period, ledger, filter, cards, await NameAsync(cards, facts, cancellationToken));
    }

    private static ActivityReviewResponse Respond(
        ActivityReviewPeriod period,
        ActivityReviewLedger ledger,
        ActivityReviewFilter filter,
        IReadOnlyList<ActivityReviewCard> cards,
        IReadOnlyList<ActivityReviewTitle> titles) =>
        new(period.Year, period.FirstDay, period.LastDay, period.TotalDays, ledger.Measure, filter.Kind, filter.EventKind, cards, titles);

    #endregion

    #region Actions - Names

    private async Task<IReadOnlyList<ActivityReviewTitle>> NameAsync(
        IReadOnlyList<ActivityReviewCard> cards,
        ActivityReviewFacts facts,
        CancellationToken cancellationToken) {
        var entities = cards.SelectMany(card => card.TitleReferences).Distinct().Select(facts.Find).OfType<ActivityReviewEntity>().ToArray();
        var lineages = entities.ToDictionary(entity => entity.Id, entity => facts.Ledger.Lineage(entity).ToArray());
        var covers = await store.LoadCoversAsync(lineages.Values.SelectMany(lineage => lineage).Select(entity => entity.Id).Distinct().ToArray(), cancellationToken);
        return entities.Select(entity => {
            var lineage = lineages[entity.Id];
            return new ActivityReviewTitle(
                entity.Id,
                entity.Kind,
                entity.Title,
                lineage.Skip(1).FirstOrDefault(ancestor => ActivityReviewLedger.Policy(ancestor).IsCreator)?.Title,
                lineage.Select(ancestor => covers.GetValueOrDefault(ancestor.Id)).FirstOrDefault(cover => cover is not null));
        }).ToArray();
    }

    #endregion

    #region Actions - Years

    /// <inheritdoc />
    public async Task<ActivityReviewYearsResponse> GetYearsAsync(ViewerCalendar calendar, bool hideNsfw, CancellationToken cancellationToken) {
        var now = clock.GetUtcNow();
        var today = calendar.Day(now);
        if ((await store.LoadBeginningAsync(calendar, cancellationToken)).FirstDay is not { } first) return new ActivityReviewYearsResponse(null, []);

        var filter = new ActivityReviewFilter(null, null, hideNsfw);
        var active = new List<int>();
        for (var year = today.Year; year >= first.Year; year--) {
            if (await store.HasActivityAsync(ActivityReviewPeriod.ForYear(year, calendar, now), filter, cancellationToken)) active.Add(year);
        }
        int? promoted = ActivityReviewPeriod.PromotedYear(today) is { } candidate && active.Contains(candidate) ? candidate : null;
        return new ActivityReviewYearsResponse(promoted, active.Where(year => year != promoted && year < today.Year).ToArray());
    }

    #endregion
}
