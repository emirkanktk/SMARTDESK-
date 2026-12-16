using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using SmartDesk.Application.Features.BookingRules.Common;
using SmartDesk.Application.Features.Dashboard.Queries.GetUsualDesk;
using SmartDesk.Domain.Constants;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;
using SmartDesk.Infrastructure.Persistence.Seed;
using SmartDesk.Tests.TestSupport;

namespace SmartDesk.Tests.Dashboard;

// The usual desk on the dashboard (ADR-0075), in the office's Istanbul (UTC+3 all year).
public class GetUsualDeskQueryHandlerTests : IDisposable
{
    // Wednesday 16 December 2026.
    private static readonly DateOnly Wednesday = new(2026, 12, 16);

    private readonly SqliteTestDatabase _database = new();
    private readonly Guid _me = Guid.NewGuid();

    public void Dispose() => _database.Dispose();

    private static DateTime Istanbul(DateOnly date, int hour, int minute = 0) =>
        date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(hour - 3).AddMinutes(minute);

    private async Task<UsualDeskDto?> UsualDeskAsync(DateTime now, Guid? teamId = null, params string[] roles)
    {
        await using var context = _database.CreateContext();
        var clock = new FakeTimeProvider(new DateTimeOffset(now));
        var handler = new GetUsualDeskQueryHandler(
            context, new FakeCurrentUser(_me, roles) { TeamId = teamId }, new BookingPolicy(context, clock), clock);
        return await handler.Handle(new GetUsualDeskQuery(), CancellationToken.None);
    }

    private async Task<Resource> DeskAsync(string name, string location = "3rd Floor", ResourceStatus status = ResourceStatus.Active)
    {
        var desk = await _database.AddResourceAsync(name, ResourceTypeSeedData.DeskId, capacity: 1, status: status);
        await using var context = _database.CreateContext();
        (await context.Resources.SingleAsync(r => r.Id == desk.Id)).Location = location;
        await context.SaveChangesAsync();
        return desk;
    }

    // My booking of a desk on a day before Wednesday, 09:00-18:00 unless said otherwise.
    private Task BookedAsync(Resource desk, int daysBefore, int from = 9, int to = 18, int? reminder = null,
        ReservationStatus status = ReservationStatus.Confirmed) =>
        _database.AddReservationAsync(
            desk.Id,
            Istanbul(Wednesday.AddDays(-daysBefore), from),
            Istanbul(Wednesday.AddDays(-daysBefore), to),
            status,
            _me,
            reminder);

    [Fact]
    public async Task Handle_TheDeskBookedMost_AtTheTimeBookedMost_OnTheNextWorkdays()
    {
        var mine = await DeskAsync("Desk 3-01");
        var other = await DeskAsync("Desk 3-02");
        var room = await _database.AddResourceAsync("Meeting Room A");
        await BookedAsync(mine, 9, reminder: 30);
        await BookedAsync(mine, 8, reminder: 15);
        await BookedAsync(mine, 7, from: 9, to: 13, reminder: 60);
        await BookedAsync(mine, 6, from: 9, to: 13);
        await BookedAsync(mine, 2, reminder: 5);
        await BookedAsync(other, 5);
        await BookedAsync(other, 1);
        // Neither cancelled bookings nor meeting rooms make a habit.
        for (var i = 10; i < 16; i++)
        {
            await BookedAsync(other, i, status: ReservationStatus.Cancelled);
            await BookedAsync(room, i);
        }

        var usual = await UsualDeskAsync(Istanbul(Wednesday, 10, 7));

        usual.Should().NotBeNull();
        usual!.ResourceId.Should().Be(mine.Id);
        usual.ResourceName.Should().Be("Desk 3-01");
        usual.Location.Should().Be("3rd Floor");
        usual.TimesBooked.Should().Be(5);
        usual.UsualStart.Should().Be(new TimeOnly(9, 0));
        usual.UsualEnd.Should().Be(new TimeOnly(18, 0));
        usual.ReminderMinutes.Should().Be(5, "the last 09:00-18:00 booking had a 5-minute reminder");
        usual.NeedsApproval.Should().BeFalse();

        // Today from the next quarter hour; the weekend skipped.
        usual.Days.Select(d => (d.Date, d.StartDateTime, d.EndDateTime)).Should().Equal(
            (Wednesday, Istanbul(Wednesday, 10, 15), Istanbul(Wednesday, 18)),
            (Wednesday.AddDays(1), Istanbul(Wednesday.AddDays(1), 9), Istanbul(Wednesday.AddDays(1), 18)),
            (Wednesday.AddDays(2), Istanbul(Wednesday.AddDays(2), 9), Istanbul(Wednesday.AddDays(2), 18)),
            (Wednesday.AddDays(5), Istanbul(Wednesday.AddDays(5), 9), Istanbul(Wednesday.AddDays(5), 18)),
            (Wednesday.AddDays(6), Istanbul(Wednesday.AddDays(6), 9), Istanbul(Wednesday.AddDays(6), 18)));
        usual.Days.Should().OnlyContain(d => d.State == UsualDeskDayState.Free && d.Booked == null && d.Instead == null);
    }

    [Fact]
    public async Task Handle_NoHabit_NothingToOffer()
    {
        var desk = await DeskAsync("Desk 3-01");
        var room = await _database.AddResourceAsync("Meeting Room A");
        await BookedAsync(desk, 3);
        // Too long ago to count.
        await BookedAsync(desk, 60);
        await BookedAsync(desk, 70);
        await BookedAsync(room, 1);
        await BookedAsync(room, 2);

        (await UsualDeskAsync(Istanbul(Wednesday, 10))).Should().BeNull();
    }

    [Fact]
    public async Task Handle_SaysWhatEachDayIsLike_AndTheBestDeskInstead()
    {
        var mine = await DeskAsync("Desk 3-01");
        var sameFloor = await DeskAsync("Desk 3-02");
        var starred = await DeskAsync("Desk 4-01", "4th Floor");
        await DeskAsync("Desk 1-01", "1st Floor");
        await BookedAsync(mine, 2);
        await BookedAsync(mine, 1);
        await using (var context = _database.CreateContext())
        {
            context.FavoriteResources.Add(new FavoriteResource { UserId = _me, ResourceId = starred.Id, CreatedAt = DateTime.UtcNow });
            await context.SaveChangesAsync();
        }

        var thursday = Wednesday.AddDays(1);
        var friday = Wednesday.AddDays(2);
        var monday = Wednesday.AddDays(5);
        // Thursday: someone has my desk at lunchtime - the starred desk is offered.
        await _database.AddReservationAsync(mine.Id, Istanbul(thursday, 12), Istanbul(thursday, 13));
        // Friday: my desk is blocked, the starred one taken - one on the same floor instead.
        await _database.AddBlockAsync(mine.Id, Istanbul(friday, 0), Istanbul(friday.AddDays(1), 0));
        await _database.AddReservationAsync(starred.Id, Istanbul(friday, 8), Istanbul(friday, 10));
        // Monday: I've a desk already.
        await _database.AddReservationAsync(sameFloor.Id, Istanbul(monday, 9), Istanbul(monday, 12), userId: _me);

        var usual = await UsualDeskAsync(Istanbul(Wednesday, 8));

        usual!.Days.Select(d => d.State).Should().Equal(
            UsualDeskDayState.Free, UsualDeskDayState.Taken, UsualDeskDayState.Blocked, UsualDeskDayState.Booked, UsualDeskDayState.Free);
        usual.Days[0].StartDateTime.Should().Be(Istanbul(Wednesday, 9), "the usual time is still ahead today");
        usual.Days[1].Instead.Should().Be(new DeskOptionDto(starred.Id, "Desk 4-01", "4th Floor"));
        usual.Days[2].Instead.Should().Be(new DeskOptionDto(sameFloor.Id, "Desk 3-02", "3rd Floor"));
        usual.Days[3].Booked.Should().Be(new DeskOptionDto(sameFloor.Id, "Desk 3-02", "3rd Floor"));
        usual.Days[3].Instead.Should().BeNull();
    }

    [Fact]
    public async Task Handle_DeskOutOfUse_EveryDayOffersAnother_OrNone()
    {
        var mine = await DeskAsync("Desk 3-01", status: ResourceStatus.Maintenance);
        var other = await DeskAsync("Desk 3-02");
        await BookedAsync(mine, 2);
        await BookedAsync(mine, 1);
        var thursday = Wednesday.AddDays(1);
        await _database.AddReservationAsync(other.Id, Istanbul(thursday, 17), Istanbul(thursday, 19));

        var usual = await UsualDeskAsync(Istanbul(Wednesday, 8));

        usual!.Days.Should().OnlyContain(d => d.State == UsualDeskDayState.OutOfUse);
        usual.Days[0].Instead!.ResourceId.Should().Be(other.Id);
        usual.Days[1].Instead.Should().BeNull("the only other desk is taken on Thursday evening");
    }

    [Fact]
    public async Task Handle_SkipsDaysTheUsualTimeCantBeBooked()
    {
        var desk = await DeskAsync("Desk 3-01");
        await BookedAsync(desk, 2);
        await BookedAsync(desk, 1);
        // Friday is a holiday, and desks may be booked up to Monday.
        await _database.AddClosedDayAsync(Wednesday.AddDays(2), "Holiday");
        await using (var context = _database.CreateContext())
        {
            (await context.ResourceTypes.SingleAsync(t => t.Id == ResourceTypeSeedData.DeskId)).MaxDaysAhead = 5;
            await context.SaveChangesAsync();
        }

        // 17:40: a quarter of an hour of today's usual time left is too little.
        var usual = await UsualDeskAsync(Istanbul(Wednesday, 17, 40));

        usual!.Days.Select(d => d.Date).Should().Equal(Wednesday.AddDays(1), Wednesday.AddDays(5));
    }

    [Fact]
    public async Task Handle_ADeskThatsBecomeAnotherTeams_IsNotTheirs()
    {
        var gone = await DeskAsync("Desk 3-01");
        var next = await DeskAsync("Desk 3-02");
        for (var i = 1; i <= 4; i++)
        {
            await BookedAsync(gone, i);
        }

        await BookedAsync(next, 5, from: 10, to: 16);
        await BookedAsync(next, 6, from: 10, to: 16);
        await using (var context = _database.CreateContext())
        {
            context.ResourceTeams.Add(new ResourceTeam { ResourceId = gone.Id, TeamId = Guid.NewGuid() });
            await context.SaveChangesAsync();
        }

        var usual = await UsualDeskAsync(Istanbul(Wednesday, 8), teamId: Guid.NewGuid());

        usual!.ResourceId.Should().Be(next.Id);
        usual.UsualStart.Should().Be(new TimeOnly(10, 0));
        usual.Days.Should().OnlyContain(d => d.State == UsualDeskDayState.Free);
    }

    [Fact]
    public async Task Handle_DesksWaitingForApproval_SaySo_ButNotToAnAdmin()
    {
        var desk = await DeskAsync("Desk 3-01");
        await BookedAsync(desk, 2);
        await BookedAsync(desk, 1);
        await using (var context = _database.CreateContext())
        {
            (await context.ResourceTypes.SingleAsync(t => t.Id == ResourceTypeSeedData.DeskId)).RequiresApproval = true;
            await context.SaveChangesAsync();
        }

        (await UsualDeskAsync(Istanbul(Wednesday, 8)))!.NeedsApproval.Should().BeTrue();
        (await UsualDeskAsync(Istanbul(Wednesday, 8), roles: Roles.Admin))!.NeedsApproval.Should().BeFalse();
    }

    [Fact]
    public async Task Handle_BookingsOverMidnight_HaveNoUsualTime()
    {
        var desk = await DeskAsync("Desk 3-01");
        await _database.AddReservationAsync(desk.Id, Istanbul(Wednesday.AddDays(-2), 20), Istanbul(Wednesday.AddDays(-1), 8), userId: _me);
        await _database.AddReservationAsync(desk.Id, Istanbul(Wednesday.AddDays(-3), 20), Istanbul(Wednesday.AddDays(-2), 8), userId: _me);

        (await UsualDeskAsync(Istanbul(Wednesday, 10))).Should().BeNull();
    }
}
