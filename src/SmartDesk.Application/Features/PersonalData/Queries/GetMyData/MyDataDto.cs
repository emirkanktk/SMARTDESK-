using System.Text.Json;
using SmartDesk.Application.Common.Models;
using SmartDesk.Domain.Enums;

namespace SmartDesk.Application.Features.PersonalData.Queries.GetMyData;

// Everything SmartDesk keeps about someone (ADR-0073), as "Download my data" saves it: each time on
// the office's clock with its offset from UTC, each kind by its English name. Lists are newest
// first.
public sealed record MyDataDto(
    DateTimeOffset GeneratedAt,
    string TimeZone,
    MyAccount Account,
    IReadOnlyList<MySignIn> SignIns,
    IReadOnlyList<MyBrowser> Browsers,
    IReadOnlyList<MyPasskey> Passkeys,
    IReadOnlyList<MyNotificationDevice> NotificationDevices,
    MyNotificationChoices? NotificationChoices,
    MyCalendarLink? CalendarLink,
    IReadOnlyList<MyFavourite> Favourites,
    IReadOnlyList<MyBooking> Bookings,
    IReadOnlyList<MyInvitation> Invitations,
    IReadOnlyList<MySeries> Series,
    IReadOnlyList<MyWaitingListEntry> WaitingList,
    IReadOnlyList<MyInboxMessage> Inbox,
    IReadOnlyList<MyProblemReport> ProblemReports,
    IReadOnlyList<MyVisitor> Visitors,
    IReadOnlyList<MyHistoryEntry> History);

// Language: what their emails are written in, null until they first sign in (ADR-0023).
public sealed record MyAccount(
    Guid Id,
    string FirstName,
    string LastName,
    string Email,
    string Role,
    AccountStatus Status,
    string? Manager,
    DateTimeOffset CreatedAt,
    string? Language);

// Browser: what the browser said of itself when the session began (its User-Agent header).
public sealed record MySignIn(
    DateTimeOffset StartedAt,
    DateTimeOffset LastActiveAt,
    DateTimeOffset? EndedAt,
    DateTimeOffset ExpiresAt,
    SignInMethod? Method,
    string? Browser);

// A browser the account has signed in on (ADR-0062): it's known by a token only it has.
public sealed record MyBrowser(DateTimeOffset FirstSeenAt, DateTimeOffset LastSeenAt);

public sealed record MyPasskey(string Name, DateTimeOffset CreatedAt, bool Synced);

// A device with notifications on (ADR-0056), by the push service that reaches it - not its address
// there or its keys.
public sealed record MyNotificationDevice(string PushService, DateTimeOffset SavedAt);

public sealed record MyNotificationChoices(
    bool MorningSummary,
    bool Reminders,
    bool Meetings,
    bool Bookings,
    bool Visitors,
    bool Announcements,
    TimeOnly? QuietFrom,
    TimeOnly? QuietUntil,
    DateTimeOffset UpdatedAt);

// Their calendar link (ADR-0048): whether there is one, not its token.
public sealed record MyCalendarLink(DateTimeOffset CreatedAt, DateTimeOffset? LastFetchedAt);

public sealed record MyFavourite(string Resource, DateTimeOffset AddedAt);

public sealed record MyBooking(
    Guid Id,
    string Resource,
    DateTimeOffset Start,
    DateTimeOffset End,
    ReservationStatus Status,
    string? Note,
    int? ReminderMinutes,
    DateTimeOffset? CheckedInAt,
    DateTimeOffset? ReleasedAt,
    DateTimeOffset? RequestedAt,
    DateTimeOffset? DecidedAt,
    string? DeclineReason,
    Guid? SeriesId,
    IReadOnlyList<MyInvitee> Invited);

public sealed record MyInvitee(string? Name, AttendeeResponse Response);

// A booking of someone else's they were invited to (ADR-0032), and their answer.
public sealed record MyInvitation(
    Guid BookingId,
    string Resource,
    DateTimeOffset Start,
    DateTimeOffset End,
    ReservationStatus Status,
    string? Organizer,
    AttendeeResponse Response,
    DateTimeOffset? RespondedAt,
    string? DeclineReason);

public sealed record MySeries(
    Guid Id,
    RecurrenceFrequency Frequency,
    int Interval,
    WeekDays DaysOfWeek,
    DateOnly Until,
    DateTimeOffset CreatedAt);

public sealed record MyWaitingListEntry(string Resource, DateTimeOffset Start, DateTimeOffset End, DateTimeOffset AddedAt);

// From: who it's from, when someone's doing sent it.
public sealed record MyInboxMessage(
    InboxMessageKind Kind,
    string? From,
    string Resource,
    DateTimeOffset Start,
    DateTimeOffset End,
    string? Note,
    string? Reason,
    DateTimeOffset ReceivedAt,
    DateTimeOffset? ReadAt);

// HasPhoto: whether a photo came with it; the photo itself is the resource's, seen in the app.
public sealed record MyProblemReport(
    string Resource,
    IssueCategory Category,
    string Description,
    bool Blocking,
    IssueStatus Status,
    bool HasPhoto,
    DateTimeOffset ReportedAt,
    DateTimeOffset? ResolvedAt);

// A visitor they're the host of (ADR-0069), until it's deleted 30 days after the visit.
public sealed record MyVisitor(
    string Name,
    string? Company,
    DateTimeOffset ExpectedAt,
    string? Note,
    bool WelcomeOnLobby,
    DateTimeOffset? ArrivedAt,
    DateTimeOffset? LeftAt);

// One line of the history (ADR-0052): something they did, or something done to their account.
// Changes: [{ property, old, new }], as the history keeps it.
public sealed record MyHistoryEntry(
    DateTimeOffset At,
    string What,
    AuditAction Action,
    string? Label,
    bool ByMe,
    JsonElement Changes);
