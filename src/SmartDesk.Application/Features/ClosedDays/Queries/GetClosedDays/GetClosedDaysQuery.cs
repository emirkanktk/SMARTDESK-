using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.BookingRules.Common;
using SmartDesk.Application.Features.ClosedDays.Common;
using SmartDesk.Application.Resources;

namespace SmartDesk.Application.Features.ClosedDays.Queries.GetClosedDays;

// The days the office is closed (GET /api/closed-days, anyone signed in, ADR-0071), earliest
// first: from From - the office's today when left out - to To, or on to the last.
public sealed record GetClosedDaysQuery(DateOnly? From = null, DateOnly? To = null) : IRequest<IReadOnlyList<ClosedDayDto>>;

public sealed class GetClosedDaysQueryValidator : AbstractValidator<GetClosedDaysQuery>
{
    public GetClosedDaysQueryValidator()
    {
        RuleFor(x => x.From)
            .Must(InRange)
            .WithMessage(_ => Messages.Validation_DayOutOfRange);
        RuleFor(x => x.To)
            .Cascade(CascadeMode.Stop)
            .Must(InRange)
            .WithMessage(_ => Messages.Validation_DayOutOfRange)
            .Must((query, to) => to is null || query.From is null || to >= query.From)
            .WithMessage(_ => Messages.Reports_ToOnOrAfterFrom);
    }

    private static bool InRange(DateOnly? date) => date is null || date.Value.Year is >= 2000 and <= 2100;
}

public sealed class GetClosedDaysQueryHandler(IApplicationDbContext db, TimeProvider timeProvider)
    : IRequestHandler<GetClosedDaysQuery, IReadOnlyList<ClosedDayDto>>
{
    public async Task<IReadOnlyList<ClosedDayDto>> Handle(GetClosedDaysQuery request, CancellationToken cancellationToken)
    {
        var from = request.From ?? await OfficeWeeks.TodayAsync(db, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        var query = db.ClosedDays.AsNoTracking().Where(d => d.Date >= from);
        if (request.To is { } to)
        {
            query = query.Where(d => d.Date <= to);
        }

        return await query.OrderBy(d => d.Date).Select(ClosedDayDto.Projection).ToListAsync(cancellationToken);
    }
}
