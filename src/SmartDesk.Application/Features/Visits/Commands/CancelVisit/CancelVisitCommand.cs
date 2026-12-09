using MediatR;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.Visits.Common;
using SmartDesk.Application.Resources;

namespace SmartDesk.Application.Features.Visits.Commands.CancelVisit;

// Calls a visit off (DELETE /api/visits/{id}, its host or an Admin, ADR-0069): it's gone, and
// its link with it. One whose visitor has arrived happened, so it stays.
public sealed record CancelVisitCommand(Guid VisitId) : IRequest;

public sealed class CancelVisitCommandHandler(IApplicationDbContext db, VisitSteps steps)
    : IRequestHandler<CancelVisitCommand>
{
    public async Task Handle(CancelVisitCommand request, CancellationToken cancellationToken)
    {
        var visit = await steps.FindForHostAsync(request.VisitId, cancellationToken);
        if (visit.ArrivedAt is not null)
        {
            throw new ConflictException(Messages.Visit_AlreadyArrived) { Code = ConflictCodes.VisitArrived };
        }

        db.Visits.Remove(visit);
        await db.SaveChangesAsync(cancellationToken);
    }
}
