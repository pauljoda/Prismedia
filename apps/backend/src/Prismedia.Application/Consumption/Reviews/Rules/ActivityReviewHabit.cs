using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>One habit a review can name: the share it rests on, where it starts to count and the most it can be.</summary>
public sealed class ActivityReviewHabit {
    #region Static Variables

    private const int LeastTitlesForDevotion = 5;
    private const int LeastTitlesForExploring = 15;
    private const int LeastPartsForFinishing = 10;
    private const int LeastDaysForRegularity = 21;
    private const int LeastDaysForWeekends = 14;

    /// <summary>Habits measured against each other by how far each is past its own threshold.</summary>
    public static IReadOnlyList<ActivityReviewHabit> All { get; } = [
        new(ActivityReviewArchetype.NightOwl, .4, facts => facts.NightShare),
        new(ActivityReviewArchetype.EarlyBird, .3, facts => facts.MorningShare),
        // Two days in seven are 29% of any week.
        new(ActivityReviewArchetype.Weekender, .5, facts => facts.Period.TotalDays < LeastDaysForWeekends ? 0 : facts.WeekendShare),
        new(ActivityReviewArchetype.Devotee, .4, DevotedShare) { IsAboutLeader = true },
        new(ActivityReviewArchetype.Explorer, .8, NewShare),
        new(ActivityReviewArchetype.Finisher, .85, FinishedShare),
        new(ActivityReviewArchetype.Regular, .75, RegularShare),
        // The smallest of three shares can never pass a third.
        new(ActivityReviewArchetype.AllRounder, .15, SmallestPastime) { Most = 1d / 3 }
    ];

    private static readonly IReadOnlyDictionary<ConsumptionActivityKind, ActivityReviewArchetype> Pastimes = new Dictionary<ConsumptionActivityKind, ActivityReviewArchetype> {
        [ConsumptionActivityKind.Viewing] = ActivityReviewArchetype.Watcher,
        [ConsumptionActivityKind.Listening] = ActivityReviewArchetype.Listener,
        [ConsumptionActivityKind.Reading] = ActivityReviewArchetype.Reader
    };

    #endregion

    #region Variables

    private readonly ActivityReviewArchetype _archetype;
    private readonly double _least;
    private readonly Func<ActivityReviewFacts, double> _share;

    private double Most { get; init; } = 1;

    private bool IsAboutLeader { get; init; }

    #endregion

    #region Constructors

    private ActivityReviewHabit(ActivityReviewArchetype archetype, double least, Func<ActivityReviewFacts, double> share) {
        _archetype = archetype;
        _least = least;
        _share = share;
    }

    #endregion

    #region Actions - Measuring

    /// <summary>The habit in one period, and how far past its threshold it is. Negative means it does not apply.</summary>
    public (double Strength, ActivityReviewArchetypeCard Card) Measure(ActivityReviewFacts facts) {
        var share = _share(facts);
        return ((share - _least) / (Most - _least), new ActivityReviewArchetypeCard(_archetype, share, IsAboutLeader ? facts.Ledger.Titles[0].Entity.Id : null));
    }

    /// <summary>What most of the time went to, for a period in which no habit stands out.</summary>
    public static ActivityReviewArchetypeCard? MainPastime(ActivityReviewFacts facts) {
        var total = facts.Ledger.Everything.Total;
        if (facts.Measure != ActivityReviewMeasure.Time) return null;
        var main = Pastimes.Keys.MaxBy(total.SecondsOf);
        return new ActivityReviewArchetypeCard(Pastimes[main], total.SecondsOf(main) / total.Seconds, null);
    }

    #endregion

    #region Actions - Shares

    private static double DevotedShare(ActivityReviewFacts facts) =>
        facts.Ledger.Titles.Count < LeastTitlesForDevotion ? 0 : facts.Ledger.Titles[0].Amount(facts.Measure) / facts.Ledger.Amount;

    private static double NewShare(ActivityReviewFacts facts) =>
        facts.Ledger.Titles.Count < LeastTitlesForExploring || facts.NewTitles is not { } found ? 0 : (double)found.Count / facts.Ledger.Titles.Count;

    private static double FinishedShare(ActivityReviewFacts facts) {
        var started = facts.Ledger.Parts
            .Where(part => ActivityReviewLedger.Policy(part.Entity).CountsFinishes && part.Amount(ActivityReviewMeasure.Opened) > 0)
            .ToArray();
        return started.Length < LeastPartsForFinishing ? 0 : (double)started.Count(part => part.FinishedDays > 0) / started.Length;
    }

    private static double RegularShare(ActivityReviewFacts facts) =>
        facts.Period.TotalDays < LeastDaysForRegularity ? 0 : (double)facts.Ledger.ActiveDays.Count / facts.Period.TotalDays;

    private static double SmallestPastime(ActivityReviewFacts facts) =>
        facts.Measure != ActivityReviewMeasure.Time ? 0 : Pastimes.Keys.Min(facts.Ledger.Everything.Total.SecondsOf) / facts.Ledger.Amount;

    #endregion
}
