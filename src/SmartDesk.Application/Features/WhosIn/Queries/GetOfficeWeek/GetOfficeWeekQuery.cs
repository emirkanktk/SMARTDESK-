using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Extensions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.BookingRules.Common;
using SmartDesk.Application.Features.ClosedDays.Common;
using SmartDesk.Application.Features.WhosIn.Common;
using SmartDesk.Application.Resources;
using SmartDesk.Domain.Enums;

namespace SmartDesk.Application.Features.WhosIn.Queries.GetOfficeWeek;

// How full the office is each day of a week (GET /api/whos-in/week, ADR-0067), for the
// dashboard's chart: Monday to Sunday of the week Date falls in, local days in TimeZone (UTC's
// when left out), this week when Date is left out. People are counted as Who's in counts them.
public sealed record GetOfficeWeekQuery(DateOnly? Date = null, string? TimeZone = null) : IRequest<OfficeWeekDto>;

// HasTeam: the caller is in a team, a Manager's own or an Employee's (ADR-0020).
public sealed record OfficeWeekDto(DateOnly WeekStart, string TimeZone, bool HasTeam, IReadOnlyList<OfficeDayDto> Days);

// A day: how many people are in, how many of them are in the caller's team (the caller
// included), whether the caller is, whether it's one of the office's workdays (ADR-0046), and
// the closed day it is, when the office is closed or closes early (ADR-0071).
public sealed record OfficeDayDto(DateOnly Date, bool Workday, int People, int FromMyTeam, bool MeIn, ClosedDayDto? Closed = null);

public sealed class GetOfficeWeekQueryValidator : AbstractValidator<GetOfficeWeekQuery>
{
    public GetOfficeWeekQueryValidator()
    {
        RuleFor(x => x.TimeZone)
            .Must(id => TimeZoneInfo.TryFindSystemTimeZoneById(id!, out _))
            .When(x => !string.IsNullOrWhiteSpace(x.TimeZone))
            .WithMessage(_ => Messages.Validation_UnknownTimeZone);

        // As Who's in: far from the ends of the calendar, where a week has no instant to end at.
        RuleFor(x => x.Date)
            .Must(date => date is null || date.Value.Year is >= 2000 and <= 2100)
            .WithMessage(_ => Messages.Validation_DayOutOfRange);
    }
}

public sealed class GetOfficeWeekQueryHandler(
    IApplicationDbContext db,
    ICurrentUserService currentUser,
    IIdentityService identityService,
    IUserAccounts accounts,
    TimeProvider timeProvider) : IRequestHandler<GetOfficeWeekQuery, OfficeWeekDto>
{
    public const int DaysInWeek = 7;

    public async Task<OfficeWeekDto> Handle(GetOfficeWeekQuery request, CancellationToken cancellationToken)
    {
        var me = currentUser.UserId ?? throw new UnauthorizedException();
        var zone = string.IsNullOrWhiteSpace(request.TimeZone)
            ? TimeZoneInfo.Utc
            : TimeZoneInfo.FindSystemTimeZoneById(request.TimeZone);
        var date = request.Date
            ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(timeProvider.GetUtcNow().UtcDateTime, zone));
        var monday = date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

        // Each local day's own midnights: a day across a clock change has 23 or 25 hours.
        var days = Enumerable.Range(0, DaysInWeek)
            .Select(i => monday.AddDays(i))
            .Select(day => (
                Date: day,
                Start: zone.LocalToUtc(day.ToDateTime(TimeOnly.MinValue)),
                End: zone.LocalToUtc(day.AddDays(1).ToDateTime(TimeOnly.MinValue))))
            .ToList();

        var rows = await OfficeBookings.Overlapping(db, currentUser, days[0].Start, days[^1].End)
            .Select(r => new
            {
                r.StartDateTime,
                r.EndDateTime,
                r.UserId,
                Coming = r.Attendees
                    .Where(a => a.Response == AttendeeResponse.Accepted)
                    .Select(a => a.UserId)
                    .ToList(),
            })
            .ToListAsync(cancellationToken);
        var bookings = rows
            .Select(r => (r.StartDateTime, r.EndDateTime, People: r.Coming.Append(r.UserId).ToList()))
            .ToList();

        // Someone whose account is gone isn't anyone in, as on Who's in.
        var known = await identityService.GetDisplayNamesAsync(
            bookings.SelectMany(b => b.People).Distinct().ToList(), cancellationToken);
        var team = await CallerTeam.OfAsync(currentUser, accounts, cancellationToken);
        var office = OfficeWeek.Of(await db.OfficeHours.AsNoTracking().SingleAsync(cancellationToken));
        var sunday = days[^1].Date;
        var closed = await db.ClosedDays
            .AsNoTracking()
            .Where(d => d.Date >= monday && d.Date <= sunday)
            .Select(ClosedDayDto.Projection)
            .ToDictionaryAsync(d => d.Date, cancellationToken);

        var week = days
            .Select(day =>
            {
                var people = bookings
                    .Where(b => b.StartDateTime < day.End && b.EndDateTime > day.Start)
                    .SelectMany(b => b.People)
                    .Where(known.ContainsKey)
                    .ToHashSet();
                return new OfficeDayDto(
                    day.Date,
                    office.IsWorkday(day.Date.DayOfWeek),
                    people.Count,
                    people.Count(team.Contains),
                    people.Contains(me),
                    closed.GetValueOrDefault(day.Date));
            })
            .ToList();

        return new OfficeWeekDto(monday, zone.Id, currentUser.TeamId is not null, week);
    }
}
