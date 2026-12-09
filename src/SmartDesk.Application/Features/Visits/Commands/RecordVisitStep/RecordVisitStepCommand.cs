using FluentValidation;
using MediatR;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.Visits.Common;
using SmartDesk.Domain.Enums;

namespace SmartDesk.Application.Features.Visits.Commands.RecordVisitStep;

// The visitor has arrived, or left, as their host or an Admin at reception says (POST
// /api/visits/{id}/arrived and /left, ADR-0069): at any time, since they're the ones letting them
// in. An arrival an Admin records tells the host.
public sealed record RecordVisitStepCommand(Guid VisitId, VisitStep Step) : IRequest<VisitDto>;

public sealed class RecordVisitStepCommandValidator : AbstractValidator<RecordVisitStepCommand>
{
    public RecordVisitStepCommandValidator()
    {
        RuleFor(x => x.Step).IsInEnum();
    }
}

public sealed class RecordVisitStepCommandHandler(VisitSteps steps, ICurrentUserService currentUser)
    : IRequestHandler<RecordVisitStepCommand, VisitDto>
{
    public async Task<VisitDto> Handle(RecordVisitStepCommand request, CancellationToken cancellationToken)
    {
        var visit = await steps.FindForHostAsync(request.VisitId, cancellationToken);
        await steps.RecordAsync(visit, request.Step, currentUser.UserId, cancellationToken);
        return VisitDto.From(visit);
    }
}
