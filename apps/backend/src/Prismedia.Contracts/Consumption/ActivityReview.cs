using System.Text.Json.Serialization;
using Prismedia.Domain.Entities;

namespace Prismedia.Contracts.Consumption;

/// <summary>One person's activity over a period, told as an ordered list of cards.</summary>
/// <param name="Year">Calendar year reviewed, or null for any other period.</param>
/// <param name="FirstDay">First local calendar day covered.</param>
/// <param name="LastDay">Last local calendar day covered. Never later than today.</param>
/// <param name="TotalDays">Calendar days from the first to the last, inclusive.</param>
/// <param name="Measure">What the amounts count unless a card names its own measure.</param>
/// <param name="Kind">Entity kind the review was narrowed to.</param>
/// <param name="EventKind">Consumption event kind the review was narrowed to.</param>
/// <param name="Cards">Cards with enough behind them, in story order. Empty when nothing was recorded.</param>
/// <param name="Titles">Every title, song, creator, person and tag the cards refer to by id.</param>
public sealed record ActivityReviewResponse(
    int? Year,
    DateOnly FirstDay,
    DateOnly LastDay,
    int TotalDays,
    ActivityReviewMeasure Measure,
    EntityKind? Kind,
    ConsumptionEventKind? EventKind,
    IReadOnlyList<ActivityReviewCard> Cards,
    IReadOnlyList<ActivityReviewTitle> Titles);

/// <summary>Something a review names.</summary>
/// <param name="Creator">Artist or author, when the library knows one.</param>
/// <param name="CoverUrl">Cover asset path, borrowed from a parent when the title has none of its own.</param>
public sealed record ActivityReviewTitle(Guid Id, EntityKind Kind, string Title, string? Creator, string? CoverUrl);

/// <summary>Calendar years that can be reviewed.</summary>
/// <param name="Promoted">Year to put first right now, or null outside November, December and January.</param>
/// <param name="Earlier">Earlier years with activity, newest first, without the promoted one.</param>
public sealed record ActivityReviewYearsResponse(int? Promoted, IReadOnlyList<int> Earlier);

/// <summary>One card of a review. The <c>kind</c> discriminator is an <see cref="ActivityReviewCardKind"/> code.</summary>
public abstract record ActivityReviewCard {
    /// <summary>Ids of everything the card names, so the review can carry their names and covers once.</summary>
    [JsonIgnore]
    public virtual IEnumerable<Guid> TitleReferences => [];
}

/// <summary>One entry of a ranked card.</summary>
/// <param name="Amount">Seconds or a count, as the card's measure says.</param>
/// <param name="ActiveDays">Distinct local days with activity on it.</param>
public sealed record ActivityReviewEntry(Guid TitleId, double Amount, int ActiveDays);

/// <summary>The period and the kinds in it.</summary>
/// <param name="Kinds">Kinds of title, most active first.</param>
/// <param name="TitleCount">Distinct titles.</param>
[ActivityReviewCardKind(ActivityReviewCardKind.Opening)]
public sealed record ActivityReviewOpeningCard(IReadOnlyList<EntityKind> Kinds, int TitleCount) : ActivityReviewCard;

/// <summary>The first title of the period.</summary>
/// <param name="At">When it was opened, in the viewer's local time.</param>
/// <param name="Part">Episode, chapter or song that was opened, when it was one part of the title.</param>
[ActivityReviewCardKind(ActivityReviewCardKind.First)]
public sealed record ActivityReviewFirstCard(Guid TitleId, DateTimeOffset At, string? Part) : ActivityReviewCard {
    /// <inheritdoc />
    [JsonIgnore]
    public override IEnumerable<Guid> TitleReferences => [TitleId];
}

/// <summary>Everything the period adds up to.</summary>
[ActivityReviewCardKind(ActivityReviewCardKind.Total)]
public sealed record ActivityReviewTotalCard(
    double ActiveSeconds,
    double ViewingSeconds,
    double ListeningSeconds,
    double ReadingSeconds,
    int OpenedCount,
    int CompletedCount,
    int SkippedCount,
    int TitleCount,
    int ActiveDays) : ActivityReviewCard;

/// <summary>One step of the timeline.</summary>
/// <param name="TitleId">Leading title of the step, when it had activity.</param>
public sealed record ActivityReviewStep(DateOnly FirstDay, DateOnly LastDay, double Amount, Guid? TitleId);

/// <summary>The period in equal steps.</summary>
/// <param name="PeakIndex">Index of the step with the most activity.</param>
[ActivityReviewCardKind(ActivityReviewCardKind.Timeline)]
public sealed record ActivityReviewTimelineCard(
    ActivityReviewSpan Span,
    IReadOnlyList<ActivityReviewStep> Steps,
    int PeakIndex) : ActivityReviewCard {
    /// <inheritdoc />
    [JsonIgnore]
    public override IEnumerable<Guid> TitleReferences => Steps.Select(step => step.TitleId).OfType<Guid>();
}

/// <summary>The leading title of all.</summary>
/// <param name="Share">Its share of everything measured, 0 through 1.</param>
/// <param name="FinishedDays">Distinct days on which it, or any part of it, was finished.</param>
/// <param name="Choices">Titles to guess between, including the answer. Empty when there are too few.</param>
[ActivityReviewCardKind(ActivityReviewCardKind.Favorite)]
public sealed record ActivityReviewFavoriteCard(
    ActivityReviewEntry Entry,
    double Share,
    int FinishedDays,
    IReadOnlyList<Guid> Choices) : ActivityReviewCard {
    /// <inheritdoc />
    [JsonIgnore]
    public override IEnumerable<Guid> TitleReferences => Choices.Prepend(Entry.TitleId);
}

/// <summary>The leading entries of one kind.</summary>
/// <param name="EntityKind">Kind being ranked.</param>
/// <param name="Measure">What the amounts count.</param>
/// <param name="Count">Distinct entries of the kind in the period.</param>
[ActivityReviewCardKind(ActivityReviewCardKind.Ranking)]
public sealed record ActivityReviewRankingCard(
    EntityKind EntityKind,
    ActivityReviewMeasure Measure,
    IReadOnlyList<ActivityReviewEntry> Entries,
    int Count) : ActivityReviewCard {
    /// <inheritdoc />
    [JsonIgnore]
    public override IEnumerable<Guid> TitleReferences => Entries.Select(entry => entry.TitleId);
}

/// <summary>The most parts of one title taken in on one day.</summary>
/// <param name="PartKind">Kind of the parts, such as episodes.</param>
[ActivityReviewCardKind(ActivityReviewCardKind.Marathon)]
public sealed record ActivityReviewMarathonCard(
    Guid TitleId,
    EntityKind PartKind,
    DateOnly Day,
    int PartCount,
    double ActiveSeconds) : ActivityReviewCard {
    /// <inheritdoc />
    [JsonIgnore]
    public override IEnumerable<Guid> TitleReferences => [TitleId];
}

/// <summary>The most plays of one song on one day.</summary>
/// <param name="TotalPlayCount">Plays of the song over the whole period.</param>
[ActivityReviewCardKind(ActivityReviewCardKind.OnRepeat)]
public sealed record ActivityReviewOnRepeatCard(
    Guid TitleId,
    DateOnly Day,
    int PlayCount,
    int TotalPlayCount) : ActivityReviewCard {
    /// <inheritdoc />
    [JsonIgnore]
    public override IEnumerable<Guid> TitleReferences => [TitleId];
}

/// <summary>Someone or something shared by several titles.</summary>
/// <param name="TitleId">The person or tag.</param>
/// <param name="TitleCount">Distinct titles that share it.</param>
/// <param name="TitleIds">The most active of those titles.</param>
public sealed record ActivityReviewConnection(Guid TitleId, int TitleCount, IReadOnlyList<Guid> TitleIds);

/// <summary>People seen in the most titles.</summary>
[ActivityReviewCardKind(ActivityReviewCardKind.People)]
public sealed record ActivityReviewPeopleCard(IReadOnlyList<ActivityReviewConnection> People) : ActivityReviewCard {
    /// <inheritdoc />
    [JsonIgnore]
    public override IEnumerable<Guid> TitleReferences => People.SelectMany(person => person.TitleIds.Prepend(person.TitleId));
}

/// <summary>Tags carried by the most titles.</summary>
[ActivityReviewCardKind(ActivityReviewCardKind.Tags)]
public sealed record ActivityReviewTagsCard(IReadOnlyList<ActivityReviewConnection> Tags) : ActivityReviewCard {
    /// <inheritdoc />
    [JsonIgnore]
    public override IEnumerable<Guid> TitleReferences => Tags.SelectMany(tag => tag.TitleIds.Prepend(tag.TitleId));
}

/// <summary>How many of one kind were finished.</summary>
public sealed record ActivityReviewFinishedKind(EntityKind Kind, int Count);

/// <summary>Everything finished.</summary>
/// <param name="Count">Distinct items finished.</param>
/// <param name="TitleIds">Titles they belong to, most recently finished first, up to a wall's worth.</param>
[ActivityReviewCardKind(ActivityReviewCardKind.Finished)]
public sealed record ActivityReviewFinishedCard(
    int Count,
    IReadOnlyList<ActivityReviewFinishedKind> Kinds,
    IReadOnlyList<Guid> TitleIds) : ActivityReviewCard {
    /// <inheritdoc />
    [JsonIgnore]
    public override IEnumerable<Guid> TitleReferences => TitleIds;
}

/// <summary>One title finished more than once.</summary>
/// <param name="FinishedDays">Distinct days it was finished on.</param>
public sealed record ActivityReviewRevisit(Guid TitleId, int FinishedDays);

/// <summary>Titles finished on more than one day.</summary>
[ActivityReviewCardKind(ActivityReviewCardKind.Revisited)]
public sealed record ActivityReviewRevisitedCard(IReadOnlyList<ActivityReviewRevisit> Entries) : ActivityReviewCard {
    /// <inheritdoc />
    [JsonIgnore]
    public override IEnumerable<Guid> TitleReferences => Entries.Select(entry => entry.TitleId);
}

/// <summary>Activity on one calendar day.</summary>
public sealed record ActivityReviewDay(DateOnly Day, double Amount);

/// <summary>The longest run of active days.</summary>
/// <param name="ActiveDays">Active days in the whole period.</param>
/// <param name="Days">Every active day of the period, in order.</param>
[ActivityReviewCardKind(ActivityReviewCardKind.Streak)]
public sealed record ActivityReviewStreakCard(
    DateOnly FirstDay,
    DateOnly LastDay,
    int Length,
    int ActiveDays,
    IReadOnlyList<ActivityReviewDay> Days) : ActivityReviewCard;

/// <summary>The day with the most activity.</summary>
/// <param name="TypicalAmount">Median amount of an active day.</param>
/// <param name="TitleIds">Leading titles of the day.</param>
[ActivityReviewCardKind(ActivityReviewCardKind.BusiestDay)]
public sealed record ActivityReviewBusiestDayCard(
    DateOnly Day,
    double Amount,
    double TypicalAmount,
    int TitleCount,
    IReadOnlyList<Guid> TitleIds) : ActivityReviewCard {
    /// <inheritdoc />
    [JsonIgnore]
    public override IEnumerable<Guid> TitleReferences => TitleIds;
}

/// <summary>When things were started.</summary>
/// <param name="Hours">For each local hour, the number of days something was started in it.</param>
/// <param name="PeakHour">Hour with the most days.</param>
/// <param name="Weekdays">Amount per weekday, Sunday first.</param>
/// <param name="PeakWeekday">Weekday with the highest amount, 0 for Sunday.</param>
[ActivityReviewCardKind(ActivityReviewCardKind.Rhythm)]
public sealed record ActivityReviewRhythmCard(
    IReadOnlyList<int> Hours,
    int PeakHour,
    IReadOnlyList<double> Weekdays,
    int PeakWeekday) : ActivityReviewCard;

/// <summary>Titles never opened before the period.</summary>
/// <param name="NewCount">Titles new in the period.</param>
/// <param name="TitleCount">All titles in the period.</param>
/// <param name="TitleIds">The most active new titles.</param>
[ActivityReviewCardKind(ActivityReviewCardKind.Discoveries)]
public sealed record ActivityReviewDiscoveriesCard(
    int NewCount,
    int TitleCount,
    IReadOnlyList<Guid> TitleIds) : ActivityReviewCard {
    /// <inheritdoc />
    [JsonIgnore]
    public override IEnumerable<Guid> TitleReferences => TitleIds;
}

/// <summary>This period against the equally long one before it.</summary>
/// <param name="PreviousFirstDay">First day of the earlier period.</param>
/// <param name="PreviousLastDay">Last day of the earlier period.</param>
[ActivityReviewCardKind(ActivityReviewCardKind.Comparison)]
public sealed record ActivityReviewComparisonCard(
    DateOnly PreviousFirstDay,
    DateOnly PreviousLastDay,
    double Amount,
    double PreviousAmount) : ActivityReviewCard;

/// <summary>The habit that stands out most.</summary>
/// <param name="Share">Measured share the habit rests on, 0 through 1.</param>
/// <param name="TitleId">Title the habit is about, when it is about one.</param>
[ActivityReviewCardKind(ActivityReviewCardKind.Archetype)]
public sealed record ActivityReviewArchetypeCard(
    ActivityReviewArchetype Archetype,
    double Share,
    Guid? TitleId) : ActivityReviewCard {
    /// <inheritdoc />
    [JsonIgnore]
    public override IEnumerable<Guid> TitleReferences => TitleId is { } id ? [id] : [];
}

/// <summary>The closing picture.</summary>
/// <param name="LongestStreak">Longest run of active days.</param>
/// <param name="Leaders">Leading entry of each kind, most active kind first.</param>
[ActivityReviewCardKind(ActivityReviewCardKind.Summary)]
public sealed record ActivityReviewSummaryCard(
    double Amount,
    int TitleCount,
    int ActiveDays,
    int LongestStreak,
    IReadOnlyList<Guid> Leaders,
    ActivityReviewArchetype? Archetype) : ActivityReviewCard {
    /// <inheritdoc />
    [JsonIgnore]
    public override IEnumerable<Guid> TitleReferences => Leaders;
}
