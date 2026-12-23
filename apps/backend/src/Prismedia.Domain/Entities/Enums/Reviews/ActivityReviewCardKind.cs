namespace Prismedia.Domain.Entities;

/// <summary>Closed set of cards an activity review can hold, in the order the story tells them.</summary>
public enum ActivityReviewCardKind {
    /// <summary>The period and the kinds of media in it.</summary>
    [Code("opening")]
    Opening,

    /// <summary>The first title opened in the period.</summary>
    [Code("first")]
    First,

    /// <summary>Everything the period adds up to.</summary>
    [Code("total")]
    Total,

    /// <summary>The period split into equal spans, each with its leading title.</summary>
    [Code("timeline")]
    Timeline,

    /// <summary>The leading title of all, offered as a guess before it is shown.</summary>
    [Code("favorite")]
    Favorite,

    /// <summary>The leading entries of one kind.</summary>
    [Code("ranking")]
    Ranking,

    /// <summary>Most parts of one title taken in on one day.</summary>
    [Code("marathon")]
    Marathon,

    /// <summary>Most plays of one song on one day.</summary>
    [Code("on-repeat")]
    OnRepeat,

    /// <summary>People seen in the most titles.</summary>
    [Code("people")]
    People,

    /// <summary>Tags carried by the most titles.</summary>
    [Code("tags")]
    Tags,

    /// <summary>Everything finished.</summary>
    [Code("finished")]
    Finished,

    /// <summary>Titles finished on more than one day.</summary>
    [Code("revisited")]
    Revisited,

    /// <summary>The longest run of active days.</summary>
    [Code("streak")]
    Streak,

    /// <summary>The day with the most activity.</summary>
    [Code("busiest-day")]
    BusiestDay,

    /// <summary>Hours and weekdays things were started.</summary>
    [Code("rhythm")]
    Rhythm,

    /// <summary>Titles never opened before the period.</summary>
    [Code("discoveries")]
    Discoveries,

    /// <summary>This period against the one before it.</summary>
    [Code("comparison")]
    Comparison,

    /// <summary>The habit that stands out most.</summary>
    [Code("archetype")]
    Archetype,

    /// <summary>The closing picture that can be saved.</summary>
    [Code("summary")]
    Summary
}
