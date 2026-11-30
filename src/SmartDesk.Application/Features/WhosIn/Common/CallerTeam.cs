using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Common.Models;
using SmartDesk.Domain.Enums;

namespace SmartDesk.Application.Features.WhosIn.Common;

// The caller's team (ADR-0020) as Who's in marks it (ADR-0063) and the floor plan colours it
// (ADR-0066): its Manager and the Employees in it who can sign in, the caller included. Nobody
// for an Admin, or an Employee outside any team.
internal static class CallerTeam
{
    public static async Task<IReadOnlySet<Guid>> OfAsync(
        ICurrentUserService currentUser,
        IUserAccounts accounts,
        CancellationToken cancellationToken)
    {
        if (currentUser.TeamId is not { } team)
        {
            return new HashSet<Guid>();
        }

        var members = await accounts.ListAsync(new UserFilter(Status: AccountStatus.Active, ManagerId: team), cancellationToken);
        return members.Select(m => m.Id).Append(team).ToHashSet();
    }
}
