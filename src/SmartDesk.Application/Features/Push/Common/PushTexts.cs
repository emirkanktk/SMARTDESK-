using System.Globalization;
using SmartDesk.Application.Common.Localization;
using SmartDesk.Application.Common.Models;
using SmartDesk.Application.Features.Announcements.Common;
using SmartDesk.Application.Features.Inbox.Common;
using SmartDesk.Application.Features.Reservations.Common;
using SmartDesk.Application.Resources;
using SmartDesk.Domain.Enums;

namespace SmartDesk.Application.Features.Push.Common;

// A notification in words: what the device shows, where tapping it goes, and the tag that makes a
// newer notification about the same thing replace the older one.
public sealed record PushContent(string Title, string Body, string Url, string Tag);

// A notice in words for one person (ADR-0056): in their language, with the times in the office's
// zone, since the device shows what it's given and the server keeps nobody's own zone. Messages say
// what the inbox says (ADR-0032), so the lock screen and the app read alike.
public static class PushTexts
{
    // Reasons and notes are cut to this: a notification is read at a glance, and a push message has
    // a few kilobytes at most.
    public const int MaxDetailLength = 120;

    public const string BookingsUrl = "/reservations/mine";
    public const string InboxUrl = "/inbox";
    public const string ApprovalsUrl = "/admin/approvals";
    public const string ProfileUrl = "/profile";
    public const string DashboardUrl = "/dashboard";

    // The host's list of their visitors (ADR-0069).
    public const string VisitorsUrl = "/visitors";

    // Profile's list of signed-in devices (ADR-0061), where a sign-in someone doesn't recognise ends.
    public const string SignedInDevicesUrl = "/profile#sessions";

    public static PushContent Compose(PushNotice notice, CultureInfo culture, TimeZoneInfo zone, TimeSpan checkInGrace) =>
        notice.Topic switch
        {
            PushTopic.InboxMessage => ForMessage(
                notice.Message ?? throw new ArgumentException("An inbox notice carries its message.", nameof(notice)),
                culture,
                zone),
            PushTopic.Test => new PushContent(
                T(culture, nameof(Messages.Push_Test_Title)), T(culture, nameof(Messages.Push_Test_Body)), ProfileUrl, "test"),
            PushTopic.NewSignIn => ForSignIn(
                notice.SignIn ?? throw new ArgumentException("A sign-in notice carries its sign-in.", nameof(notice)),
                culture,
                zone),
            PushTopic.Announcement => ForAnnouncement(
                notice.Announcement ?? throw new ArgumentException("An announcement notice carries it.", nameof(notice)),
                culture),
            PushTopic.MorningSummary => ForSummary(
                notice.Summary ?? throw new ArgumentException("A morning summary notice carries it.", nameof(notice)),
                culture,
                zone),
            _ => ForBooking(
                notice.Topic,
                notice.Reservation ?? throw new ArgumentException("A booking notice carries its booking.", nameof(notice)),
                culture,
                zone,
                checkInGrace),
        };

    private static PushContent ForBooking(
        PushTopic topic, ReservationDto booking, CultureInfo culture, TimeZoneInfo zone, TimeSpan checkInGrace)
    {
        var when = When(booking.StartDateTime, booking.EndDateTime, culture, zone);
        var (title, body) = topic switch
        {
            PushTopic.StartingSoon => (nameof(Messages.Push_StartingSoon_Title), Which(booking.ResourceName, when)),
            PushTopic.ReleaseWarning => (
                nameof(Messages.Push_ReleaseWarning_Title),
                T(culture, nameof(Messages.Push_ReleaseWarning_Body),
                    booking.ResourceName, when, Clock(booking.StartDateTime + checkInGrace, zone))),
            PushTopic.Released => (
                nameof(Messages.Push_Released_Title),
                T(culture, nameof(Messages.Push_Released_Body), booking.ResourceName, when)),
            PushTopic.EndingSoon => (
                nameof(Messages.Push_EndingSoon_Title),
                T(culture, nameof(Messages.Push_EndingSoon_Body), booking.ResourceName, Clock(booking.EndDateTime, zone))),
            _ => throw new ArgumentOutOfRangeException(nameof(topic), topic, "Not a notice about a booking."),
        };

        // One tag per booking and notice: a warning doesn't silently take the reminder's place.
        return new PushContent(T(culture, title), body, BookingsUrl, $"{topic}:{booking.Id}");
    }

    // "New sign-in: Safari · iPhone" / "25 Nov Wed 10:42, with a password. Not you? ...": on the
    // devices the account already had, the moment another one signs in (ADR-0062).
    private static PushContent ForSignIn(NewSignIn signIn, CultureInfo culture, TimeZoneInfo zone)
    {
        var device = DeviceNames.Describe(signIn.UserAgent) ?? T(culture, nameof(Messages.Device_Unknown));
        var at = Local(signIn.At, zone);
        var how = T(culture, signIn.Method == SignInMethod.Passkey ? nameof(Messages.SignIn_WithPasskey) : nameof(Messages.SignIn_WithPassword));
        return new PushContent(
            T(culture, nameof(Messages.Push_NewSignIn_Title), device),
            T(culture, nameof(Messages.Push_NewSignIn_Body), $"{at.ToString("d MMM ddd", culture)} {Clock(at)}", how),
            SignedInDevicesUrl,
            $"sign-in-{signIn.Session}");
    }

    // "Announcement: Breakfast on Friday", with its first words below (ADR-0065). It opens the
    // dashboard, where it shows in full.
    private static PushContent ForAnnouncement(AnnouncementDto announcement, CultureInfo culture) =>
        new(
            T(culture, nameof(Messages.Push_Announcement_Title), announcement.Title),
            string.IsNullOrWhiteSpace(announcement.Body)
                ? T(culture, nameof(Messages.Push_Announcement_Open))
                : Cut(announcement.Body.ReplaceLineEndings(" ")),
            DashboardUrl,
            $"announcement-{announcement.Id}");

    // "Today at the office" / "09:00–18:00 Desk 3-02 · 10:00–11:00 Meeting Room B · Your team in the
    // office: 4 · Visitors you're expecting: 1": the day ahead at a glance (ADR-0072). It opens the
    // dashboard, which has the day in full; one tag, so today's replaces yesterday's.
    private static PushContent ForSummary(MorningSummary summary, CultureInfo culture, TimeZoneInfo zone)
    {
        var parts = summary.Bookings
            .Select(b => $"{Clock(b.Start, zone)}–{Clock(b.End, zone)} {b.ResourceName}")
            .ToList();
        if (summary.MoreBookings > 0)
        {
            parts.Add(T(culture, nameof(Messages.Push_MorningSummary_More), summary.MoreBookings));
        }

        if (summary.TeamIn > 0)
        {
            parts.Add(T(culture, nameof(Messages.Push_MorningSummary_Team), summary.TeamIn));
        }

        if (summary.Visitors > 0)
        {
            parts.Add(T(culture, nameof(Messages.Push_MorningSummary_Visitors), summary.Visitors));
        }

        if (summary.ClosesAt is { } closesAt)
        {
            parts.Add(T(
                culture,
                nameof(Messages.Push_MorningSummary_ClosesEarly),
                closesAt.ToString("HH:mm", CultureInfo.InvariantCulture),
                Cut(summary.ClosedFor ?? string.Empty)));
        }

        return new PushContent(
            T(culture, nameof(Messages.Push_MorningSummary_Title)), string.Join(" · ", parts), DashboardUrl, "morning-summary");
    }

    private static PushContent ForMessage(InboxMessageDto message, CultureInfo culture, TimeZoneInfo zone)
    {
        var sender = message.SenderName ?? T(culture, nameof(Messages.Push_Someone));
        var title = message.Kind switch
        {
            InboxMessageKind.MeetingInvitation => T(culture, nameof(Messages.Push_Inbox_MeetingInvitation), sender),
            InboxMessageKind.MeetingChanged => T(culture, nameof(Messages.Push_Inbox_MeetingChanged), sender),
            // A release has nobody behind it (ADR-0030).
            InboxMessageKind.MeetingCancelled when message.SenderId is null => T(culture, nameof(Messages.Push_Inbox_MeetingReleased)),
            InboxMessageKind.MeetingCancelled => T(culture, nameof(Messages.Push_Inbox_MeetingCancelled), sender),
            InboxMessageKind.MeetingUninvited => T(culture, nameof(Messages.Push_Inbox_MeetingUninvited), sender),
            InboxMessageKind.MeetingAccepted => T(culture, nameof(Messages.Push_Inbox_MeetingAccepted), sender),
            InboxMessageKind.MeetingDeclined => T(culture, nameof(Messages.Push_Inbox_MeetingDeclined), sender),
            InboxMessageKind.MeetingExtended => T(culture, nameof(Messages.Push_Inbox_MeetingExtended), sender),
            InboxMessageKind.SeriesInvitation => T(culture, nameof(Messages.Push_Inbox_SeriesInvitation), sender),
            InboxMessageKind.SeriesCancelled => T(culture, nameof(Messages.Push_Inbox_SeriesCancelled), sender),
            InboxMessageKind.SeriesAccepted => T(culture, nameof(Messages.Push_Inbox_SeriesAccepted), sender),
            InboxMessageKind.SeriesDeclined => T(culture, nameof(Messages.Push_Inbox_SeriesDeclined), sender),
            InboxMessageKind.IssueResolved => T(culture, nameof(Messages.Push_Inbox_IssueResolved)),
            InboxMessageKind.CancelledByBlock => T(culture, nameof(Messages.Push_Inbox_CancelledByBlock), sender),
            InboxMessageKind.MovedByBlock => T(culture, nameof(Messages.Push_Inbox_MovedByBlock), sender),
            InboxMessageKind.CancelledByClosedDay => T(culture, nameof(Messages.Push_Inbox_CancelledByClosedDay), sender),
            InboxMessageKind.ShortenedByClosedDay => T(culture, nameof(Messages.Push_Inbox_ShortenedByClosedDay), sender),
            InboxMessageKind.WaitlistBooked => T(culture, nameof(Messages.Push_Inbox_WaitlistBooked)),
            InboxMessageKind.ApprovalRequested => T(culture, nameof(Messages.Push_Inbox_ApprovalRequested), sender),
            InboxMessageKind.BookingApproved => T(culture, nameof(Messages.Push_Inbox_BookingApproved), sender),
            InboxMessageKind.BookingDeclined => T(culture, nameof(Messages.Push_Inbox_BookingDeclined), sender),
            InboxMessageKind.ApprovalLapsed => T(culture, nameof(Messages.Push_Inbox_ApprovalLapsed)),
            InboxMessageKind.VisitorArrived => T(culture, nameof(Messages.Push_Inbox_VisitorArrived)),
            _ => T(culture, nameof(Messages.Push_Inbox_New)),
        };

        return new PushContent(
            title,
            MessageBody(message, culture, zone),
            message.Kind switch
            {
                InboxMessageKind.ApprovalRequested => ApprovalsUrl,
                InboxMessageKind.VisitorArrived => VisitorsUrl,
                _ => InboxUrl,
            },
            $"inbox-{message.Id}");
    }

    private static string MessageBody(InboxMessageDto message, CultureInfo culture, TimeZoneInfo zone)
    {
        // "Ayşe Yılmaz (Acme), 10:02": who's here, and since when (ADR-0069). The same in both
        // languages, as Which is.
        if (message.Kind == InboxMessageKind.VisitorArrived)
        {
            var who = string.IsNullOrWhiteSpace(message.Note) ? message.ResourceName : $"{message.ResourceName} ({message.Note})";
            return $"{who}, {Clock(message.StartDateTime, zone)}";
        }

        // A fixed problem's times are when it was reported and resolved; what matters is what it was.
        if (message.Kind == InboxMessageKind.IssueResolved)
        {
            return string.IsNullOrWhiteSpace(message.Note)
                ? message.ResourceName
                : $"{message.ResourceName}: {Cut(message.Note)}";
        }

        // A meeting that repeats is told from the first date the message covers (ADR-0035).
        var when = When(message.StartDateTime, message.EndDateTime, culture, zone);
        if (message.Series is not null)
        {
            when = T(culture, nameof(Messages.Push_SeriesWhen), when);
        }

        // Why someone can't come, why it was declined, why the resource or the office was closed.
        var reason = message.Kind is InboxMessageKind.MeetingDeclined or InboxMessageKind.SeriesDeclined
            or InboxMessageKind.BookingDeclined or InboxMessageKind.CancelledByBlock or InboxMessageKind.MovedByBlock
            or InboxMessageKind.CancelledByClosedDay or InboxMessageKind.ShortenedByClosedDay
            ? message.Reason
            : null;

        // A booking moved off a closed resource (ADR-0070): "Meeting Room C → Meeting Room A, 10 Ara
        // Per 10:00–11:00", from where it was to where it is, the same in both languages.
        var which = message.Kind == InboxMessageKind.MovedByBlock && !string.IsNullOrWhiteSpace(message.FormerResourceName)
            ? $"{message.FormerResourceName} → {Which(message.ResourceName, when)}"
            : Which(message.ResourceName, when);

        return string.IsNullOrWhiteSpace(reason)
            ? which
            : $"{which}. {Cut(reason)}";
    }

    // "Board Room, 21 Eki Çar 14:00–15:00": the same in both languages, so not a message of its own.
    private static string Which(string resource, string when) => $"{resource}, {when}";

    // "21 Eki Sal 14:00–15:00", or both days when it runs into another.
    private static string When(DateTime startUtc, DateTime endUtc, CultureInfo culture, TimeZoneInfo zone)
    {
        var start = Local(startUtc, zone);
        var end = Local(endUtc, zone);
        var day = start.ToString("d MMM ddd", culture);
        return start.Date == end.Date
            ? $"{day} {Clock(start)}–{Clock(end)}"
            : $"{day} {Clock(start)} – {end.ToString("d MMM ddd", culture)} {Clock(end)}";
    }

    private static DateTime Local(DateTime utc, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);

    private static string Clock(DateTime local) => local.ToString("HH:mm", CultureInfo.InvariantCulture);

    private static string Clock(DateTime utc, TimeZoneInfo zone) => Clock(Local(utc, zone));

    private static string Cut(string text) =>
        text.Length <= MaxDetailLength ? text : string.Concat(text.AsSpan(0, MaxDetailLength - 1), "…");

    private static string T(CultureInfo culture, string key, params object[] args)
    {
        var template = Messages.ResourceManager.GetString(key, culture)
            ?? throw new InvalidOperationException($"No message '{key}'.");
        return args.Length == 0 ? template : string.Format(culture, template, args);
    }
}
