namespace SmartDesk.Domain.Rules;

// Notification preferences and the morning summary (ADR-0072).
public static class NotificationRules
{
    // When the morning summary goes, on the office's clock, unless MorningSummary:At says otherwise.
    public static readonly TimeOnly DefaultSummaryAt = new(8, 30);

    // MorningSummary:At is a morning's time: from 05:00 to 12:00.
    public static readonly TimeOnly EarliestSummaryAt = new(5, 0);
    public static readonly TimeOnly LatestSummaryAt = new(12, 0);

    // A server that was down at that time still sends it up to this long after. Any later, the
    // morning is half gone, and that day has none.
    public static readonly TimeSpan SummaryLateBy = TimeSpan.FromHours(3);

    // The bookings a summary names; the rest are counted.
    public const int SummaryBookings = 3;
}
