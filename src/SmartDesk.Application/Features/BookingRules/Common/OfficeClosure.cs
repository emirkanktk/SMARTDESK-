using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.Reservations.Common;
using SmartDesk.Application.Resources;
using SmartDesk.Domain.Entities;

namespace SmartDesk.Application.Features.BookingRules.Common;

// A day the office is closed, or closes early (ADR-0071), as the rules read it.
public sealed record OfficeClosure(DateOnly Date, string Name, TimeOnly? ClosesAt)
{
    public static OfficeClosure Of(ClosedDay day) => new(day.Date, day.Name, day.ClosesAt);

    // Why a booking that runs into it can't be made, in the request's language: "The office is
    // closed on Thursday 29 October 2026: Republic Day."
    public string Refusal => ClosesAt is { } closes
        ? string.Format(Messages.Rules_OfficeClosesEarly, Clock(closes), Day(Date), Name)
        : string.Format(Messages.Rules_OfficeClosed, Day(Date), Name);

    // Why a date of a series is skipped, next to the date: "The office is closed that day:
    // Republic Day."
    public string DateRefusal => ClosesAt is { } closes
        ? string.Format(Messages.Rules_DateOfficeClosesEarly, Clock(closes), Name)
        : string.Format(Messages.Rules_DateOfficeClosed, Name);

    // "Thursday 29 October 2026", as the request's language writes a day.
    public static string Day(DateOnly date) => date.ToString(Messages.Rules_DayFormat, CultureInfo.CurrentUICulture);

    private static string Clock(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);
}

// The office's week with the closed days a question needs (ADR-0071).
public static class OfficeWeeks
{
    // The day `now` falls on, on the office's calendar.
    public static async Task<DateOnly> TodayAsync(IApplicationDbContext db, DateTime now, CancellationToken cancellationToken)
    {
        var zone = await db.OfficeHours.AsNoTracking().Select(h => h.TimeZone).SingleAsync(cancellationToken);
        return RecurrenceRules.LocalDate(now, TimeZoneInfo.FindSystemTimeZoneById(zone));
    }

    // For booking: every closed day from the office's today on. A booking under way may have
    // started before, but no booking runs into a closed day that's past - closing a day ends
    // the bookings on it.
    public static async Task<OfficeWeek> ForBookingAsync(IApplicationDbContext db, DateTime now, CancellationToken cancellationToken)
    {
        var hours = await db.OfficeHours.AsNoTracking().SingleAsync(cancellationToken);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(hours.TimeZone);
        var today = RecurrenceRules.LocalDate(now, zone);
        var closed = await db.ClosedDays.AsNoTracking().Where(d => d.Date >= today).ToListAsync(cancellationToken);
        return OfficeWeek.Of(hours, zone, closed);
    }

    // For the days from `first` to `last`, in the office's zone or another: the zone a report or
    // a chart reads its days in.
    public static async Task<OfficeWeek> ForDaysAsync(
        IApplicationDbContext db, DateOnly first, DateOnly last, TimeZoneInfo? zone, CancellationToken cancellationToken)
    {
        var hours = await db.OfficeHours.AsNoTracking().SingleAsync(cancellationToken);
        var closed = await db.ClosedDays
            .AsNoTracking()
            .Where(d => d.Date >= first && d.Date <= last)
            .ToListAsync(cancellationToken);
        return OfficeWeek.Of(hours, zone, closed);
    }
}
