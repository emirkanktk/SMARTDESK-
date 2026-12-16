using MediatR;

namespace SmartDesk.Application.Features.Dashboard.Queries.GetUsualDesk;

// The desk the caller books most, and the next few days they could have it at their usual
// time, for the dashboard to book in one tap (ADR-0075). Null when they have no usual desk, or
// no day to offer it on.
public sealed record GetUsualDeskQuery : IRequest<UsualDeskDto?>;

// ResourceId, ResourceName, Location: the desk. TimesBooked: how often they've booked it in
// the last eight weeks and ahead. UsualStart, UsualEnd: the times they book it for most, on the
// office's clock. ReminderMinutes: the reminder they had the last time they booked those times,
// for a booking made from here to have too. NeedsApproval: a booking of a desk the caller makes
// waits for an Admin's approval (ADR-0049).
public sealed record UsualDeskDto(
    Guid ResourceId,
    string ResourceName,
    string Location,
    int TimesBooked,
    TimeOnly UsualStart,
    TimeOnly UsualEnd,
    int? ReminderMinutes,
    bool NeedsApproval,
    IReadOnlyList<UsualDeskDayDto> Days);

// A day the office is open, from today, and the usual time on it - from the next quarter hour
// when it's today and that time has begun. State: whether the desk is there to book then.
// Booked: the desk the caller has then already, when it's Booked. Instead: the best free desk
// then, when the usual one is taken, blocked or out of use; null when none is free.
public sealed record UsualDeskDayDto(
    DateOnly Date,
    DateTime StartDateTime,
    DateTime EndDateTime,
    UsualDeskDayState State,
    DeskOptionDto? Booked,
    DeskOptionDto? Instead);

public sealed record DeskOptionDto(Guid ResourceId, string ResourceName, string Location);

public enum UsualDeskDayState
{
    // Nobody has it, nothing blocks it: one tap books it.
    Free,

    // The caller has a desk then already, this one or another.
    Booked,

    // Someone else has it, for some or all of the time.
    Taken,

    // A block closes it for some or all of the time.
    Blocked,

    // Not in use: in maintenance, or taken out of use.
    OutOfUse,
}
