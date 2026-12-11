using FluentAssertions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Moq;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.BookingRules.Common;
using SmartDesk.Application.Features.BookingRules.Queries.GetBookingRules;
using SmartDesk.Application.Features.ClosedDays.Commands.CreateClosedDay;
using SmartDesk.Application.Features.ClosedDays.Commands.DeleteClosedDay;
using SmartDesk.Application.Features.ClosedDays.Common;
using SmartDesk.Application.Features.ClosedDays.Queries.GetClosedDayPlan;
using SmartDesk.Application.Features.ClosedDays.Queries.GetClosedDays;
using SmartDesk.Application.Features.Inbox.Common;
using SmartDesk.Application.Features.Reservations.Common;
using SmartDesk.Domain.Constants;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;
using SmartDesk.Tests.TestSupport;

namespace SmartDesk.Tests.ClosedDays;

// An Admin closing the office for a day, and opening it again (ADR-0071): what it does to the
// bookings on it, and who's told.
public sealed class ClosedDayHandlerTests : IDisposable
{
    // Monday 5 October 2026, 08:00. The office keeps to UTC here, so the times read as they are.
    private static readonly DateOnly Today = new(2026, 10, 5);
    private static readonly DateTime Now = At(Today, 8);
    private static readonly DateOnly Eve = new(2026, 10, 28);
    private static readonly DateOnly Republic = new(2026, 10, 29);

    private static readonly FakeCurrentUser Admin = new(Guid.NewGuid(), Roles.Admin);
    private static readonly Guid Ayse = Guid.NewGuid();
    private static readonly Guid Mehmet = Guid.NewGuid();
    private static readonly Guid Zeynep = Guid.NewGuid();

    private readonly SqliteTestDatabase _database = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(Now));
    private readonly Mock<IReservationNotifier> _notifier = new();
    private readonly Mock<IInboxNotifier> _inbox = new();

    public ClosedDayHandlerTests() => _database.OfficeInAsync("UTC").GetAwaiter().GetResult();

    public void Dispose() => _database.Dispose();

    private static DateTime At(DateOnly day, double hour) => day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(hour);

    private async Task<ClosedDayDto> CloseAsync(DateOnly date, string name = "Republic Day", TimeOnly? closesAt = null, bool cancel = false)
    {
        await using var context = _database.CreateContext();
        return await new CreateClosedDayCommandHandler(TestClosedDays.Closing(context, Admin, _clock, _notifier.Object, _inbox.Object))
            .Handle(new CreateClosedDayCommand(date, name, closesAt, cancel), CancellationToken.None);
    }

    private async Task<Reservation> ReadAsync(Guid id)
    {
        await using var context = _database.CreateContext();
        return await context.Reservations.AsNoTracking().SingleAsync(r => r.Id == id);
    }

    private async Task<List<InboxMessage>> MessagesAsync()
    {
        await using var context = _database.CreateContext();
        return await context.InboxMessages.AsNoTracking().ToListAsync();
    }

    [Fact]
    public async Task Closing_a_day_with_nothing_booked_on_it_adds_it()
    {
        var closed = await CloseAsync(Republic, " Republic Day ");

        closed.Should().Match<ClosedDayDto>(d => d.Date == Republic && d.Name == "Republic Day" && d.ClosesAt == null);
        await using var context = _database.CreateContext();
        var row = await context.ClosedDays.SingleAsync();
        row.Id.Should().Be(closed.Id);
        row.CreatedByUserId.Should().Be(Admin.UserId);
        row.CreatedAt.Should().Be(Now);
    }

    [Fact]
    public async Task A_day_past_or_too_far_ahead_cant_be_closed_but_today_can()
    {
        var past = await FluentActions.Awaiting(() => CloseAsync(Today.AddDays(-1))).Should().ThrowAsync<ValidationException>();
        past.Which.Errors.Should().ContainSingle().Which.Should().Match<FluentValidation.Results.ValidationFailure>(e =>
            e.PropertyName == "Date" && e.ErrorMessage == "A day that's past can't be closed.");
        var far = await FluentActions.Awaiting(() => CloseAsync(Today.AddDays(733))).Should().ThrowAsync<ValidationException>();
        far.Which.Errors.Should().ContainSingle().Which.ErrorMessage.Should().Be("A day can be closed at most 732 days ahead.");

        (await CloseAsync(Today, "Power cut")).Date.Should().Be(Today);
    }

    [Theory]
    [InlineData(13, 0, null)]
    [InlineData(13, 10, "Use a time on the quarter hour, such as 08:00, 08:15 or 08:30.")]
    [InlineData(0, 0, "A day closed from midnight is closed all day: leave the time empty.")]
    public void A_day_closes_early_on_the_quarter_hour_after_midnight(int hour, int minute, string? error)
    {
        var result = new CreateClosedDayCommandValidator().Validate(
            new CreateClosedDayCommand(Eve, "Republic Day eve", new TimeOnly(hour, minute)));

        if (error is null)
        {
            result.IsValid.Should().BeTrue();
        }
        else
        {
            result.Errors.Should().ContainSingle().Which.ErrorMessage.Should().Be(error);
        }
    }

    [Fact]
    public async Task A_day_closed_already_is_a_409()
    {
        await CloseAsync(Republic);

        var again = await FluentActions.Awaiting(() => CloseAsync(Republic, "Again")).Should().ThrowAsync<ConflictException>();

        again.Which.Code.Should().Be(ConflictCodes.ClosedDayExists);
        again.Which.Message.Should().Be("The office is already closed on Thursday 29 October 2026.");
    }

    [Fact]
    public async Task Bookings_on_the_day_are_a_409_until_the_Admin_says_they_may_go()
    {
        var desk = await _database.AddResourceAsync("Desk 1");
        var booking = await _database.AddReservationAsync(desk.Id, At(Republic, 10), At(Republic, 11), userId: Ayse);

        var refused = await FluentActions.Awaiting(() => CloseAsync(Republic)).Should().ThrowAsync<ConflictException>();

        refused.Which.Code.Should().Be(ConflictCodes.ClosedDayHasBookings);
        refused.Which.Message.Should().StartWith("1 booking(s) run into the time the office would be closed.");
        (await ReadAsync(booking.Id)).Status.Should().Be(ReservationStatus.Confirmed);
        await using var context = _database.CreateContext();
        (await context.ClosedDays.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Asked_to_the_day_cancels_the_bookings_in_it_and_cuts_short_those_that_start_before_it()
    {
        var desk = await _database.AddResourceAsync("Desk 1");
        var car = await _database.AddResourceAsync("Company Car");
        var inside = await _database.AddReservationAsync(desk.Id, At(Republic, 10), At(Republic, 11), userId: Ayse);
        var waiting = await _database.AddReservationAsync(desk.Id, At(Republic, 14), At(Republic, 15), ReservationStatus.Pending, Mehmet);
        var runsInto = await _database.AddReservationAsync(car.Id, At(Eve, 20), At(Republic, 2), userId: Zeynep);
        var before = await _database.AddReservationAsync(desk.Id, At(Eve, 10), At(Eve, 11), userId: Ayse);
        var after = await _database.AddReservationAsync(desk.Id, At(Republic.AddDays(1), 0), At(Republic.AddDays(1), 1), userId: Ayse);
        var gone = await _database.AddReservationAsync(desk.Id, At(Republic, 16), At(Republic, 17), ReservationStatus.Cancelled, Ayse);

        await CloseAsync(Republic, cancel: true);

        (await ReadAsync(inside.Id)).Status.Should().Be(ReservationStatus.Cancelled);
        (await ReadAsync(waiting.Id)).Status.Should().Be(ReservationStatus.Cancelled);
        var cut = await ReadAsync(runsInto.Id);
        cut.Status.Should().Be(ReservationStatus.Confirmed);
        cut.EndDateTime.Should().Be(At(Republic, 0));
        (await ReadAsync(before.Id)).Should().Match<Reservation>(r => r.Status == ReservationStatus.Confirmed && r.EndDateTime == At(Eve, 11));
        (await ReadAsync(after.Id)).Status.Should().Be(ReservationStatus.Confirmed, "it starts as the day ends");
        (await ReadAsync(gone.Id)).Status.Should().Be(ReservationStatus.Cancelled);

        var messages = await MessagesAsync();
        messages.Should().HaveCount(3).And.OnlyContain(m => m.SenderId == Admin.UserId && m.Reason == "Republic Day");
        messages.Should().ContainSingle(m => m.RecipientId == Ayse).Which.Should().Match<InboxMessage>(m =>
            m.Kind == InboxMessageKind.CancelledByClosedDay && m.ResourceName == "Desk 1" && m.StartDateTime == At(Republic, 10));
        messages.Should().ContainSingle(m => m.RecipientId == Mehmet).Which.Kind.Should().Be(InboxMessageKind.CancelledByClosedDay);
        messages.Should().ContainSingle(m => m.RecipientId == Zeynep).Which.Should().Match<InboxMessage>(m =>
            m.Kind == InboxMessageKind.ShortenedByClosedDay && m.ResourceName == "Company Car" && m.EndDateTime == At(Republic, 0));

        _notifier.Verify(n => n.ReservationCancelledAsync(It.IsAny<ReservationDto>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        _notifier.Verify(
            n => n.ReservationUpdatedAsync(It.Is<ReservationDto>(r => r.Id == runsInto.Id), It.IsAny<CancellationToken>()), Times.Once);
        _inbox.Verify(
            n => n.MessagesSentAsync(It.Is<IReadOnlyList<InboxMessageDto>>(m => m.Count == 3), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task A_day_that_closes_early_keeps_its_morning()
    {
        var desk = await _database.AddResourceAsync("Desk 1");
        var allDay = await _database.AddReservationAsync(desk.Id, At(Eve, 9), At(Eve, 18), userId: Ayse);
        var morning = await _database.AddReservationAsync(await OtherDeskAsync(), At(Eve, 9), At(Eve, 12), userId: Ayse);
        var afternoon = await _database.AddReservationAsync((await _database.AddResourceAsync("Desk 3")).Id, At(Eve, 14), At(Eve, 15), userId: Mehmet);

        await CloseAsync(Eve, "Republic Day eve", new TimeOnly(13, 0), cancel: true);

        (await ReadAsync(allDay.Id)).EndDateTime.Should().Be(At(Eve, 13));
        (await ReadAsync(morning.Id)).Status.Should().Be(ReservationStatus.Confirmed);
        (await ReadAsync(afternoon.Id)).Status.Should().Be(ReservationStatus.Cancelled);
    }

    private async Task<Guid> OtherDeskAsync() => (await _database.AddResourceAsync("Desk 2")).Id;

    [Fact]
    public async Task Closing_today_ends_the_bookings_under_way_now_and_leaves_those_that_ended()
    {
        var now = At(Today, 10.5);
        _clock.SetUtcNow(new DateTimeOffset(now));
        var desk = await _database.AddResourceAsync("Desk 1");
        var ended = await _database.AddReservationAsync(desk.Id, At(Today, 7), At(Today, 9), userId: Ayse);
        var underWay = await _database.AddReservationAsync(desk.Id, At(Today, 9), At(Today, 18), userId: Mehmet);
        var later = await _database.AddReservationAsync(await OtherDeskAsync(), At(Today, 14), At(Today, 15), userId: Zeynep);

        await CloseAsync(Today, "Power cut", cancel: true);

        (await ReadAsync(ended.Id)).Should().Match<Reservation>(r => r.Status == ReservationStatus.Confirmed && r.EndDateTime == At(Today, 9));
        (await ReadAsync(underWay.Id)).Should().Match<Reservation>(r => r.Status == ReservationStatus.Confirmed && r.EndDateTime == now);
        (await ReadAsync(later.Id)).Status.Should().Be(ReservationStatus.Cancelled);
    }

    [Fact]
    public async Task Everyone_on_a_booking_is_told_but_the_Admin_who_closed_the_day()
    {
        var room = await _database.AddResourceAsync("Board Room");
        var meeting = await _database.AddReservationAsync(room.Id, At(Republic, 10), At(Republic, 11), userId: Ayse);
        var own = await _database.AddReservationAsync(room.Id, At(Republic, 12), At(Republic, 13), userId: Admin.UserId);
        await using (var context = _database.CreateContext())
        {
            context.ReservationAttendees.AddRange(
                new ReservationAttendee { ReservationId = meeting.Id, UserId = Mehmet },
                new ReservationAttendee { ReservationId = meeting.Id, UserId = Admin.UserId!.Value },
                new ReservationAttendee { ReservationId = own.Id, UserId = Zeynep });
            await context.SaveChangesAsync();
        }

        await CloseAsync(Republic, cancel: true);

        (await MessagesAsync()).Select(m => (m.RecipientId, m.ReservationId)).Should().BeEquivalentTo(
            [(Ayse, (Guid?)meeting.Id), (Mehmet, meeting.Id), (Zeynep, own.Id)]);
    }

    [Fact]
    public async Task The_plan_shows_each_booking_and_what_becomes_of_it()
    {
        var desk = await _database.AddResourceAsync("Desk 1");
        var car = await _database.AddResourceAsync("Company Car");
        var inside = await _database.AddReservationAsync(desk.Id, At(Republic, 10), At(Republic, 11), userId: Ayse);
        var runsInto = await _database.AddReservationAsync(car.Id, At(Eve, 20), At(Republic, 2), userId: Mehmet);
        await _database.AddReservationAsync(desk.Id, At(Eve, 10), At(Eve, 11), userId: Ayse);
        await using (var context = _database.CreateContext())
        {
            context.ReservationAttendees.Add(new ReservationAttendee { ReservationId = inside.Id, UserId = Zeynep });
            await context.SaveChangesAsync();
        }

        await using var read = _database.CreateContext();
        var names = new FakeIdentityService(new Dictionary<Guid, string> { [Ayse] = "Ayşe Yılmaz" });
        var plan = await new GetClosedDayPlanQueryHandler(TestClosedDays.Closing(read, Admin, _clock, names: names))
            .Handle(new GetClosedDayPlanQuery(Republic), CancellationToken.None);

        plan.Bookings.Should().HaveCount(2);
        plan.Bookings[0].Should().Match<ClosedDayBookingDto>(b =>
            b.ReservationId == runsInto.Id && b.ResourceName == "Company Car" && b.UserDisplayName == null
            && b.People == 1 && b.EndsAt == At(Republic, 0));
        plan.Bookings[1].Should().Match<ClosedDayBookingDto>(b =>
            b.ReservationId == inside.Id && b.ResourceName == "Desk 1" && b.UserDisplayName == "Ayşe Yılmaz"
            && b.People == 2 && b.EndsAt == null && b.StartDateTime == At(Republic, 10));
        (await ReadAsync(inside.Id)).Status.Should().Be(ReservationStatus.Confirmed, "a plan changes nothing");
    }

    [Fact]
    public async Task Opening_a_day_again_leaves_its_bookings_as_they_are_and_it_can_be_booked()
    {
        var desk = await _database.AddResourceAsync("Desk 1");
        var booking = await _database.AddReservationAsync(desk.Id, At(Republic, 10), At(Republic, 11), userId: Ayse);
        var closed = await CloseAsync(Republic, cancel: true);

        await using (var context = _database.CreateContext())
        {
            await new DeleteClosedDayCommandHandler(context).Handle(new DeleteClosedDayCommand(closed.Id), CancellationToken.None);
        }

        await using var read = _database.CreateContext();
        (await read.ClosedDays.CountAsync()).Should().Be(0);
        (await ReadAsync(booking.Id)).Status.Should().Be(ReservationStatus.Cancelled);
        await TestPolicy.For(read, _clock).EnsureAllowedAsync(
            new BookingClaim(Ayse, desk.Id, At(Republic, 10), At(Republic, 11)), CancellationToken.None);
        await FluentActions.Awaiting(() => new DeleteClosedDayCommandHandler(read)
                .Handle(new DeleteClosedDayCommand(closed.Id), CancellationToken.None))
            .Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task The_list_starts_today_unless_asked_otherwise()
    {
        await _database.AddClosedDayAsync(Today.AddDays(-1), "Yesterday");
        await _database.AddClosedDayAsync(Republic);
        await _database.AddClosedDayAsync(new DateOnly(2026, 12, 31), "New Year's Eve", new TimeOnly(13, 0));
        await using var context = _database.CreateContext();
        var handler = new GetClosedDaysQueryHandler(context, _clock);

        (await handler.Handle(new GetClosedDaysQuery(), CancellationToken.None)).Select(d => d.Name)
            .Should().Equal("Republic Day", "New Year's Eve");
        (await handler.Handle(new GetClosedDaysQuery(Today.AddDays(-1), Republic), CancellationToken.None)).Select(d => d.Name)
            .Should().Equal("Yesterday", "Republic Day");
        new GetClosedDaysQueryValidator().Validate(new GetClosedDaysQuery(Republic, Today)).IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task The_booking_rules_carry_the_closed_days_to_come()
    {
        await _database.AddClosedDayAsync(Today.AddDays(-1), "Yesterday");
        await _database.AddClosedDayAsync(Republic);
        await using var context = _database.CreateContext();

        var rules = await new GetBookingRulesQueryHandler(context, _clock).Handle(new GetBookingRulesQuery(), CancellationToken.None);

        rules.ClosedDays.Should().ContainSingle().Which.Should().Match<ClosedDayDto>(d => d.Date == Republic && d.Name == "Republic Day");
    }
}
