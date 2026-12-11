using SmartDesk.Domain.Entities;

namespace SmartDesk.Application.Features.Notifications.Common;

// Someone's notification preferences (ADR-0072), with what the morning summary's time and the quiet
// hours are read on: the office's clock, in TimeZone ("Europe/Istanbul").
public sealed record NotificationPreferencesDto(
    bool MorningSummary,
    bool Reminders,
    bool Meetings,
    bool Bookings,
    bool Visitors,
    bool Announcements,
    TimeOnly? QuietFrom,
    TimeOnly? QuietUntil,
    TimeOnly SummaryAt,
    string TimeZone)
{
    public static NotificationPreferencesDto From(NotificationPreferences preferences, TimeOnly summaryAt, string timeZone) =>
        new(
            preferences.MorningSummary,
            preferences.Reminders,
            preferences.Meetings,
            preferences.Bookings,
            preferences.Visitors,
            preferences.Announcements,
            preferences.QuietFrom,
            preferences.QuietUntil,
            summaryAt,
            timeZone);
}
