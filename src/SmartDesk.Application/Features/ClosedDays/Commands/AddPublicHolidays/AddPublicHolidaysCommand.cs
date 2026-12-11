using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.ClosedDays.Common;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Rules;

namespace SmartDesk.Application.Features.ClosedDays.Commands.AddPublicHolidays;

// Closes the office on Turkey's public holidays in a year (POST /api/closed-days/holidays, Admin,
// ADR-0071): those from today on that it isn't closed on yet, named in the request's language.
// CancelReservations as for one day (GET /api/closed-days/holidays/{year} counts the bookings
// first). The answer is the days it closed, earliest first; none when there were none left.
public sealed record AddPublicHolidaysCommand(int Year, bool CancelReservations = false) : IRequest<IReadOnlyList<ClosedDayDto>>;

public sealed class AddPublicHolidaysCommandValidator : AbstractValidator<AddPublicHolidaysCommand>
{
    public AddPublicHolidaysCommandValidator()
    {
        RuleFor(x => x.Year).KnownHolidayYear();
    }
}

public sealed class AddPublicHolidaysCommandHandler(IApplicationDbContext db, OfficeClosing closing)
    : IRequestHandler<AddPublicHolidaysCommand, IReadOnlyList<ClosedDayDto>>
{
    public async Task<IReadOnlyList<ClosedDayDto>> Handle(AddPublicHolidaysCommand request, CancellationToken cancellationToken)
    {
        var today = await closing.TodayAsync(cancellationToken);
        var latest = today.AddDays(ClosedDayRules.MaxDaysAhead);
        var holidays = TurkishPublicHolidays.Of(request.Year).Where(h => h.Date >= today && h.Date <= latest).ToList();
        var dates = holidays.Select(h => h.Date).ToList();
        var closed = await db.ClosedDays
            .AsNoTracking()
            .Where(d => dates.Contains(d.Date))
            .Select(d => d.Date)
            .ToListAsync(cancellationToken);

        var days = holidays
            .Where(h => !closed.Contains(h.Date))
            .Select(h => new ClosedDay { Date = h.Date, Name = h.Name, ClosesAt = h.ClosesAt })
            .ToList();
        if (days.Count == 0)
        {
            return [];
        }

        await closing.CloseAsync(days, request.CancelReservations, cancellationToken);
        return days.Select(ClosedDayDto.From).ToList();
    }
}
