namespace MediTrack.Web.Infrastructure;

/// <summary>
/// Converts between UTC (how every time is stored) and the clinic's local time (how it is shown and entered).
/// Default: Asia/Dhaka (UTC+6, no daylight saving).
/// </summary>
public class ClinicTime
{
    public TimeZoneInfo Zone { get; }

    public ClinicTime(string timeZoneId)
    {
        Zone = Find(timeZoneId);
    }

    public DateTime ToLocal(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);

    /// <summary>A value typed into a form (clinic local time) converted to UTC for storage.</summary>
    public DateTime ToUtc(DateTime local) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Zone);

    public DateTime NowLocal => ToLocal(DateTime.UtcNow);

    public string Format(DateTime utc) => ToLocal(utc).ToString("dd MMM yyyy, h:mm tt");

    public string FormatDate(DateTime utc) => ToLocal(utc).ToString("dd MMM yyyy");

    private static TimeZoneInfo Find(string id)
    {
        // IANA ids ("Asia/Dhaka") work on Linux/WSL and on Windows with ICU; fall back to the Windows id, then UTC+6.
        foreach (var candidate in new[] { id, "Asia/Dhaka", "Bangladesh Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(candidate);
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                // try the next id
            }
        }

        return TimeZoneInfo.CreateCustomTimeZone("UTC+06", TimeSpan.FromHours(6), "UTC+06:00", "UTC+06:00");
    }
}
