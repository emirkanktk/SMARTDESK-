using FluentValidation;
using MediatR;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.Visits.Common;
using SmartDesk.Application.Features.Visits.Queries.GetInvitation;
using SmartDesk.Application.Resources;
using SmartDesk.Domain.Enums;
using SmartDesk.Domain.Rules;

namespace SmartDesk.Application.Features.Visits.Commands.RecordInvitationStep;

// The visitor says they've arrived, or are leaving, with their own link (POST
// /api/visits/{id}/invitation/arrived and /left, ADR-0069). They may arrive from
// VisitRules.ArrivalOpensBefore their time until VisitRules.ArrivalClosesAfter it, and their host
// is told; leaving, once they've arrived. Saying it twice changes nothing.
public sealed record RecordInvitationStepCommand(Guid VisitId, string? Token, VisitStep Step) : IRequest<VisitInvitationDto>;

public sealed class RecordInvitationStepCommandValidator : AbstractValidator<RecordInvitationStepCommand>
{
    public RecordInvitationStepCommandValidator()
    {
        RuleFor(x => x.Step).IsInEnum();
    }
}

public sealed class RecordInvitationStepCommandHandler(VisitSteps steps, IIdentityService identityService, TimeProvider timeProvider)
    : IRequestHandler<RecordInvitationStepCommand, VisitInvitationDto>
{
    public async Task<VisitInvitationDto> Handle(RecordInvitationStepCommand request, CancellationToken cancellationToken)
    {
        var visit = await steps.FindForVisitorAsync(request.VisitId, request.Token, cancellationToken);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (request.Step == VisitStep.Arrived && visit.ArrivedAt is null && !VisitRules.ArrivalOpen(visit.ExpectedAt, now))
        {
            throw new ConflictException(now < VisitRules.ArrivalOpensAt(visit.ExpectedAt) ? Messages.Visit_TooEarly : Messages.Visit_TooLate)
            {
                Code = ConflictCodes.VisitClosed,
            };
        }

        await steps.RecordAsync(visit, request.Step, by: null, cancellationToken);
        return await GetInvitationQueryHandler.InvitationOf(visit, identityService, timeProvider, cancellationToken);
    }
}
