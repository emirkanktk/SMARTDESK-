using FluentAssertions;
using Moq;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Common.Models;
using SmartDesk.Application.Features.WhosIn.Queries.GetTeammates;
using SmartDesk.Domain.Constants;
using SmartDesk.Domain.Enums;
using SmartDesk.Tests.TestSupport;

namespace SmartDesk.Tests.WhosIn;

// The others in the caller's team (ADR-0066), whose bookings the floor plan colours as the
// team's: the same team Who's in marks (ADR-0063), without the caller.
public sealed class GetTeammatesQueryHandlerTests
{
    private readonly Guid _zeynep = Guid.NewGuid();
    private readonly Guid _ayse = Guid.NewGuid();
    private readonly Guid _mehmet = Guid.NewGuid();
    private readonly Guid _waiting = Guid.NewGuid();
    private readonly Guid _okan = Guid.NewGuid();
    private readonly Guid _okansEmployee = Guid.NewGuid();
    private readonly Mock<IUserAccounts> _accounts = new();
    private readonly List<UserAccount> _people;

    public GetTeammatesQueryHandlerTests()
    {
        _people =
        [
            Person(_zeynep, Roles.Manager),
            Person(_ayse, Roles.Employee, _zeynep),
            Person(_mehmet, Roles.Employee, _zeynep),
            Person(_waiting, Roles.Employee, _zeynep, AccountStatus.PendingApproval),
            Person(_okan, Roles.Manager),
            Person(_okansEmployee, Roles.Employee, _okan),
        ];
        _accounts
            .Setup(a => a.ListAsync(It.IsAny<UserFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((UserFilter filter, CancellationToken _) => _people
                .Where(p => (filter.Status is null || p.Status == filter.Status) && (filter.ManagerId is null || p.ManagerId == filter.ManagerId))
                .ToList());
    }

    private Task<TeammatesDto> TeammatesAsync(ICurrentUserService caller) =>
        new GetTeammatesQueryHandler(caller, _accounts.Object).Handle(new GetTeammatesQuery(), CancellationToken.None);

    private static UserAccount Person(Guid id, string role, Guid? managerId = null, AccountStatus status = AccountStatus.Active) =>
        new(id, "First", "Last", $"{id:N}@company.example", role, status, managerId, null, DateTime.UtcNow, 0);

    [Fact]
    public async Task An_employee_s_teammates_are_their_manager_and_the_others_who_can_sign_in()
    {
        var teammates = await TeammatesAsync(new FakeCurrentUser(_ayse, Roles.Employee) { TeamId = _zeynep });

        teammates.UserIds.Should().BeEquivalentTo([_zeynep, _mehmet]);
        teammates.UserIds.Should().BeInAscendingOrder();
    }

    [Fact]
    public async Task A_manager_s_teammates_are_the_employees_in_their_team()
    {
        (await TeammatesAsync(new FakeCurrentUser(_zeynep, Roles.Manager) { TeamId = _zeynep }))
            .UserIds.Should().BeEquivalentTo([_ayse, _mehmet]);
        (await TeammatesAsync(new FakeCurrentUser(_okan, Roles.Manager) { TeamId = _okan }))
            .UserIds.Should().Equal(_okansEmployee);
    }

    [Fact]
    public async Task Nobody_for_an_admin_or_an_employee_outside_any_team()
    {
        (await TeammatesAsync(new FakeCurrentUser(Guid.NewGuid(), Roles.Admin))).UserIds.Should().BeEmpty();
        (await TeammatesAsync(new FakeCurrentUser(Guid.NewGuid(), Roles.Employee))).UserIds.Should().BeEmpty();
        _accounts.Verify(a => a.ListAsync(It.IsAny<UserFilter>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Someone_not_signed_in_is_refused()
    {
        var act = () => TeammatesAsync(new FakeCurrentUser(null));

        await act.Should().ThrowAsync<UnauthorizedException>();
    }
}
