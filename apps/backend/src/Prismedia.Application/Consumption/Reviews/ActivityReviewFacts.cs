using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Everything the cards of one review may draw on.</summary>
public sealed record ActivityReviewFacts {
    #region Static Variables

    private const int NightStarts = 22;
    private const int NightEnds = 4;
    private const int MorningStarts = 5;
    private const int MorningEnds = 9;

    #endregion

    #region Variables

    private readonly Lazy<IReadOnlyList<(DateOnly First, DateOnly Last)>> _runs;
    private readonly Lazy<IReadOnlyDictionary<int, IReadOnlySet<DateOnly>>> _hours;

    /// <summary>The period reviewed.</summary>
    public ActivityReviewPeriod Period { get; }

    /// <summary>Its activity, credited.</summary>
    public ActivityReviewLedger Ledger { get; }

    /// <summary>The viewer's calendar.</summary>
    public ViewerCalendar Calendar { get; }

    /// <summary>What the review was narrowed to.</summary>
    public ActivityReviewFilter Filter { get; }

    /// <summary>When recording began.</summary>
    public required ActivityReviewBeginning Beginning { get; init; }

    /// <summary>Entities with activity before the period.</summary>
    public required IReadOnlySet<Guid> KnownBefore { get; init; }

    /// <summary>Amount of the period before this one.</summary>
    public required double PreviousAmount { get; init; }

    /// <summary>People seen on screen.</summary>
    public required ActivityReviewLinks Cast { get; init; }

    /// <summary>Tags on what was opened.</summary>
    public required ActivityReviewLinks Tags { get; init; }

    /// <summary>Shorthand for what amounts count.</summary>
    public ActivityReviewMeasure Measure => Ledger.Measure;

    /// <summary>The longest run of active days, the most recent of equals, or null without activity.</summary>
    public (DateOnly First, DateOnly Last)? LongestRun => _runs.Value.Count == 0
        ? null
        : _runs.Value.OrderByDescending(run => run.Last.DayNumber - run.First.DayNumber).ThenByDescending(run => run.Last).First();

    /// <summary>Length of the longest run in days.</summary>
    public int LongestRunLength => LongestRun is { } run ? run.Last.DayNumber - run.First.DayNumber + 1 : 0;

    /// <summary>For each local hour, the days something was opened in it. Days, so one binge cannot decide a habit.</summary>
    public IReadOnlyDictionary<int, IReadOnlySet<DateOnly>> DaysByHour => _hours.Value;

    /// <summary>Days with anything opened.</summary>
    public int OpenedDays => Ledger.Everything.DaysOf(ActivityReviewMeasure.Opened);

    /// <summary>Share of opened days with something opened late at night.</summary>
    public double NightShare => HourShare(hour => hour is >= NightStarts or < NightEnds);

    /// <summary>Share of opened days with something opened early in the morning.</summary>
    public double MorningShare => HourShare(hour => hour is >= MorningStarts and < MorningEnds);

    /// <summary>Share of the amount that fell on a Saturday or Sunday.</summary>
    public double WeekendShare => Ledger.Amount == 0
        ? 0
        : Ledger.ActiveDays.Where(day => day.Day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday).Sum(day => day.Amount) / Ledger.Amount;

    /// <summary>
    /// Titles never opened before the period, or null when recording began too recently to tell. Without a
    /// month of earlier history nearly everything would look new.
    /// </summary>
    public IReadOnlyList<ActivityReviewSubject>? NewTitles =>
        Beginning.FirstDay is { } first && first <= Period.FirstDay.AddDays(-30)
            ? Ledger.Titles.Where(title => !KnownBefore.Contains(title.Entity.Id)).ToArray()
            : null;

    #endregion

    #region Constructors

    /// <summary>Gathers the facts of one period.</summary>
    public ActivityReviewFacts(ActivityReviewPeriod period, ActivityReviewLedger ledger, ViewerCalendar calendar, ActivityReviewFilter filter) {
        Period = period;
        Ledger = ledger;
        Calendar = calendar;
        Filter = filter;
        _runs = new(FindRuns);
        _hours = new(() => Ledger.Events
            .Where(row => row.Kind == ConsumptionEventKind.Accessed)
            .Select(row => Calendar.Local(row.At))
            .GroupBy(at => at.Hour)
            .ToDictionary(hour => hour.Key, hour => (IReadOnlySet<DateOnly>)hour.Select(at => DateOnly.FromDateTime(at.DateTime)).ToHashSet()));
    }

    #endregion

    #region Actions - Reading

    /// <summary>An entity any card may name, wherever it came from.</summary>
    public ActivityReviewEntity? Find(Guid id) =>
        Ledger.Find(id) ?? Cast.Targets.GetValueOrDefault(id) ?? Tags.Targets.GetValueOrDefault(id);

    /// <summary>What a kind is ranked by: its own preference, unless the review was narrowed to one kind of event.</summary>
    public ActivityReviewMeasure RankingMeasure(EntityKind kind) =>
        Filter.EventKind is null ? EntityKindRegistry.Describe(kind).Review.RankedBy ?? Measure : Measure;

    private double HourShare(Func<int, bool> within) => OpenedDays == 0
        ? 0
        : (double)DaysByHour.Where(hour => within(hour.Key)).SelectMany(hour => hour.Value).Distinct().Count() / OpenedDays;

    private IReadOnlyList<(DateOnly, DateOnly)> FindRuns() {
        var runs = new List<(DateOnly First, DateOnly Last)>();
        foreach (var (day, _) in Ledger.ActiveDays) {
            if (runs.Count > 0 && runs[^1].Last.AddDays(1) == day) runs[^1] = (runs[^1].First, day);
            else runs.Add((day, day));
        }
        return runs;
    }

    #endregion
}
