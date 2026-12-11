using System.Globalization;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Moq;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Common.Models;
using SmartDesk.Application.Features.WhosIn.Queries.GetOfficeWeek;
using SmartDesk.Domain.Constants;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;
using SmartDesk.Infrastructure.Persistence.Seed;
using SmartDesk.Tests.TestSupport;

namespace SmartDesk.Tests.WhosIn;

// How full the office is each day of a week (ADR-0067): the people Who's in would list on each
// day from Monday to Sunday, in the caller's zone, with their team and themselves told apart.
public sealed class GetOfficeWeekQueryHandlerTests : IDisposable
{
    // Monday 5 October 2026, 01:30 in Istanbul (UTC+3): still Sunday 4 October in UTC.
    private static readonly DateTime NowUtc = new(2026, 10, 4, 22, 30, 0, DateTimeKind.Utc);

    // The week of 5 October, from Monday's midnight in Istanbul.
    private static readonly DateOnly Monday = new(2026, 10, 5);
    private static readonly DateTime Midnight = new(2026, 10, 4, 21, 0, 0, DateTimeKind.Utc);

    private readonly SqliteTestDatabase _database = new();
    private readonly Guid _ayse = Guid.NewGuid();
    private readonly Guid _mehmet = Guid.NewGuid();
    private readonly Guid _zeynep = Guid.NewGuid();
    private readonly Guid _okan = Guid.NewGuid();
    private readonly Mock<IUserAccounts> _accounts = new();
    private readonly Dictionary<Guid, string> _names;

    public GetOfficeWeekQueryHandlerTests()
    {
        _names = new()
        {
            [_ayse] = "Ayşe Yılmaz",
            [_mehmet] = "Mehmet Demir",
            [_zeynep] = "Zeynep Kaya",
            [_okan] = "Okan Arslan",
        };
        // Zeynep's team: Ayşe and Mehmet.
        List<UserAccount> people =
        [
            Person(_zeynep, Roles.Manager),
            Person(_ayse, Roles.Employee, _zeynep),
            Person(_mehmet, Roles.Employee, _zeynep),
            Person(_okan, Roles.Manager),
        ];
        _accounts
            .Setup(a => a.ListAsync(It.IsAny<UserFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((UserFilter filter, CancellationToken _) => people
                .Where(p => (filter.Status is null || p.Status == filter.Status) && (filter.ManagerId is null || p.ManagerId == filter.ManagerId))
                .ToList());
    }

    public void Dispose() => _database.Dispose();

    private FakeCurrentUser Ayse => new(_ayse, Roles.Employee) { TeamId = _zeynep };

    private async Task<OfficeWeekDto> WeekAsync(FakeCurrentUser caller, DateOnly? date = null, string? timeZone = "Europe/Istanbul")
    {
        await using var context = _database.CreateContext();
        var handler = new GetOfficeWeekQueryHandler(
            context, caller, new FakeIdentityService(_names), _accounts.Object, new FakeTimeProvider(new DateTimeOffset(NowUtc)));
        return await handler.Handle(new GetOfficeWeekQuery(date, timeZone), CancellationToken.None);
    }

    // On the day `day` days after Monday, from `fromHour` to `toHour` local.
    private Task<Reservation> BookAsync(Guid resourceId, Guid userId, int day, double fromHour, double toHour, ReservationStatus status = ReservationStatus.Confirmed) =>
        _database.AddReservationAsync(resourceId, Midnight.AddDays(day).AddHours(fromHour), Midnight.AddDays(day).AddHours(toHour), status, userId);

    private static UserAccount Person(Guid id, string role, Guid? managerId = null) =>
        new(id, "First", "Last", $"{id:N}@company.example", role, AccountStatus.Active, managerId, null, NowUtc, 0);

    private static string Day(OfficeDayDto day) =>
        $"{day.Date.ToString("ddd", CultureInfo.InvariantCulture)} {day.People} team {day.FromMyTeam}{(day.MeIn ? " me" : "")}";

    [Fact]
    public async Task Each_day_counts_everyone_in_once_with_the_callers_team_and_the_caller()
    {
        var desk = await _database.AddResourceAsync("Desk 3-05", ResourceTypeSeedData.DeskId);
        var room = await _database.AddResourceAsync("Board Room");
        // Monday: Ayşe all day, Mehmet for an hour, and Okan from Sunday night.
        await BookAsync(desk.Id, _ayse, 0, 9, 17);
        await BookAsync(room.Id, _mehmet, 0, 14, 15);
        await BookAsync(room.Id, _okan, -1, 22, 26);
        // Wednesday: Zeynep's meeting, Ayşe coming, Okan not, Mehmet not answered.
        var meeting = await BookAsync(room.Id, _zeynep, 2, 10, 11);
        await using (var context = _database.CreateContext())
        {
            context.ReservationAttendees.AddRange(
                new ReservationAttendee { ReservationId = meeting.Id, UserId = _ayse, Response = AttendeeResponse.Accepted },
                new ReservationAttendee { ReservationId = meeting.Id, UserId = _okan, Response = AttendeeResponse.Declined },
                new ReservationAttendee { ReservationId = meeting.Id, UserId = _mehmet, Response = AttendeeResponse.Pending });
            await context.SaveChangesAsync();
        }

        // Thursday waiting for approval, Friday cancelled, next Monday: nobody this week.
        await BookAsync(desk.Id, _mehmet, 3, 9, 17, ReservationStatus.Pending);
        await BookAsync(desk.Id, _mehmet, 4, 9, 17, ReservationStatus.Cancelled);
        await BookAsync(desk.Id, _okan, 7, 9, 17);

        var week = await WeekAsync(Ayse, Monday.AddDays(3));

        week.WeekStart.Should().Be(Monday, "the week of Thursday starts on its Monday");
        week.TimeZone.Should().Be("Europe/Istanbul");
        week.HasTeam.Should().BeTrue();
        week.Days.Select(Day).Should().Equal(
            "Mon 3 team 2 me",
            "Tue 0 team 0",
            "Wed 2 team 2 me",
            "Thu 0 team 0",
            "Fri 0 team 0",
            "Sat 0 team 0",
            "Sun 0 team 0");
        week.Days.Select(d => d.Date).Should().Equal(Enumerable.Range(0, 7).Select(i => Monday.AddDays(i)));
    }

    [Fact]
    public async Task Workdays_are_the_office_hours_ones()
    {
        (await WeekAsync(Ayse, Monday)).Days.Select(d => d.Workday).Should().Equal(true, true, true, true, true, false, false);

        await using (var context = _database.CreateContext())
        {
            var hours = await context.OfficeHours.SingleAsync();
            hours.Workdays = WeekDays.Sunday | WeekDays.Monday | WeekDays.Tuesday | WeekDays.Wednesday | WeekDays.Thursday;
            await context.SaveChangesAsync();
        }

        (await WeekAsync(Ayse, Monday)).Days.Select(d => d.Workday).Should().Equal(true, true, true, true, false, false, true);
    }

    [Fact]
    public async Task Only_bookings_on_what_the_caller_may_use_and_of_accounts_still_there()
    {
        var shared = await _database.AddResourceAsync("Desk 1-01", ResourceTypeSeedData.DeskId);
        var okansRoom = await _database.AddResourceAsync("Okan's room");
        await using (var context = _database.CreateContext())
        {
            context.ResourceTeams.Add(new ResourceTeam { ResourceId = okansRoom.Id, TeamId = _okan });
            await context.SaveChangesAsync();
        }

        await BookAsync(shared.Id, _mehmet, 1, 9, 17);
        await BookAsync(okansRoom.Id, _okan, 1, 10, 11);
        await BookAsync(shared.Id, Guid.NewGuid(), 1, 8, 9);

        var tuesday = (await WeekAsync(Ayse, Monday)).Days[1];

        tuesday.Should().Match<OfficeDayDto>(d => d.People == 1 && d.FromMyTeam == 1 && !d.MeIn);
        (await WeekAsync(new FakeCurrentUser(Guid.NewGuid(), Roles.Admin), Monday)).Days[1]
            .Should().Match<OfficeDayDto>(d => d.People == 2 && d.FromMyTeam == 0, "an Admin may use everything, and is in no team");
    }

    [Fact]
    public async Task Without_a_date_it_is_this_week_where_the_caller_is()
    {
        (await WeekAsync(Ayse)).WeekStart.Should().Be(Monday, "it's already Monday in Istanbul");

        var utc = await WeekAsync(Ayse, timeZone: null);

        utc.WeekStart.Should().Be(new DateOnly(2026, 9, 28), "in UTC it's still Sunday, the week before");
        utc.TimeZone.Should().Be("UTC");
        (await WeekAsync(new FakeCurrentUser(Guid.NewGuid(), Roles.Admin))).HasTeam.Should().BeFalse();
    }

    [Theory]
    [InlineData("Europe/Istanbul", 2026, true)]
    [InlineData(null, 2100, true)]
    [InlineData("Mars/Olympus_Mons", 2026, false)]
    [InlineData(null, 1, false)]
    public void Validator_takes_known_zones_and_days_this_side_of_the_calendars_ends(string? zone, int year, bool valid) =>
        new GetOfficeWeekQueryValidator().Validate(new GetOfficeWeekQuery(new DateOnly(year, 12, 31), zone)).IsValid.Should().Be(valid);

    [Fact]
    public async Task A_day_the_office_is_closed_says_so_with_its_name()
    {
        await _database.AddClosedDayAsync(Monday.AddDays(2), "Founders' Day eve", new TimeOnly(13, 0));
        await _database.AddClosedDayAsync(Monday.AddDays(3), "Founders' Day");
        await _database.AddClosedDayAsync(Monday.AddDays(7), "Next week");

        var week = await WeekAsync(Ayse);

        week.Days.Select(d => d.Closed?.Name).Should().Equal(null, null, "Founders' Day eve", "Founders' Day", null, null, null);
        week.Days[2].Closed!.ClosesAt.Should().Be(new TimeOnly(13, 0));
    }
}
