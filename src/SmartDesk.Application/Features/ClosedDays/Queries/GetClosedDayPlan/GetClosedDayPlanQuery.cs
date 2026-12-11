using FluentValidation;
using MediatR;
using SmartDesk.Application.Features.ClosedDays.Common;
using SmartDesk.Domain.Entities;

namespace SmartDesk.Application.Features.ClosedDays.Queries.GetClosedDayPlan;

// What closing the office on Date - all day, or from ClosesAt on - would do to the bookings it
// runs into (GET /api/closed-days/plan, Admin, ADR-0071): the closing screen shows them before
// the Admin decides.
public sealed record GetClosedDayPlanQuery(DateOnly Date, TimeOnly? ClosesAt = null) : IRequest<ClosedDayPlanDto>;

// The day as its own closing takes it: a plan for a day that couldn't be closed would answer
// nothing.
public sealed class GetClosedDayPlanQueryValidator : AbstractValidator<GetClosedDayPlanQuery>
{
    public GetClosedDayPlanQueryValidator()
    {
        RuleFor(x => x.ClosesAt).ValidClosingTime();
    }
}

public sealed class GetClosedDayPlanQueryHandler(OfficeClosing closing) : IRequestHandler<GetClosedDayPlanQuery, ClosedDayPlanDto>
{
    public async Task<ClosedDayPlanDto> Handle(GetClosedDayPlanQuery request, CancellationToken cancellationToken)
    {
        OfficeClosing.EnsureCanClose(request.Date, await closing.TodayAsync(cancellationToken));
        var day = new ClosedDay { Date = request.Date, ClosesAt = request.ClosesAt };
        return new ClosedDayPlanDto(await closing.PlanAsync([day], cancellationToken));
    }
}
