using SmartDesk.Application.Features.Push.Common;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;

namespace SmartDesk.Application.Features.Notifications.Common;

// Which kind of notification a notice is (ADR-0072), for the preferences that say whether it
// reaches someone's devices. None for what's about the account itself - a sign-in on a browser new
// to it (ADR-0062), the test someone asked for - which always does.
public static class NotificationGroups
{
    public static NotificationGroup? Of(PushNotice notice) => notice.Topic switch
    {
        PushTopic.MorningSummary => NotificationGroup.MorningSummary,
        PushTopic.StartingSoon or PushTopic.ReleaseWarning or PushTopic.Released or PushTopic.EndingSoon
            => NotificationGroup.Reminders,
        PushTopic.Announcement => NotificationGroup.Announcements,
        PushTopic.InboxMessage when notice.Message is { } message => Of(message.Kind),
        _ => null,
    };

    public static NotificationGroup Of(InboxMessageKind kind) => kind switch
    {
        InboxMessageKind.MeetingInvitation
            or InboxMessageKind.MeetingChanged
            or InboxMessageKind.MeetingCancelled
            or InboxMessageKind.MeetingUninvited
            or InboxMessageKind.MeetingAccepted
            or InboxMessageKind.MeetingDeclined
            or InboxMessageKind.MeetingExtended
            or InboxMessageKind.SeriesInvitation
            or InboxMessageKind.SeriesCancelled
            or InboxMessageKind.SeriesAccepted
            or InboxMessageKind.SeriesDeclined => NotificationGroup.Meetings,
        InboxMessageKind.VisitorArrived => NotificationGroup.Visitors,
        _ => NotificationGroup.Bookings,
    };

    // Whether the notice reaches the devices of someone with these preferences - none: every kind,
    // at any hour - at this time on the office's clock. In quiet hours nothing does but what's about
    // the account itself; what doesn't go is gone, and the inbox has the message anyway.
    public static bool Allows(NotificationPreferences? preferences, PushNotice notice, TimeOnly officeTime) =>
        preferences is null
        || Of(notice) is not { } group
        || (preferences.Wants(group) && !preferences.IsQuietAt(officeTime));
}
