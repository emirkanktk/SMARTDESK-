using MediatR;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.Visits.Common;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Rules;

namespace SmartDesk.Application.Features.Visits.Queries.GetInvitation;

// What a visitor's own link shows them (GET /api/visits/{id}/invitation, ADR-0069), asked with
// the link's token rather than anyone's sign-in. A token that isn't the visit's is a 404.
public sealed record GetInvitationQuery(Guid VisitId, string? Token) : IRequest<VisitInvitationDto>;

public sealed class GetInvitationQueryHandler(VisitSteps steps, IIdentityService identityService, TimeProvider timeProvider)
    : IRequestHandler<GetInvitationQuery, VisitInvitationDto>
{
    public async Task<VisitInvitationDto> Handle(GetInvitationQuery request, CancellationToken cancellationToken)
    {
        var visit = await steps.FindForVisitorAsync(request.VisitId, request.Token, cancellationToken);
        return await InvitationOf(visit, identityService, timeProvider, cancellationToken);
    }

    public static async Task<VisitInvitationDto> InvitationOf(
        Visit visit, IIdentityService identityService, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var names = await identityService.GetDisplayNamesAsync([visit.HostUserId], cancellationToken);
        return new VisitInvitationDto(
            visit.VisitorName,
            visit.VisitorCompany,
            names.GetValueOrDefault(visit.HostUserId),
            visit.ExpectedAt,
            visit.Note,
            timeProvider.GetUtcNow().UtcDateTime,
            VisitRules.ArrivalOpensAt(visit.ExpectedAt),
            VisitRules.ArrivalClosesAt(visit.ExpectedAt),
            visit.ArrivedAt,
            visit.LeftAt);
    }
}
