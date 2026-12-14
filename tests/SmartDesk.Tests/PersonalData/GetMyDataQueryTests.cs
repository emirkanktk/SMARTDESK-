using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Common.Models;
using SmartDesk.Application.Features.Audit.Common;
using SmartDesk.Application.Features.PersonalData.Queries.GetMyData;
using SmartDesk.Domain.Constants;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;
using SmartDesk.Tests.TestSupport;

namespace SmartDesk.Tests.PersonalData;

// "Download my data" (ADR-0073): everything kept about the caller, nothing about anyone else, and
// no secret.
public sealed class GetMyDataQueryTests : IDisposable
{
    // Monday 14 December 2026, 09:00 UTC: 12:00 in Istanbul.
    private static readonly DateTime Now = new(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc);

    private readonly SqliteTestDatabase _database = new();
    private readonly Guid _ayse = Guid.NewGuid();
    private readonly Guid _mehmet = Guid.NewGuid();
    private readonly Guid _okan = Guid.NewGuid();
    private readonly Guid _admin = Guid.NewGuid();
    private readonly Mock<IUserAccounts> _accounts = new();
    private readonly Mock<IUserSessions> _sessions = new();
    private readonly Mock<IKnownDevices> _devices = new();
    private readonly Mock<IPasskeys> _passkeys = new();

    public GetMyDataQueryTests()
    {
        _database.OfficeInAsync("Europe/Istanbul").GetAwaiter().GetResult();
        _accounts
            .Setup(a => a.FindAsync(_ayse, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserAccount(
                _ayse, "Ayşe", "Yılmaz", "ayse@company.example", Roles.Employee, AccountStatus.Active, _okan, "Okan Demir",
                new DateTime(2026, 9, 1, 6, 0, 0, DateTimeKind.Utc), 0) { Language = "tr" });
        _sessions
            .Setup(s => s.ListKeptAsync(_ayse, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new KeptSessionDto(Now.AddHours(-2), Now.AddHours(-1), null, Now.AddDays(14), SignInMethod.Passkey, "Safari on iPhone")]);
        _devices
            .Setup(d => d.ListAsync(_ayse, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new KnownBrowserDto(Now.AddDays(-30), Now.AddHours(-2))]);
        _passkeys
            .Setup(p => p.ListAsync(_ayse, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new PasskeyDto("credential-id", "iPhone", new DateTimeOffset(Now.AddDays(-10)), Synced: true)]);
    }

    public void Dispose() => _database.Dispose();

    private async Task<MyDataDto> DownloadAsync(Guid? caller = null)
    {
        await using var context = _database.CreateContext();
        var names = new Dictionary<Guid, string> { [_mehmet] = "Mehmet Kaya", [_okan] = "Okan Demir", [_admin] = "Selin Admin" };
        return await new GetMyDataQueryHandler(
                context,
                new FakeCurrentUser(caller ?? _ayse, Roles.Employee),
                _accounts.Object,
                _sessions.Object,
                _devices.Object,
                _passkeys.Object,
                new FakeIdentityService(names),
                new FakeTimeProvider(new DateTimeOffset(Now)))
            .Handle(new GetMyDataQuery(), CancellationToken.None);
    }

    [Fact]
    public async Task It_has_the_account_and_how_they_sign_in_on_the_office_clock()
    {
        var data = await DownloadAsync();

        data.TimeZone.Should().Be("Europe/Istanbul");
        data.GeneratedAt.Should().Be(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.FromHours(3)));
        data.Account.Should().Be(new MyAccount(
            _ayse, "Ayşe", "Yılmaz", "ayse@company.example", Roles.Employee, AccountStatus.Active, "Okan Demir",
            new DateTimeOffset(2026, 9, 1, 9, 0, 0, TimeSpan.FromHours(3)), "tr"));
        data.SignIns.Should().ContainSingle().Which.Should().Be(new MySignIn(
            new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.FromHours(3)),
            new DateTimeOffset(2026, 12, 14, 11, 0, 0, TimeSpan.FromHours(3)),
            null,
            new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.FromHours(3)),
            SignInMethod.Passkey,
            "Safari on iPhone"));
        data.Browsers.Should().ContainSingle().Which.FirstSeenAt.Offset.Should().Be(TimeSpan.FromHours(3));
        data.Passkeys.Should().ContainSingle().Which.Should().Be(new MyPasskey(
            "iPhone", new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.FromHours(3)), true));
    }

    [Fact]
    public async Task It_has_their_bookings_invitations_and_everything_else_and_none_of_anyone_elses()
    {
        var desk = await _database.AddResourceAsync("Desk 5-02");
        var room = await _database.AddResourceAsync("Meeting Room B");
        var mine = await _database.AddReservationAsync(desk.Id, Now.AddDays(1), Now.AddDays(1).AddHours(8), userId: _ayse);
        var theirs = await _database.AddReservationAsync(room.Id, Now.AddDays(2), Now.AddDays(2).AddHours(1), userId: _mehmet);
        await _database.AddReservationAsync(room.Id, Now.AddDays(3), Now.AddDays(3).AddHours(1), userId: _mehmet);
        await using (var context = _database.CreateContext())
        {
            context.ReservationAttendees.AddRange(
                new ReservationAttendee { ReservationId = mine.Id, UserId = _mehmet, Response = AttendeeResponse.Accepted },
                new ReservationAttendee
                {
                    ReservationId = theirs.Id, UserId = _ayse, Response = AttendeeResponse.Declined, RespondedAt = Now,
                    DeclineReason = "On leave",
                });
            context.ReservationSeries.AddRange(Series(_ayse), Series(_mehmet));
            context.WaitlistEntries.AddRange(Waiting(room.Id, _ayse), Waiting(room.Id, _mehmet));
            context.InboxMessages.AddRange(
                Message(_ayse, InboxMessageKind.MeetingInvitation, _mehmet),
                Message(_mehmet, InboxMessageKind.MeetingDeclined, _ayse));
            context.IssueReports.AddRange(
                new IssueReport
                {
                    ResourceId = room.Id, ReportedByUserId = _ayse, Category = IssueCategory.Projector,
                    Description = "No signal", CreatedAt = Now.AddDays(-1),
                    Photo = new IssueReportPhoto { ContentType = "image/png", Data = TestImages.Png(4, 4) },
                },
                new IssueReport { ResourceId = room.Id, ReportedByUserId = _mehmet, Description = "Cold", CreatedAt = Now });
            context.Visits.AddRange(Visit(_ayse, "Deniz Kaya"), Visit(_mehmet, "Ece Arslan"));
            context.FavoriteResources.AddRange(
                new FavoriteResource { UserId = _ayse, ResourceId = desk.Id, CreatedAt = Now },
                new FavoriteResource { UserId = _mehmet, ResourceId = room.Id, CreatedAt = Now });
            await context.SaveChangesAsync();
        }

        var data = await DownloadAsync();

        var booking = data.Bookings.Should().ContainSingle().Subject;
        booking.Resource.Should().Be("Desk 5-02");
        booking.Start.Should().Be(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.FromHours(3)));
        booking.Invited.Should().Equal(new MyInvitee("Mehmet Kaya", AttendeeResponse.Accepted));
        data.Invitations.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            BookingId = theirs.Id,
            Resource = "Meeting Room B",
            Organizer = "Mehmet Kaya",
            Response = AttendeeResponse.Declined,
            DeclineReason = "On leave",
        });
        data.Series.Should().ContainSingle();
        data.WaitingList.Should().ContainSingle().Which.Resource.Should().Be("Meeting Room B");
        data.Inbox.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Kind = InboxMessageKind.MeetingInvitation,
            From = "Mehmet Kaya",
        });
        data.ProblemReports.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Description = "No signal",
            Category = IssueCategory.Projector,
            HasPhoto = true,
        });
        data.Visitors.Should().ContainSingle().Which.Name.Should().Be("Deniz Kaya");
        data.Favourites.Should().ContainSingle().Which.Resource.Should().Be("Desk 5-02");
    }

    [Fact]
    public async Task Someone_who_chose_nothing_has_no_choices_or_calendar_link_and_empty_lists()
    {
        var data = await DownloadAsync();

        data.NotificationChoices.Should().BeNull();
        data.CalendarLink.Should().BeNull();
        data.Bookings.Should().BeEmpty();
        data.History.Should().BeEmpty();
    }

    [Fact]
    public async Task Devices_and_the_calendar_link_say_only_that_there_is_one_never_their_secrets()
    {
        await using (var context = _database.CreateContext())
        {
            context.PushSubscriptions.Add(new PushSubscription
            {
                UserId = _ayse,
                Endpoint = "https://web.push.apple.com/QGuPsdSecretPath",
                P256dh = "BPublicKeyOfTheDevice",
                Auth = "secretauth",
                SavedAt = Now,
            });
            context.CalendarFeeds.Add(new CalendarFeed { UserId = _ayse, TokenHash = "FEEDTOKENHASH", CreatedAt = Now, LastFetchedAt = Now });
            context.NotificationPreferences.Add(new NotificationPreferences
            {
                UserId = _ayse, Meetings = false, QuietFrom = new TimeOnly(22, 0), QuietUntil = new TimeOnly(7, 0), UpdatedAt = Now,
            });
            await context.SaveChangesAsync();
        }

        var data = await DownloadAsync();

        data.NotificationDevices.Should().Equal(new MyNotificationDevice("web.push.apple.com", new DateTimeOffset(Now).ToOffset(TimeSpan.FromHours(3))));
        data.CalendarLink.Should().NotBeNull();
        data.NotificationChoices!.Meetings.Should().BeFalse();
        data.NotificationChoices.QuietFrom.Should().Be(new TimeOnly(22, 0));
        var file = JsonSerializer.Serialize(data);
        file.Should().NotContain("QGuPsdSecretPath").And.NotContain("BPublicKeyOfTheDevice").And.NotContain("secretauth")
            .And.NotContain("FEEDTOKENHASH").And.NotContain("credential-id");
    }

    [Fact]
    public async Task The_history_has_what_they_did_and_what_was_done_to_their_account_and_nothing_else()
    {
        await using (var context = _database.CreateContext())
        {
            context.AuditEntries.AddRange(
                Entry(_ayse, AuditEntityTypes.Reservation, Guid.NewGuid().ToString(), "Desk 5-02"),
                Entry(_admin, AuditEntityTypes.User, _ayse.ToString(), "Ayşe Yılmaz"),
                Entry(_admin, AuditEntityTypes.UserRole, $"{_ayse}|{Guid.NewGuid()}", Roles.Manager),
                Entry(_admin, AuditEntityTypes.User, _mehmet.ToString(), "Mehmet Kaya"),
                Entry(_mehmet, AuditEntityTypes.Reservation, Guid.NewGuid().ToString(), "Meeting Room B"));
            await context.SaveChangesAsync();
        }

        var data = await DownloadAsync();

        data.History.Select(h => (h.What, h.Label, h.ByMe)).Should().Equal(
            (AuditEntityTypes.UserRole, Roles.Manager, false),
            (AuditEntityTypes.User, "Ayşe Yılmaz", false),
            (AuditEntityTypes.Reservation, "Desk 5-02", true));
        data.History[0].Changes.ValueKind.Should().Be(JsonValueKind.Array);
        data.History[0].Changes[0].GetProperty("property").GetString().Should().Be("Status");
    }

    private static ReservationSeries Series(Guid owner) => new()
    {
        UserId = owner,
        Frequency = RecurrenceFrequency.Weekly,
        Interval = 1,
        DaysOfWeek = WeekDays.Monday,
        Until = new DateOnly(2027, 1, 31),
        TimeZone = "Europe/Istanbul",
        CreatedAt = Now,
    };

    private static WaitlistEntry Waiting(Guid resourceId, Guid person) => new()
    {
        ResourceId = resourceId,
        UserId = person,
        StartDateTime = Now.AddDays(4),
        EndDateTime = Now.AddDays(4).AddHours(1),
        CreatedAt = Now,
    };

    private static InboxMessage Message(Guid recipient, InboxMessageKind kind, Guid sender) => new()
    {
        RecipientId = recipient,
        SenderId = sender,
        Kind = kind,
        ResourceName = "Meeting Room B",
        StartDateTime = Now.AddDays(2),
        EndDateTime = Now.AddDays(2).AddHours(1),
        CreatedAt = Now,
    };

    private static Visit Visit(Guid host, string visitor) => new()
    {
        HostUserId = host,
        VisitorName = visitor,
        ExpectedAt = Now.AddHours(2),
        TokenHash = new string('A', 64),
        CreatedAt = Now,
    };

    // Written a minute apart, in the order given, as the history would have them.
    private int _entries;

    private AuditEntry Entry(Guid by, string type, string id, string label) => new()
    {
        At = Now.AddMinutes(_entries++),
        Actor = AuditActor.User,
        UserId = by,
        EntityType = type,
        EntityId = id,
        Action = AuditAction.Updated,
        Label = label,
        Changes = """[{"property":"Status","old":"Confirmed","new":"Cancelled"}]""",
    };
}
