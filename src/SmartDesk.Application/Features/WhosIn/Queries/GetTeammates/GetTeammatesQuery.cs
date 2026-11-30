using MediatR;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.WhosIn.Common;

namespace SmartDesk.Application.Features.WhosIn.Queries.GetTeammates;

// The others in the caller's team (GET /api/whos-in/teammates, ADR-0066), for the floor plan to
// colour their bookings as the team's: their ids, which the bookings it shows already carry with
// their names. Empty for an Admin, an Employee outside any team, or a Manager with nobody in it.
public sealed record GetTeammatesQuery : IRequest<TeammatesDto>;

public sealed record TeammatesDto(IReadOnlyList<Guid> UserIds);

public sealed class GetTeammatesQueryHandler(ICurrentUserService currentUser, IUserAccounts accounts)
    : IRequestHandler<GetTeammatesQuery, TeammatesDto>
{
    public async Task<TeammatesDto> Handle(GetTeammatesQuery request, CancellationToken cancellationToken)
    {
        var me = currentUser.UserId ?? throw new UnauthorizedException();
        var team = await CallerTeam.OfAsync(currentUser, accounts, cancellationToken);
        return new TeammatesDto(team.Where(id => id != me).Order().ToList());
    }
}
