using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Moq;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Common.Models;
using SmartDesk.Application.Features.Notifications.Commands.SendMorningSummaries;
using SmartDesk.Application.Features.Push.Common;
using SmartDesk.Domain.Constants;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;
using SmartDesk.Infrastructure.Persistence.Seed;
using SmartDesk.Tests.TestSupport;

namespace SmartDesk.Tests.Notifications;

// Each working day's morning summary (ADR-0072): who gets one, what it says, and when it goes.
public sealed class SendMorningSummariesTests : IDisposable
{
    // Thursday 8 October 2026. The office keeps to UTC here, so the times read as they are.
    private static readonly DateOnly Today = new(2026, 10, 8);
    private static readonly TimeOnly SummaryAt = new(8, 30);

    private readonly SqliteTestDatabase _database = new();
    private readonly CapturingPushSender _push = new();
    private readonly Mock<IUserAccounts> _accounts = new();
    private readonly List<UserAccount> _people = [];

    // When a run happens: at the summary's time unless a test says otherwise.
    private DateTime _now = At(Today, 8.5);

    // Okan's team: Ayşe, Mehmet and Can. Zeynep is in another; Selin is an Admin.
    private readonly Guid _okan = Guid.NewGuid();
    private readonly Guid _ayse = Guid.NewGuid();
    private readonly Guid _mehmet = Guid.NewGuid();
    private readonly Guid _can = Guid.NewGuid();
    private readonly Guid _zeynep = Guid.NewGuid();
    private readonly Guid _selin = Guid.NewGuid();
    private readonly Guid _otherManager = Guid.NewGuid();

    public SendMorningSummariesTests()
    {
        _database.OfficeInAsync("UTC").GetAwaiter().GetResult();
        _people.AddRange(
        [
            Person(_okan, Roles.Manager),
            Person(_ayse, Roles.Employee, _okan),
            Person(_mehmet, Roles.Employee, _okan),
            Person(_can, Roles.Employee, _okan),
            Person(_zeynep, Roles.Employee, _otherManager),
            Person(_otherManager, Roles.Manager),
            Person(_selin, Roles.Admin),
        ]);
        _accounts
            .Setup(a => a.ListAsync(It.IsAny<UserFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((UserFilter filter, CancellationToken _) => _people
                .Where(p => filter.Status is null || p.Status == filter.Status)
                .ToList());
    }

    public void Dispose() => _database.Dispose();

    private static DateTime At(DateOnly day, double hour) => day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(hour);

    private static UserAccount Person(Guid id, string role, Guid? managerId = null, AccountStatus status = AccountStatus.Active) =>
        new(id, "First", "Last", $"{id:N}@company.example", role, status, managerId, null, DateTime.UtcNow, 0);

    private async Task<int> SendAsync(CapturingPushSender? push = null)
    {
        await using var context = _database.CreateContext();
        return await new SendMorningSummariesCommandHandler(
                context, _accounts.Object, push ?? _push, Mock.Of<IMorningSummaryTime>(t => t.At == SummaryAt), new FakeTimeProvider(new DateTimeOffset(_now)))
            .Handle(new SendMorningSummariesCommand(), CancellationToken.None);
    }

    private MorningSummary SummaryFor(Guid person) =>
        _push.Queued.Should().ContainSingle(n => n.RecipientIds.Contains(person)).Subject.Summary!;

    private async Task DeviceAsync(params Guid[] people)
    {
        await using var context = _database.CreateContext();
        foreach (var person in people)
        {
            context.PushSubscriptions.Add(new PushSubscription
            {
                Id = Guid.NewGuid(),
                UserId = person,
                Endpoint = $"https://fcm.googleapis.com/fcm/send/{Guid.NewGuid():N}",
                P256dh = "key",
                Auth = "auth",
                SavedAt = DateTime.UtcNow,
            });
        }

        await context.SaveChangesAsync();
    }

    private Task<Reservation> BookAsync(
        Resource resource, Guid person, double from, double to, ReservationStatus status = ReservationStatus.Confirmed, DateOnly? day = null) =>
        _database.AddReservationAsync(resource.Id, At(day ?? Today, from), At(day ?? Today, to), status, person);

    private async Task InviteAsync(Reservation reservation, Guid person, AttendeeResponse response)
    {
        await using var context = _database.CreateContext();
        context.ReservationAttendees.Add(new ReservationAttendee { ReservationId = reservation.Id, UserId = person, Response = response });
        await context.SaveChangesAsync();
    }

    private async Task ExpectAsync(Guid host, double hour, bool arrived = false)
    {
        await using var context = _database.CreateContext();
        context.Visits.Add(new Visit
        {
            Id = Guid.NewGuid(),
            HostUserId = host,
            VisitorName = "Elif Şahin",
            ExpectedAt = At(Today, hour),
            TokenHash = Guid.NewGuid().ToString("N"),
            CreatedAt = DateTime.UtcNow,
            ArrivedAt = arrived ? At(Today, hour) : null,
        });
        await context.SaveChangesAsync();
    }

    private async Task<MorningSummaryDay?> ClaimedAsync()
    {
        await using var context = _database.CreateContext();
        return await context.MorningSummaryDays.AsNoTracking().SingleOrDefaultAsync();
    }

    [Fact]
    public async Task Someone_with_a_device_and_bookings_today_gets_them_earliest_first_once_a_day()
    {
        var desk = await _database.AddResourceAsync("Desk 3-02", ResourceTypeSeedData.DeskId);
        var room = await _database.AddResourceAsync("Board Room");
        await BookAsync(room, _ayse, 10, 11);
        await BookAsync(desk, _ayse, 9, 17);
        await DeviceAsync(_ayse);

        (await SendAsync()).Should().Be(1);

        var summary = SummaryFor(_ayse);
        summary.Bookings.Should().Equal(
            new SummaryBooking("Desk 3-02", At(Today, 9), At(Today, 17)),
            new SummaryBooking("Board Room", At(Today, 10), At(Today, 11)));
        summary.Should().Match<MorningSummary>(s => s.MoreBookings == 0 && s.TeamIn == 0 && s.Visitors == 0 && s.ClosesAt == null);
        _push.Queued.Single().Topic.Should().Be(PushTopic.MorningSummary);
        (await ClaimedAsync()).Should().BeEquivalentTo(new MorningSummaryDay { Date = Today, SentAt = At(Today, 8.5), Recipients = 1 });

        // The next run finds the day claimed.
        _now = _now.AddMinutes(1);
        (await SendAsync()).Should().Be(0);
        _push.Queued.Should().HaveCount(1);
    }

    [Fact]
    public async Task Nobody_without_a_device_with_nothing_that_day_or_who_turned_it_off_gets_one()
    {
        var room = await _database.AddResourceAsync();
        await BookAsync(room, _mehmet, 9, 10);
        await BookAsync(room, _okan, 11, 12);
        await BookAsync(room, _zeynep, 12, 13, ReservationStatus.Cancelled);
        await BookAsync(room, _selin, 13, 14, ReservationStatus.Pending);
        await BookAsync(room, _ayse, 9, 10, day: Today.AddDays(1));
        await DeviceAsync(_okan, _zeynep, _selin, _ayse);
        await using (var context = _database.CreateContext())
        {
            context.NotificationPreferences.Add(new NotificationPreferences { UserId = _okan, MorningSummary = false });
            await context.SaveChangesAsync();
        }

        (await SendAsync()).Should().Be(0);

        _push.Queued.Should().BeEmpty();
        (await ClaimedAsync())!.Recipients.Should().Be(0, "the day is spent even when nobody had anything");
    }

    [Fact]
    public async Task A_booking_already_over_isnt_in_it_one_under_way_is_and_past_three_the_rest_are_counted()
    {
        var room = await _database.AddResourceAsync("Board Room");
        _now = At(Today, 9.5);
        await BookAsync(room, _ayse, 7, 8);
        await BookAsync(room, _ayse, 9, 10);
        await BookAsync(room, _ayse, 11, 12);
        await BookAsync(room, _ayse, 13, 14);
        await BookAsync(room, _ayse, 15, 16);
        await BookAsync(room, _ayse, 17, 18);
        await DeviceAsync(_ayse);

        await SendAsync();

        var summary = SummaryFor(_ayse);
        summary.Bookings.Select(b => b.Start).Should().Equal(At(Today, 9), At(Today, 11), At(Today, 13));
        summary.MoreBookings.Should().Be(2);
    }

    [Fact]
    public async Task A_meeting_someone_said_theyd_come_to_is_theirs_too()
    {
        var room = await _database.AddResourceAsync("Board Room");
        var meeting = await BookAsync(room, _okan, 14, 15);
        await InviteAsync(meeting, _ayse, AttendeeResponse.Accepted);
        await InviteAsync(meeting, _mehmet, AttendeeResponse.Pending);
        await DeviceAsync(_ayse, _mehmet);

        (await SendAsync()).Should().Be(1);

        SummaryFor(_ayse).Bookings.Should().ContainSingle(b => b.ResourceName == "Board Room");
    }

    [Fact]
    public async Task It_counts_the_teammates_coming_in_on_what_their_team_may_use()
    {
        var desk = await _database.AddResourceAsync("Desk 3-02", ResourceTypeSeedData.DeskId);
        var room = await _database.AddResourceAsync("Board Room");
        var theirs = await _database.AddResourceAsync("Other team's room");
        await using (var context = _database.CreateContext())
        {
            context.ResourceTeams.Add(new ResourceTeam { ResourceId = theirs.Id, TeamId = _otherManager });
            await context.SaveChangesAsync();
        }

        await BookAsync(desk, _ayse, 9, 17);
        await BookAsync(desk, _can, 7, 8);
        var meeting = await BookAsync(room, _zeynep, 10, 11);
        await InviteAsync(meeting, _okan, AttendeeResponse.Accepted);
        await BookAsync(theirs, _mehmet, 12, 13);
        await BookAsync(room, _zeynep, 14, 15);
        await BookAsync(room, _selin, 9, 10);
        await DeviceAsync(_ayse, _selin);

        await SendAsync();

        SummaryFor(_ayse).TeamIn.Should().Be(
            2, "Can came in early and Okan is at Zeynep's meeting; Mehmet's room is another team's, and Ayşe isn't her own teammate");
        SummaryFor(_selin).TeamIn.Should().Be(0, "an Admin has no team");
    }

    [Fact]
    public async Task Visitors_on_their_way_are_enough_for_a_summary()
    {
        await ExpectAsync(_zeynep, 14);
        await ExpectAsync(_zeynep, 15);
        await ExpectAsync(_zeynep, 8, arrived: true);
        await ExpectAsync(_mehmet, 8, arrived: true);
        await DeviceAsync(_zeynep, _mehmet);

        (await SendAsync()).Should().Be(1);

        SummaryFor(_zeynep).Should().Match<MorningSummary>(s => s.Visitors == 2 && s.Bookings.Count == 0);
    }

    [Theory]
    [InlineData(8.49)]
    [InlineData(11.5)]
    [InlineData(20)]
    public async Task Not_before_its_time_nor_once_the_morning_is_half_gone(double hour)
    {
        _now = At(Today, hour);
        await BookAsync(await _database.AddResourceAsync(), _ayse, 14, 15);
        await DeviceAsync(_ayse);

        (await SendAsync()).Should().Be(0);

        (await ClaimedAsync()).Should().BeNull();
    }

    [Fact]
    public async Task A_server_back_by_ten_still_sends_it()
    {
        _now = At(Today, 10);
        await BookAsync(await _database.AddResourceAsync(), _ayse, 14, 15);
        await DeviceAsync(_ayse);

        (await SendAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Not_on_a_day_off_nor_one_the_office_is_closed()
    {
        var saturday = new DateOnly(2026, 10, 10);
        _now = At(saturday, 8.5);
        var room = await _database.AddResourceAsync();
        await BookAsync(room, _ayse, 14, 15, day: saturday);
        await DeviceAsync(_ayse);

        (await SendAsync()).Should().Be(0);

        var monday = new DateOnly(2026, 10, 12);
        _now = At(monday, 8.5);
        await BookAsync(room, _ayse, 14, 15, day: monday);
        await _database.AddClosedDayAsync(monday, "Founders Day");
        (await SendAsync()).Should().Be(0);
        (await ClaimedAsync()).Should().BeNull();
    }

    [Fact]
    public async Task On_a_day_the_office_closes_early_it_says_when_and_why()
    {
        await _database.AddClosedDayAsync(Today, "Republic Day Eve", new TimeOnly(13, 0));
        await BookAsync(await _database.AddResourceAsync(), _ayse, 9, 12);
        await DeviceAsync(_ayse);

        (await SendAsync()).Should().Be(1);

        SummaryFor(_ayse).Should().Match<MorningSummary>(s => s.ClosesAt == new TimeOnly(13, 0) && s.ClosedFor == "Republic Day Eve");
    }

    [Fact]
    public async Task Not_once_the_office_has_shut_on_a_day_it_closes_early()
    {
        _now = At(Today, 10.25);
        await _database.AddClosedDayAsync(Today, "Early close", new TimeOnly(10, 0));
        await BookAsync(await _database.AddResourceAsync(), _ayse, 9, 10);
        await DeviceAsync(_ayse);

        (await SendAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Without_the_servers_keys_nothing_is_sent_and_the_day_isnt_spent()
    {
        await BookAsync(await _database.AddResourceAsync(), _ayse, 14, 15);
        await DeviceAsync(_ayse);

        (await SendAsync(new CapturingPushSender(on: false))).Should().Be(0);

        (await ClaimedAsync()).Should().BeNull();
    }

    [Fact]
    public async Task A_switched_off_account_gets_none()
    {
        _people[1] = Person(_ayse, Roles.Employee, _okan, AccountStatus.Disabled);
        await BookAsync(await _database.AddResourceAsync(), _ayse, 14, 15);
        await DeviceAsync(_ayse);

        (await SendAsync()).Should().Be(0);
    }
}
