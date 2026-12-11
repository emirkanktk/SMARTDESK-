using SmartDesk.Domain.Enums;

namespace SmartDesk.Domain.Entities;

// What someone wants on their phones and browsers (ADR-0072): which kinds of notification, and the
// hours none comes in. One row per person who changed anything; someone without one gets every kind,
// at any hour. It decides only what reaches devices: the inbox keeps every message either way.
public class NotificationPreferences
{
    // The account, with no foreign key across the Identity boundary, like PushSubscription.UserId.
    public Guid UserId { get; set; }

    public bool MorningSummary { get; set; } = true;

    public bool Reminders { get; set; } = true;

    public bool Meetings { get; set; } = true;

    public bool Bookings { get; set; } = true;

    public bool Visitors { get; set; } = true;

    public bool Announcements { get; set; } = true;

    // Quiet hours on the office's clock, both or neither: from QuietFrom up to QuietUntil, across
    // midnight when QuietUntil comes first ("22:00" to "07:00").
    public TimeOnly? QuietFrom { get; set; }

    public TimeOnly? QuietUntil { get; set; }

    public DateTime UpdatedAt { get; set; }

    public bool Wants(NotificationGroup group) => group switch
    {
        NotificationGroup.MorningSummary => MorningSummary,
        NotificationGroup.Reminders => Reminders,
        NotificationGroup.Meetings => Meetings,
        NotificationGroup.Bookings => Bookings,
        NotificationGroup.Visitors => Visitors,
        NotificationGroup.Announcements => Announcements,
        _ => true,
    };

    // Whether a time on the office's clock is in the quiet hours: their start is, their end isn't.
    public bool IsQuietAt(TimeOnly time) =>
        QuietFrom is { } from && QuietUntil is { } until && time.IsBetween(from, until);
}
