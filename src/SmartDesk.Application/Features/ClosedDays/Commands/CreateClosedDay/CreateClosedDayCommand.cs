using FluentValidation;
using MediatR;
using SmartDesk.Application.Features.ClosedDays.Common;
using SmartDesk.Domain.Entities;

namespace SmartDesk.Application.Features.ClosedDays.Commands.CreateClosedDay;

// Closes the office on a day (POST /api/closed-days, Admin, ADR-0071) - today, for a closing
// that can't wait, to ClosedDayRules.MaxDaysAhead on: all day, or from ClosesAt on. Nothing can be
// booked for the time it's shut, of any kind of resource. CancelReservations: the bookings it
// runs into are cancelled, or cut short when they start before it shuts, and everyone on them is
// told why (GET /api/closed-days/plan shows them first). Without it, they're a 409.
public sealed record CreateClosedDayCommand(
    DateOnly Date,
    string Name,
    TimeOnly? ClosesAt = null,
    bool CancelReservations = false) : IRequest<ClosedDayDto>;

public sealed class CreateClosedDayCommandValidator : AbstractValidator<CreateClosedDayCommand>
{
    public CreateClosedDayCommandValidator()
    {
        RuleFor(x => x.Name).ValidName();
        RuleFor(x => x.ClosesAt).ValidClosingTime();
    }
}

public sealed class CreateClosedDayCommandHandler(OfficeClosing closing) : IRequestHandler<CreateClosedDayCommand, ClosedDayDto>
{
    public async Task<ClosedDayDto> Handle(CreateClosedDayCommand request, CancellationToken cancellationToken)
    {
        OfficeClosing.EnsureCanClose(request.Date, await closing.TodayAsync(cancellationToken));
        var day = new ClosedDay { Date = request.Date, Name = request.Name.Trim(), ClosesAt = request.ClosesAt };
        await closing.CloseAsync([day], request.CancelReservations, cancellationToken);
        return ClosedDayDto.From(day);
    }
}
