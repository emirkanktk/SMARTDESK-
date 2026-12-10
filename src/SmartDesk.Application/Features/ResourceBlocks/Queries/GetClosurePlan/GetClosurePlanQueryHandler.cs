using MediatR;
using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Extensions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.ResourceBlocks.Common;
using SmartDesk.Application.Features.Resources.Common;
using SmartDesk.Domain.Entities;

namespace SmartDesk.Application.Features.ResourceBlocks.Queries.GetClosurePlan;

public sealed class GetClosurePlanQueryHandler(
    IApplicationDbContext db,
    ICurrentUserService currentUser,
    IIdentityService identityService,
    BookingMoves moves) : IRequestHandler<GetClosurePlanQuery, ClosurePlanDto>
{
    public async Task<ClosurePlanDto> Handle(GetClosurePlanQuery request, CancellationToken cancellationToken)
    {
        // Who may block it may see what blocking it would do (ADR-0022).
        var resource = await db.Resources
            .AsNoTracking()
            .UsableBy(currentUser)
            .Include(r => r.Teams)
            .Include(r => r.Features)
            .SingleOrDefaultAsync(r => r.Id == request.ResourceId, cancellationToken)
            ?? throw new NotFoundException(nameof(Resource), request.ResourceId);
        ResourceManagement.RequireManageable(resource, currentUser);

        var plan = await moves.PlanAsync(
            ClosedResource.Of(resource), request.StartDateTime.AsUtc(), request.EndDateTime.AsUtc(), cancellationToken);
        var names = plan.Count == 0
            ? new Dictionary<Guid, string>()
            : await identityService.GetDisplayNamesAsync(plan.Select(b => b.UserId).Distinct().ToList(), cancellationToken);
        return new ClosurePlanDto(plan.Select(b => b with { UserDisplayName = names.GetValueOrDefault(b.UserId) }).ToList());
    }
}
