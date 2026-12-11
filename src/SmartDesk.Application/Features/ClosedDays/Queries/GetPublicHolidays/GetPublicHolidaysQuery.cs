using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.ClosedDays.Common;
using SmartDesk.Domain.Entities;

namespace SmartDesk.Application.Features.ClosedDays.Queries.GetPublicHolidays;

// Turkey's public holidays in a year (GET /api/closed-days/holidays/{year}, Admin, ADR-0071),
// earliest first, named in the request's language: which the office is closed on already,
// which are past, and how many bookings closing each of the others would cancel or cut short.
public sealed record GetPublicHolidaysQuery(int Year) : IRequest<IReadOnlyList<PublicHolidayDto>>;

public sealed class GetPublicHolidaysQueryValidator : AbstractValidator<GetPublicHolidaysQuery>
{
    public GetPublicHolidaysQueryValidator()
    {
        RuleFor(x => x.Year).KnownHolidayYear();
    }
}

public sealed class GetPublicHolidaysQueryHandler(IApplicationDbContext db, OfficeClosing closing)
    : IRequestHandler<GetPublicHolidaysQuery, IReadOnlyList<PublicHolidayDto>>
{
    public async Task<IReadOnlyList<PublicHolidayDto>> Handle(GetPublicHolidaysQuery request, CancellationToken cancellationToken)
    {
        var holidays = TurkishPublicHolidays.Of(request.Year);
        var today = await closing.TodayAsync(cancellationToken);
        var dates = holidays.Select(h => h.Date).ToList();
        var closed = (await db.ClosedDays
                .AsNoTracking()
                .Where(d => dates.Contains(d.Date))
                .Select(d => d.Date)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var open = holidays
            .Where(h => h.Date >= today && !closed.Contains(h.Date))
            .Select(h => new ClosedDay { Date = h.Date, Name = h.Name, ClosesAt = h.ClosesAt })
            .ToList();
        var bookings = open.Count == 0 ? new Dictionary<DateOnly, int>() : await closing.CountByDayAsync(open, cancellationToken);

        return holidays
            .Select(h => new PublicHolidayDto(
                h.Date, h.Name, h.ClosesAt, closed.Contains(h.Date), h.Date < today, bookings.GetValueOrDefault(h.Date)))
            .ToList();
    }
}
