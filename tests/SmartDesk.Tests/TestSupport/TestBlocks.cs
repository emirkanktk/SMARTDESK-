using Moq;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.ResourceBlocks.Commands.CreateResourceBlock;
using SmartDesk.Application.Features.ResourceBlocks.Common;

namespace SmartDesk.Tests.TestSupport;

// The block handler for tests that only block: cancellations and moves it makes (ADR-0038,
// ADR-0070) are pushed nowhere unless a test passes the notifiers, and nobody's account is
// known unless it passes the accounts.
public static class TestBlocks
{
    public static CreateResourceBlockCommandHandler Handler(
        IApplicationDbContext db,
        ICurrentUserService user,
        IReservationNotifier? notifier = null,
        IInboxNotifier? inbox = null,
        FakeIdentityService? names = null,
        IUserAccounts? accounts = null,
        TimeProvider? clock = null) =>
        new(
            db,
            user,
            names ?? new FakeIdentityService(),
            notifier ?? Mock.Of<IReservationNotifier>(),
            TestInvitations.For(db, user, notifier: inbox, identity: names),
            Moves(db, user, accounts, clock));

    public static BookingMoves Moves(
        IApplicationDbContext db, ICurrentUserService user, IUserAccounts? accounts = null, TimeProvider? clock = null) =>
        new(db, user, accounts ?? Mock.Of<IUserAccounts>(), clock ?? TimeProvider.System);
}
