using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>A running sum of activity.</summary>
public sealed class ActivityReviewTally {
    #region Variables

    private readonly double[] _seconds = new double[Enum.GetValues<ConsumptionActivityKind>().Length];
    private readonly int[] _events = new int[Enum.GetValues<ConsumptionEventKind>().Length];

    /// <summary>Active seconds of every kind.</summary>
    public double Seconds => _seconds.Sum();

    #endregion

    #region Actions - Adding

    /// <summary>Adds active time.</summary>
    public void Add(ConsumptionActivityKind kind, double seconds) => _seconds[(int)kind] += seconds;

    /// <summary>Adds one event.</summary>
    public void Add(ConsumptionEventKind kind) => _events[(int)kind]++;

    #endregion

    #region Mutators

    /// <summary>Active seconds of one kind.</summary>
    public double SecondsOf(ConsumptionActivityKind kind) => _seconds[(int)kind];

    /// <summary>Events of one kind.</summary>
    public int CountOf(ConsumptionEventKind kind) => _events[(int)kind];

    /// <summary>The sum a measure stands for.</summary>
    public double Amount(ActivityReviewMeasure measure) =>
        measure.EventKind() is { } kind ? CountOf(kind) : Seconds;

    #endregion
}
