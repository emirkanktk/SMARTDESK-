using MediatR;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.Visits.Common;
using SmartDesk.Domain.Rules;

namespace SmartDesk.Application.Features.Visits.Commands.NewVisitLink;

// A new link for a visitor (POST /api/visits/{id}/link, its host or an Admin, ADR-0069), when
// the one they were given is lost: shown this once, and the old one stops working.
public sealed record NewVisitLinkCommand(Guid VisitId) : IRequest<NewVisitDto>;

public sealed class NewVisitLinkCommandHandler(IApplicationDbContext db, VisitSteps steps, IFrontendLinks links)
    : IRequestHandler<NewVisitLinkCommand, NewVisitDto>
{
    public async Task<NewVisitDto> Handle(NewVisitLinkCommand request, CancellationToken cancellationToken)
    {
        var visit = await steps.FindForHostAsync(request.VisitId, cancellationToken);
        var token = VisitRules.NewToken();
        visit.TokenHash = VisitRules.HashToken(token);
        await db.SaveChangesAsync(cancellationToken);

        return new NewVisitDto(VisitDto.From(visit), links.Visit(visit.Id, token));
    }
}
