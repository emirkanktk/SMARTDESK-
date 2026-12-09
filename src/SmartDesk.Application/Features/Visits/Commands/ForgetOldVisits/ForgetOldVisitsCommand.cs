using MediatR;
using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Domain.Rules;

namespace SmartDesk.Application.Features.Visits.Commands.ForgetOldVisits;

// Lets go of the visits VisitRules.KeptFor past their time, and their visitors' names with them
// (ADR-0069). Run by a background job; returns how many went.
public sealed record ForgetOldVisitsCommand : IRequest<int>;

public sealed class ForgetOldVisitsCommandHandler(IApplicationDbContext db, TimeProvider timeProvider)
    : IRequestHandler<ForgetOldVisitsCommand, int>
{
    public Task<int> Handle(ForgetOldVisitsCommand request, CancellationToken cancellationToken)
    {
        var before = timeProvider.GetUtcNow().UtcDateTime - VisitRules.KeptFor;
        return db.Visits.Where(v => v.ExpectedAt < before).ExecuteDeleteAsync(cancellationToken);
    }
}
