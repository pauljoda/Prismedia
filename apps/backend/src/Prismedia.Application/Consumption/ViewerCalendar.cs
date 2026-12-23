namespace Prismedia.Application.Consumption;

/// <summary>
/// The calendar on the viewer's wall. Instants become local days and hours in the viewer's own time zone,
/// so a year keeps its true edges and both sides of a daylight-saving change read correctly.
/// </summary>
public sealed class ViewerCalendar {
    #region Static Variables

    private const int MaxOffsetMinutes = 14 * 60;
    private const int MaxZoneIdLength = 64;

    #endregion

    #region Variables

    private readonly TimeZoneInfo _zone;

    #endregion

    #region Constructors

    private ViewerCalendar(TimeZoneInfo zone) => _zone = zone;

    #endregion

    #region Actions - Creation

    /// <summary>
    /// Reads the viewer's IANA time zone. A zone this machine does not know falls back to the fixed offset,
    /// which is right today and only drifts across a daylight-saving change.
    /// </summary>
    public static ViewerCalendar For(string? timeZoneId, int utcOffsetMinutes = 0) {
        var id = timeZoneId?.Trim();
        if (id is { Length: > 0 and <= MaxZoneIdLength } && id.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '/' or '_' or '-' or '+')
            && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone)) {
            return new ViewerCalendar(zone);
        }

        var offset = TimeSpan.FromMinutes(Math.Clamp(utcOffsetMinutes, -MaxOffsetMinutes, MaxOffsetMinutes));
        return new ViewerCalendar(TimeZoneInfo.CreateCustomTimeZone("viewer", offset, null, null));
    }

    #endregion

    #region Actions - Conversion

    /// <summary>The instant as the viewer's clock showed it.</summary>
    public DateTimeOffset Local(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, _zone);

    /// <summary>The calendar day the viewer was living when the instant passed.</summary>
    public DateOnly Day(DateTimeOffset instant) => DateOnly.FromDateTime(Local(instant).DateTime);

    /// <summary>The first instant of a local day in UTC, including days whose midnight is skipped or repeated.</summary>
    public DateTimeOffset StartOf(DateOnly day) {
        var local = day.ToDateTime(TimeOnly.MinValue);
        while (_zone.IsInvalidTime(local)) local = local.AddMinutes(15);
        var offset = _zone.IsAmbiguousTime(local) ? _zone.GetAmbiguousTimeOffsets(local).Max() : _zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    #endregion
}
