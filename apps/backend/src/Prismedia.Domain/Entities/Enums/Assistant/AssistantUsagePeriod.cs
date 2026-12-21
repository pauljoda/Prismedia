namespace Prismedia.Domain.Entities;

/// <summary>Calendar boundaries used for the local usage report, in UTC.</summary>
public enum AssistantUsagePeriod {
    [Code("today")] Today,
    [Code("week")] Week,
    [Code("month")] Month
}
