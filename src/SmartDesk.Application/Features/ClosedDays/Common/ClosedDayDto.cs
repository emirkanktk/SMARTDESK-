using System.Linq.Expressions;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;

namespace SmartDesk.Application.Features.ClosedDays.Common;

// A day the office is closed (ADR-0071): its date on the office's calendar, why, and when it
// closes on a day it closes early - null when it's closed all day.
public sealed record ClosedDayDto(Guid Id, DateOnly Date, string Name, TimeOnly? ClosesAt)
{
    public static readonly Expression<Func<ClosedDay, ClosedDayDto>> Projection =
        d => new ClosedDayDto(d.Id, d.Date, d.Name, d.ClosesAt);

    public static ClosedDayDto From(ClosedDay day) => new(day.Id, day.Date, day.Name, day.ClosesAt);
}

// What closing a day would do to the bookings it runs into (GET /api/closed-days/plan): each
// one, earliest first.
public sealed record ClosedDayPlanDto(IReadOnlyList<ClosedDayBookingDto> Bookings);

// A booking a closed day runs into: cut short to EndsAt when it starts before the office shuts,
// cancelled - EndsAt null - when it starts after. People: its owner and everyone invited.
public sealed record ClosedDayBookingDto(
    Guid ReservationId,
    Guid ResourceId,
    string ResourceName,
    Guid UserId,
    string? UserDisplayName,
    DateTime StartDateTime,
    DateTime EndDateTime,
    ReservationStatus Status,
    int People,
    DateTime? EndsAt);

// One of a year's public holidays (GET /api/closed-days/holidays/{year}): Added when the office
// is closed that day already, Past when it's gone, and how many bookings closing it would cancel
// or cut short.
public sealed record PublicHolidayDto(DateOnly Date, string Name, TimeOnly? ClosesAt, bool Added, bool Past, int Bookings);
