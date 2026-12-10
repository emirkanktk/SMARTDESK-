using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Moq;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Common.Models;
using SmartDesk.Application.Features.Inbox.Common;
using SmartDesk.Application.Features.Reservations.Common;
using SmartDesk.Application.Features.ResourceBlocks.Commands.CreateResourceBlock;
using SmartDesk.Application.Features.ResourceBlocks.Common;
using SmartDesk.Application.Features.ResourceBlocks.Queries.GetClosurePlan;
using SmartDesk.Domain.Constants;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;
using SmartDesk.Infrastructure.Persistence.Seed;
using SmartDesk.Tests.TestSupport;

namespace SmartDesk.Tests.ResourceBlocks;

// A closed resource's bookings move to one like it instead of being cancelled (ADR-0070):
// planned first - where each could go, and where it would - then moved as asked when the block
// is saved, with everyone on them told where and why.
public sealed class BlockMovesBookingsTests : IDisposable
{
    // Thursday 10 December 2026, 08:00; the bookings are later that day.
    private static readonly DateTime Day = new(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc);
    private static readonly FakeCurrentUser Admin = new(Guid.NewGuid(), Roles.Admin);
    private static readonly Guid Ayse = Guid.NewGuid();
    private static readonly Guid Mehmet = Guid.NewGuid();
    private static readonly Guid Zeynep = Guid.NewGuid();
    private static readonly Dictionary<Guid, string> Names = new() { [Ayse] = "Ayşe Yılmaz", [Zeynep] = "Zeynep Kaya" };

    private readonly SqliteTestDatabase _database = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(Day.AddHours(8)));
    private readonly Mock<IReservationNotifier> _notifier = new();
    private readonly Mock<IInboxNotifier> _inbox = new();
    private readonly Mock<IUserAccounts> _accounts = new();

    public void Dispose() => _database.Dispose();

    private static DateTime At(double hour) => Day.AddHours(hour);

    private async Task<Resource> PlaceAsync(
        string name,
        int capacity,
        string location = "2nd Floor",
        Guid? typeId = null,
        ResourceStatus status = ResourceStatus.Active,
        bool checkIn = false,
        Guid? team = null,
        params string[] features)
    {
        await using var context = _database.CreateContext();
        var resource = new Resource
        {
            Name = name,
            ResourceTypeId = typeId ?? ResourceTypeSeedData.MeetingRoomId,
            Capacity = capacity,
            Location = location,
            Status = status,
            CheckInRequired = checkIn,
            Features = features.Select(f => new ResourceFeature { Name = f }).ToList(),
            Teams = team is { } teamId ? [new ResourceTeam { TeamId = teamId }] : [],
        };
        context.Resources.Add(resource);
        await context.SaveChangesAsync();
        return resource;
    }

    private async Task InviteAsync(Guid reservationId, params Guid[] people)
    {
        await using var context = _database.CreateContext();
        context.ReservationAttendees.AddRange(people.Select(id => new ReservationAttendee
        {
            ReservationId = reservationId,
            UserId = id,
            Response = AttendeeResponse.Accepted,
            RespondedAt = At(7),
        }));
        await context.SaveChangesAsync();
    }

    private void Knows(Guid id, Guid? managerId, string role = Roles.Employee) =>
        _accounts
            .Setup(a => a.FindAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserAccount(id, "First", "Last", $"{id:N}@example.com", role, AccountStatus.Active, managerId, null, Day, 0));

    private async Task<ClosurePlanDto> PlanAsync(Guid resourceId, double from, double to, ICurrentUserService? by = null)
    {
        await using var context = _database.CreateContext();
        var user = by ?? Admin;
        return await new GetClosurePlanQueryHandler(context, user, new FakeIdentityService(Names), TestBlocks.Moves(context, user, _accounts.Object, _clock))
            .Handle(new GetClosurePlanQuery(resourceId, At(from), At(to)), CancellationToken.None);
    }

    private async Task BlockAsync(
        Guid resourceId, double from, double to, IReadOnlyList<BookingMove>? moves, bool cancel = false, ICurrentUserService? by = null)
    {
        await using var context = _database.CreateContext();
        await TestBlocks.Handler(context, by ?? Admin, _notifier.Object, _inbox.Object, accounts: _accounts.Object, clock: _clock)
            .Handle(new CreateResourceBlockCommand(resourceId, At(from), At(to), " TV: the screen flickers ", cancel, moves), CancellationToken.None);
    }

    private async Task<Reservation> ReadAsync(Guid id)
    {
        await using var context = _database.CreateContext();
        return await context.Reservations.AsNoTracking().Include(r => r.Attendees).SingleAsync(r => r.Id == id);
    }

    [Fact]
    public async Task Each_booking_is_offered_the_free_places_most_like_the_closed_one_that_fit_everyone_on_it()
    {
        var closed = await PlaceAsync("Meeting Room C", 6, features: ["TV", "Whiteboard"]);
        var board = await PlaceAsync("Board Room", 16, "5th Floor", features: ["TV", "Whiteboard"]);
        var studio = await PlaceAsync("Studio", 12, "3rd Floor", features: ["whiteboard"]);
        var a = await PlaceAsync("Meeting Room A", 8);
        var d = await PlaceAsync("Meeting Room D", 10);
        var b = await PlaceAsync("Meeting Room B", 4);
        await PlaceAsync("Focus Room", 2);
        await PlaceAsync("Old Room", 8, status: ResourceStatus.Maintenance);
        await PlaceAsync("Desk 3-01", 8, typeId: ResourceTypeSeedData.DeskId);
        var busy = await PlaceAsync("Busy Room", 8);
        var blocked = await PlaceAsync("Blocked Room", 8);
        await _database.AddReservationAsync(busy.Id, At(10.5), At(11.5));
        await _database.AddBlockAsync(blocked.Id, At(9), At(12));
        var meeting = await _database.AddReservationAsync(closed.Id, At(10), At(11), userId: Ayse);
        await InviteAsync(meeting.Id, Mehmet, Zeynep);

        var plan = await PlanAsync(closed.Id, 9, 18);

        var booking = plan.Bookings.Should().ContainSingle().Subject;
        booking.ReservationId.Should().Be(meeting.Id);
        booking.UserDisplayName.Should().Be("Ayşe Yılmaz");
        booking.People.Should().Be(3);
        booking.UnderWay.Should().BeFalse();
        booking.MoveTo.Should().Be(board.Id);
        booking.Options.Select(o => o.Id).Should().Equal(board.Id, studio.Id, a.Id, d.Id, b.Id);
        booking.Options[0].MissingFeatures.Should().BeEmpty();
        booking.Options[1].MissingFeatures.Should().Equal("TV");
        booking.Options[2].MissingFeatures.Should().Equal("TV", "Whiteboard");
        booking.Options[2].Location.Should().Be("2nd Floor");
    }

    [Fact]
    public async Task A_booking_under_way_goes_nowhere_and_the_rest_come_earliest_first()
    {
        var closed = await PlaceAsync("Meeting Room C", 6);
        var a = await PlaceAsync("Meeting Room A", 8);
        var later = await _database.AddReservationAsync(closed.Id, At(13), At(14), userId: Zeynep);
        var running = await _database.AddReservationAsync(closed.Id, At(7), At(9), userId: Ayse);

        var plan = await PlanAsync(closed.Id, 8, 18);

        plan.Bookings.Select(b => b.ReservationId).Should().Equal(running.Id, later.Id);
        plan.Bookings[0].Should().Match<PlannedBookingDto>(b => b.UnderWay && b.MoveTo == null && b.Options.Count == 0);
        plan.Bookings[1].MoveTo.Should().Be(a.Id);
    }

    [Fact]
    public async Task The_dates_of_a_repeating_booking_stay_together_where_they_can()
    {
        var closed = await PlaceAsync("Meeting Room C", 6);
        var a = await PlaceAsync("Meeting Room A", 8);
        var d = await PlaceAsync("Meeting Room D", 10);
        var series = new ReservationSeries
        {
            Id = Guid.NewGuid(),
            UserId = Ayse,
            Frequency = RecurrenceFrequency.Daily,
            Interval = 1,
            Until = new DateOnly(2026, 12, 11),
            TimeZone = "Europe/Istanbul",
            CreatedAt = Day,
        };
        var first = await _database.AddReservationAsync(closed.Id, At(10), At(11), userId: Ayse);
        var second = await _database.AddReservationAsync(closed.Id, At(34), At(35), userId: Ayse);
        await using (var context = _database.CreateContext())
        {
            context.ReservationSeries.Add(series);
            await context.SaveChangesAsync();
            await context.Reservations.Where(r => r.Id == first.Id || r.Id == second.Id)
                .ExecuteUpdateAsync(r => r.SetProperty(x => x.SeriesId, series.Id));
        }

        // Meeting Room A is taken on the first date only, so that one goes to Meeting Room D.
        await _database.AddReservationAsync(a.Id, At(10), At(11));

        var plan = await PlanAsync(closed.Id, 9, 36);

        plan.Bookings[0].MoveTo.Should().Be(d.Id);
        plan.Bookings[1].Options[0].Id.Should().Be(a.Id, "it's the best place for the second date on its own");
        plan.Bookings[1].MoveTo.Should().Be(d.Id);
    }

    [Fact]
    public async Task A_teams_place_is_offered_only_when_everyone_on_the_booking_may_use_it()
    {
        var team = Guid.NewGuid();
        Knows(Ayse, managerId: team);
        Knows(Mehmet, managerId: Guid.NewGuid());
        var closed = await PlaceAsync("Meeting Room C", 6);
        var teamRoom = await PlaceAsync("Team Room", 6, team: team);
        var shared = await PlaceAsync("Board Room", 16, "5th Floor");
        var alone = await _database.AddReservationAsync(closed.Id, At(10), At(11), userId: Ayse);
        var withMehmet = await _database.AddReservationAsync(closed.Id, At(13), At(14), userId: Ayse);
        await InviteAsync(withMehmet.Id, Mehmet);

        var plan = await PlanAsync(closed.Id, 9, 18);

        plan.Bookings.Single(b => b.ReservationId == alone.Id).Options.Select(o => o.Id).Should().Equal(teamRoom.Id, shared.Id);
        plan.Bookings.Single(b => b.ReservationId == withMehmet.Id).Options.Select(o => o.Id).Should().Equal(shared.Id);
    }

    [Fact]
    public async Task Saved_the_bookings_move_where_asked_and_keep_the_rest_and_everyone_is_told()
    {
        var closed = await PlaceAsync("Meeting Room C", 6);
        var a = await PlaceAsync("Meeting Room A", 8, checkIn: true);
        await PlaceAsync("Meeting Room B", 4);
        var meeting = await _database.AddReservationAsync(closed.Id, At(10), At(11), userId: Ayse);
        await InviteAsync(meeting.Id, Mehmet);
        var other = await _database.AddReservationAsync(closed.Id, At(14), At(15), userId: Zeynep);
        await using (var context = _database.CreateContext())
        {
            await context.Reservations.Where(r => r.Id == meeting.Id).ExecuteUpdateAsync(r => r
                .SetProperty(x => x.Note, "Sprint planning")
                .SetProperty(x => x.CheckedInAt, At(7.9))
                .SetProperty(x => x.CheckedInByUserId, Ayse));
        }

        await BlockAsync(closed.Id, 9, 18, [new BookingMove(meeting.Id, a.Id)], cancel: true);

        var moved = await ReadAsync(meeting.Id);
        moved.ResourceId.Should().Be(a.Id);
        moved.Should().Match<Reservation>(r => r.Status == ReservationStatus.Confirmed
            && r.StartDateTime == At(10) && r.EndDateTime == At(11) && r.Note == "Sprint planning" && r.UserId == Ayse);
        moved.CheckInRequired.Should().BeTrue("Meeting Room A's door asks for one");
        moved.CheckedInAt.Should().BeNull("that check-in was at the old door");
        moved.Attendees.Should().ContainSingle(x => x.UserId == Mehmet && x.Response == AttendeeResponse.Accepted);
        (await ReadAsync(other.Id)).Status.Should().Be(ReservationStatus.Cancelled);

        await using var verify = _database.CreateContext();
        (await verify.ResourceBlocks.SingleAsync()).Reason.Should().Be("TV: the screen flickers");
        var messages = await verify.InboxMessages.AsNoTracking().ToListAsync();
        messages.Where(m => m.Kind == InboxMessageKind.MovedByBlock).Select(m => m.RecipientId).Should().BeEquivalentTo([Ayse, Mehmet]);
        messages.Where(m => m.Kind == InboxMessageKind.MovedByBlock).Should().OnlyContain(m =>
            m.ResourceName == "Meeting Room A"
            && m.FormerResourceName == "Meeting Room C"
            && m.Reason == "TV: the screen flickers"
            && m.SenderId == Admin.UserId
            && m.ReservationId == meeting.Id
            && m.StartDateTime == At(10));
        messages.Should().ContainSingle(m => m.Kind == InboxMessageKind.CancelledByBlock && m.RecipientId == Zeynep && m.FormerResourceName == null);
        _notifier.Verify(
            n => n.ReservationUpdatedAsync(It.Is<ReservationDto>(r => r.Id == meeting.Id && r.ResourceId == a.Id), It.IsAny<CancellationToken>()),
            Times.Once);
        _notifier.Verify(
            n => n.ReservationCancelledAsync(It.Is<ReservationDto>(r => r.Id == other.Id), It.IsAny<CancellationToken>()),
            Times.Once);
        _inbox.Verify(
            n => n.MessagesSentAsync(
                It.Is<IReadOnlyList<InboxMessageDto>>(m => m.Count == 3 && m.Any(x => x.FormerResourceName == "Meeting Room C")),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Every_booking_moved_nothing_needs_cancelling_and_one_left_behind_unasked_is_a_conflict()
    {
        var closed = await PlaceAsync("Meeting Room C", 6);
        var a = await PlaceAsync("Meeting Room A", 8);
        var first = await _database.AddReservationAsync(closed.Id, At(10), At(11), userId: Ayse);
        var second = await _database.AddReservationAsync(closed.Id, At(14), At(15), userId: Zeynep);

        (await FluentActions.Awaiting(() => BlockAsync(closed.Id, 9, 18, [new BookingMove(first.Id, a.Id)]))
                .Should().ThrowAsync<ConflictException>())
            .Which.Should().Match<ConflictException>(e => e.Code == ConflictCodes.BlockOverlapsReservations && e.Message.StartsWith("1 "));
        (await ReadAsync(first.Id)).ResourceId.Should().Be(closed.Id, "nothing happens unless all of it does");

        await BlockAsync(closed.Id, 9, 18, [new BookingMove(first.Id, a.Id), new BookingMove(second.Id, a.Id)]);

        (await ReadAsync(first.Id)).ResourceId.Should().Be(a.Id);
        (await ReadAsync(second.Id)).ResourceId.Should().Be(a.Id);
    }

    [Fact]
    public async Task A_place_taken_since_the_plan_is_a_conflict_and_nothing_changes()
    {
        var closed = await PlaceAsync("Meeting Room C", 6);
        var a = await PlaceAsync("Meeting Room A", 8);
        var meeting = await _database.AddReservationAsync(closed.Id, At(10), At(11), userId: Ayse);
        (await PlanAsync(closed.Id, 9, 18)).Bookings.Single().MoveTo.Should().Be(a.Id);
        await _database.AddReservationAsync(a.Id, At(10.5), At(11.5));

        var act = () => BlockAsync(closed.Id, 9, 18, [new BookingMove(meeting.Id, a.Id)], cancel: true);

        (await act.Should().ThrowAsync<ConflictException>())
            .Which.Should().Match<ConflictException>(e => e.Code == ConflictCodes.BlockMoveUnavailable && e.Message.Contains("Meeting Room A"));
        (await ReadAsync(meeting.Id)).Should().Match<Reservation>(r => r.ResourceId == closed.Id && r.Status == ReservationStatus.Confirmed);
        await using var context = _database.CreateContext();
        (await context.ResourceBlocks.CountAsync()).Should().Be(0);
        (await context.InboxMessages.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task A_booking_that_started_since_the_plan_can_no_longer_move()
    {
        var closed = await PlaceAsync("Meeting Room C", 6);
        var a = await PlaceAsync("Meeting Room A", 8);
        var meeting = await _database.AddReservationAsync(closed.Id, At(10), At(11), userId: Ayse);
        _clock.SetUtcNow(new DateTimeOffset(At(10.1)));

        var act = () => BlockAsync(closed.Id, 10.1, 18, [new BookingMove(meeting.Id, a.Id)], cancel: true);

        (await act.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(ConflictCodes.BlockMoveUnavailable);
    }

    [Fact]
    public async Task A_move_of_a_booking_gone_from_the_window_since_is_left_out()
    {
        var closed = await PlaceAsync("Meeting Room C", 6);
        var a = await PlaceAsync("Meeting Room A", 8);
        var meeting = await _database.AddReservationAsync(closed.Id, At(10), At(11), userId: Ayse);
        await using (var context = _database.CreateContext())
        {
            await context.Reservations.Where(r => r.Id == meeting.Id)
                .ExecuteUpdateAsync(r => r.SetProperty(x => x.Status, ReservationStatus.Cancelled));
        }

        await BlockAsync(closed.Id, 9, 18, [new BookingMove(meeting.Id, a.Id)]);

        (await ReadAsync(meeting.Id)).ResourceId.Should().Be(closed.Id);
        await using var verify = _database.CreateContext();
        (await verify.ResourceBlocks.CountAsync()).Should().Be(1);
        (await verify.InboxMessages.CountAsync()).Should().Be(0);
        _notifier.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task A_manager_moves_bookings_only_to_places_their_team_may_use()
    {
        var manager = new FakeCurrentUser(Zeynep, Roles.Manager) { TeamId = Zeynep };
        Knows(Ayse, managerId: Zeynep);
        var closed = await PlaceAsync("Studio", 6, team: Zeynep);
        var ours = await PlaceAsync("Team Room", 6, team: Zeynep);
        var theirs = await PlaceAsync("Other Team Room", 6, team: Guid.NewGuid());
        var meeting = await _database.AddReservationAsync(closed.Id, At(10), At(11), userId: Ayse);

        (await PlanAsync(closed.Id, 9, 18, manager)).Bookings.Single().Options.Select(o => o.Id).Should().Equal(ours.Id);
        await FluentActions.Awaiting(() => BlockAsync(closed.Id, 9, 18, [new BookingMove(meeting.Id, theirs.Id)], by: manager))
            .Should().ThrowAsync<NotFoundException>();
        await BlockAsync(closed.Id, 9, 18, [new BookingMove(meeting.Id, ours.Id)], by: manager);

        (await ReadAsync(meeting.Id)).ResourceId.Should().Be(ours.Id);
    }

    [Fact]
    public async Task Whoever_closes_it_is_not_told_about_their_own_booking_moving()
    {
        var closed = await PlaceAsync("Meeting Room C", 6);
        var a = await PlaceAsync("Meeting Room A", 8);
        var own = await _database.AddReservationAsync(closed.Id, At(10), At(11), userId: Admin.UserId);

        await BlockAsync(closed.Id, 9, 18, [new BookingMove(own.Id, a.Id)]);

        (await ReadAsync(own.Id)).ResourceId.Should().Be(a.Id);
        await using var context = _database.CreateContext();
        (await context.InboxMessages.CountAsync()).Should().Be(0);
    }

    [Fact]
    public void Each_booking_moves_once_and_never_to_the_resource_being_closed()
    {
        var validator = new CreateResourceBlockCommandValidator(_clock);
        var room = Guid.NewGuid();
        var booking = Guid.NewGuid();
        CreateResourceBlockCommand Command(params BookingMove[] moves) => new(room, At(9), At(18), "Repair", Moves: moves);

        validator.Validate(Command(new BookingMove(booking, Guid.NewGuid()), new BookingMove(booking, Guid.NewGuid()))).IsValid.Should().BeFalse();
        validator.Validate(Command(new BookingMove(booking, room))).IsValid.Should().BeFalse();
        validator.Validate(Command(new BookingMove(Guid.Empty, Guid.NewGuid()))).IsValid.Should().BeFalse();
        validator.Validate(Command(new BookingMove(booking, Guid.NewGuid()))).IsValid.Should().BeTrue();
    }
}
