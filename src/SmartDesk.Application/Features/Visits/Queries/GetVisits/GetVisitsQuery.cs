using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Extensions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.Visits.Common;
using SmartDesk.Application.Resources;

namespace SmartDesk.Application.Features.Visits.Queries.GetVisits;

// The caller's own visitors (GET /api/visits/mine, ADR-0069): every visit of theirs still kept,
// the past month's and those to come, the latest first - so that a host with a busy month, a
// receptionist registering everyone's, never has those to come cut off by the past ones.
public sealed record GetMyVisitsQuery : IRequest<IReadOnlyList<VisitDto>>;

// Everyone's visitors on a day, for reception (GET /api/visits?date=&timeZone=, Admin), by time
// and with their hosts' names. The day is a local one in TimeZone, the browser's, or UTC's when
// it's left out; Date is today there when it's left out.
public sealed record GetVisitsOnDayQuery(DateOnly? Date = null, string? TimeZone = null) : IRequest<IReadOnlyList<VisitDto>>;

public sealed class GetVisitsOnDayQueryValidator : AbstractValidator<GetVisitsOnDayQuery>
{
    public GetVisitsOnDayQueryValidator()
    {
        RuleFor(x => x.TimeZone)
            .Must(id => TimeZoneInfo.TryFindSystemTimeZoneById(id!, out _))
            .When(x => !string.IsNullOrWhiteSpace(x.TimeZone))
            .WithMessage(_ => Messages.Validation_UnknownTimeZone);
        RuleFor(x => x.Date)
            .Must(date => date is null || date.Value.Year is >= 2000 and <= 2100)
            .WithMessage(_ => Messages.Validation_DayOutOfRange);
    }
}

public sealed class GetVisitsQueryHandler(
    IApplicationDbContext db,
    ICurrentUserService currentUser,
    IIdentityService identityService,
    TimeProvider timeProvider)
    : IRequestHandler<GetMyVisitsQuery, IReadOnlyList<VisitDto>>,
      IRequestHandler<GetVisitsOnDayQuery, IReadOnlyList<VisitDto>>
{
    // More than anyone's month of visitors, or an office's day of them.
    public const int MaxListed = 200;

    public async Task<IReadOnlyList<VisitDto>> Handle(GetMyVisitsQuery request, CancellationToken cancellationToken)
    {
        var me = currentUser.UserId ?? throw new UnauthorizedException();
        return await db.Visits
            .AsNoTracking()
            .Where(v => v.HostUserId == me)
            .OrderByDescending(v => v.ExpectedAt)
            .Take(MaxListed)
            .Select(VisitDto.Projection)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<VisitDto>> Handle(GetVisitsOnDayQuery request, CancellationToken cancellationToken)
    {
        var zone = string.IsNullOrWhiteSpace(request.TimeZone)
            ? TimeZoneInfo.Utc
            : TimeZoneInfo.FindSystemTimeZoneById(request.TimeZone);
        var date = request.Date
            ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(timeProvider.GetUtcNow().UtcDateTime, zone));
        var dayStart = zone.LocalToUtc(date.ToDateTime(TimeOnly.MinValue));
        var dayEnd = zone.LocalToUtc(date.AddDays(1).ToDateTime(TimeOnly.MinValue));

        var visits = await db.Visits
            .AsNoTracking()
            .Where(v => v.ExpectedAt >= dayStart && v.ExpectedAt < dayEnd)
            .OrderBy(v => v.ExpectedAt)
            .Take(MaxListed)
            .Select(VisitDto.Projection)
            .ToListAsync(cancellationToken);
        return await VisitDto.WithHostsAsync(visits, identityService, cancellationToken);
    }
}
