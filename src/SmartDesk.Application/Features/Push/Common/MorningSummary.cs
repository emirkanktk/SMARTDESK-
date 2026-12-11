namespace SmartDesk.Application.Features.Push.Common;

// What one person's morning summary says (ADR-0072), not yet in words: their bookings that day,
// earliest first, and how many more there are; how many of their team are in; how many visitors
// they expect; and, on a day the office closes early, when and why.
public sealed record MorningSummary(
    IReadOnlyList<SummaryBooking> Bookings,
    int MoreBookings,
    int TeamIn,
    int Visitors,
    TimeOnly? ClosesAt = null,
    string? ClosedFor = null);

// A booking in it, within the day: one that began the day before starts at midnight here.
public sealed record SummaryBooking(string ResourceName, DateTime Start, DateTime End);
