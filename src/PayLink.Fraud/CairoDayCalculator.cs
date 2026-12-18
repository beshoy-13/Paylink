namespace PayLink.Fraud;

public sealed class CairoDayCalculator
{
    private readonly TimeZoneInfo _zone = Find();

    public DateTimeOffset StartOfDayUtc(DateTimeOffset nowUtc)
    {
        DateTimeOffset local = TimeZoneInfo.ConvertTime(nowUtc, _zone);
        var midnight = new DateTime(local.Year, local.Month, local.Day, 0, 0, 0, DateTimeKind.Unspecified);
        DateTime midnightUtc = TimeZoneInfo.ConvertTimeToUtc(midnight, _zone);
        return new DateTimeOffset(midnightUtc, TimeSpan.Zero);
    }

    private static TimeZoneInfo Find()
    {
        foreach (string id in new[] { "Africa/Cairo", "Egypt Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
        }
        throw new InvalidOperationException(
            "Cairo time zone not found. Install tzdata in the container image.");
    }
}