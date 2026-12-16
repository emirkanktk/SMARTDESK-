using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.Accounts.Commands.AssignManager;
using SmartDesk.Application.Features.Accounts.Commands.ChangeAccountRole;
using SmartDesk.Application.Features.Accounts.Commands.ErasePersonalData;
using SmartDesk.Application.Features.Accounts.Commands.SetAccountStatus;
using SmartDesk.Application.Features.Accounts.Commands.SetTemporaryPassword;
using SmartDesk.Application.Features.Accounts.Queries.GetAccounts;
using SmartDesk.Application.Features.Audit.Common;
using SmartDesk.Application.Features.Auth.Commands.Login;
using SmartDesk.Application.Features.Reservations.Common;
using SmartDesk.Domain.Constants;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;
using SmartDesk.Tests.TestSupport;

namespace SmartDesk.Tests.Accounts;

// Erasing a former employee's personal data (ADR-0074, KVKK art. 7): who they were and what was
// only theirs goes, what's still to come is called off, what happened stays as "Former user".
public sealed class ErasePersonalDataTests : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly AccountsTestHost _host = new();
    private Guid _admin;
    private Guid _manager;
    private Guid _leaver;
    private Guid _colleague;

    public void Dispose() => _host.Dispose();

    private async Task PeopleAsync(AccountStatus leaverStatus = AccountStatus.Disabled)
    {
        _admin = await _host.AddUserAsync("admin@company.example", Roles.Admin, firstName: "Ada", lastName: "Admin");
        _manager = await _host.AddUserAsync("okan@company.example", Roles.Manager, firstName: "Okan", lastName: "Demir");
        _leaver = await _host.AddUserAsync(
            "leyla@company.example", Roles.Employee, leaverStatus, _manager, firstName: "Leyla", lastName: "Ayrılan", language: "tr");
        _colleague = await _host.AddUserAsync("mert@company.example", Roles.Employee, firstName: "Mert", lastName: "Kalan");
    }

    private Task<T> AsAdmin<T>(MediatR.IRequest<T> request) => _host.SendAsync(_admin, Roles.Admin, request);

    private Task DisableAsync(Guid id) => AsAdmin(new SetAccountStatusCommand(id, Enabled: false));

    [Fact]
    public async Task It_takes_away_who_they_were_and_every_way_of_signing_in()
    {
        await PeopleAsync(AccountStatus.Active);
        _host.DeviceToken = "leylas-browser";
        await _host.SendAnonymousAsync(new LoginCommand("leyla@company.example", AccountsTestHost.Password));
        _host.DeviceToken = null;
        await DisableAsync(_leaver);

        var erased = await AsAdmin(new ErasePersonalDataCommand(_leaver));

        erased.Should().BeEquivalentTo(new
        {
            FirstName = "",
            LastName = "",
            Email = "",
            DisplayName = "Former user",
            Status = AccountStatus.Disabled,
            Role = Roles.Employee,
            ManagerId = (Guid?)null,
            Language = (string?)null,
        });
        erased.ErasedAt.Should().NotBeNull();
        (await _host.FindAsync(_leaver)).Should().BeEquivalentTo(erased);
        using (UiCulture.Use("tr-TR"))
        {
            erased.DisplayName.Should().Be("Eski kullanıcı");
        }

        var names = await _host.WithAsync(sp =>
            sp.GetRequiredService<IIdentityService>().GetDisplayNamesAsync([_leaver], CancellationToken.None));
        names[_leaver].Should().Be("Former user");

        var login = () => _host.SendAnonymousAsync(new LoginCommand("leyla@company.example", AccountsTestHost.Password));
        await login.Should().ThrowAsync<UnauthorizedException>("the email and the password are gone");
        await using var context = _host.Database.CreateContext();
        (await context.UserSessions.CountAsync(s => s.UserId == _leaver)).Should().Be(0);
        (await context.KnownDevices.CountAsync(d => d.UserId == _leaver)).Should().Be(0);
        var row = await context.Users.AsNoTracking().SingleAsync(u => u.Id == _leaver);
        row.PasswordHash.Should().BeNull();
        row.Email.Should().Be($"{_leaver:N}@erased.invalid", "an address that can't receive mail");

        // Okan's team is one smaller, and nobody finds them by the address they have now.
        (await _host.FindAsync(_manager))!.TeamSize.Should().Be(0);
        (await AsAdmin(new GetAccountsQuery(Search: "erased"))).Should().BeEmpty();
    }

    [Fact]
    public async Task What_is_still_to_come_is_called_off_and_what_happened_stays_without_their_words()
    {
        await PeopleAsync();
        var now = DateTime.UtcNow;
        var room = await _host.Database.AddResourceAsync("Meeting Room B");
        var desk = await _host.Database.AddResourceAsync("Desk 5-02");
        var theirs = await _host.Database.AddReservationAsync(room.Id, now.AddDays(1), now.AddDays(1).AddHours(1), userId: _leaver);
        var past = await _host.Database.AddReservationAsync(desk.Id, now.AddDays(-3), now.AddDays(-3).AddHours(8), userId: _leaver);
        var meeting = await _host.Database.AddReservationAsync(room.Id, now.AddDays(2), now.AddDays(2).AddHours(1), userId: _colleague);
        var pastMeeting = await _host.Database.AddReservationAsync(room.Id, now.AddDays(-2), now.AddDays(-2).AddHours(1), userId: _colleague);
        await using (var context = _host.Database.CreateContext())
        {
            await context.Reservations.Where(r => r.Id == theirs.Id || r.Id == past.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.Note, "Dentist after"));
            context.ReservationAttendees.AddRange(
                new ReservationAttendee { ReservationId = theirs.Id, UserId = _colleague, Response = AttendeeResponse.Accepted },
                new ReservationAttendee { ReservationId = meeting.Id, UserId = _leaver },
                new ReservationAttendee
                {
                    ReservationId = pastMeeting.Id, UserId = _leaver, Response = AttendeeResponse.Declined, DeclineReason = "Sick",
                });
            context.WaitlistEntries.Add(new WaitlistEntry
            {
                ResourceId = desk.Id, UserId = _leaver, StartDateTime = now.AddDays(4), EndDateTime = now.AddDays(4).AddHours(1), CreatedAt = now,
            });
            context.FavoriteResources.Add(new FavoriteResource { UserId = _leaver, ResourceId = desk.Id, CreatedAt = now });
            context.PushSubscriptions.Add(new PushSubscription
            {
                UserId = _leaver, Endpoint = "https://push.example/leyla", P256dh = "key", Auth = "auth", SavedAt = now,
            });
            context.CalendarFeeds.Add(new CalendarFeed { UserId = _leaver, TokenHash = new string('C', 64), CreatedAt = now });
            context.NotificationPreferences.Add(new NotificationPreferences { UserId = _leaver, Meetings = false, UpdatedAt = now });
            context.InboxMessages.AddRange(
                Message(_leaver, _colleague, InboxMessageKind.MeetingInvitation, meeting.Id, note: "Bring the slides"),
                Message(_colleague, _leaver, InboxMessageKind.MeetingDeclined, pastMeeting.Id, reason: "Sick"),
                Message(_colleague, _admin, InboxMessageKind.MeetingChanged, theirs.Id, note: "Dentist after"));
            context.Visits.AddRange(
                new Visit { HostUserId = _leaver, VisitorName = "Deniz Kaya", ExpectedAt = now.AddDays(1), TokenHash = new string('A', 64), CreatedAt = now },
                new Visit
                {
                    HostUserId = _leaver, VisitorName = "Ece Arslan", ExpectedAt = now.AddDays(-1), ArrivedAt = now.AddDays(-1),
                    Note = "Bring a badge", TokenHash = new string('B', 64), CreatedAt = now,
                });
            await context.SaveChangesAsync();
        }

        await AsAdmin(new ErasePersonalDataCommand(_leaver));

        await using var after = _host.Database.CreateContext();
        var cancelled = await after.Reservations.SingleAsync(r => r.Id == theirs.Id);
        cancelled.Status.Should().Be(ReservationStatus.Cancelled);
        cancelled.Note.Should().BeNull();
        var told = await after.InboxMessages.SingleAsync(m => m.RecipientId == _colleague && m.Kind == InboxMessageKind.MeetingCancelled);
        told.Should().BeEquivalentTo(new { ReservationId = (Guid?)theirs.Id, SenderId = (Guid?)_admin, Note = (string?)null });

        var kept = await after.Reservations.SingleAsync(r => r.Id == past.Id);
        kept.Status.Should().Be(ReservationStatus.Confirmed, "what happened stays");
        kept.Note.Should().BeNull();
        (await after.ReservationAttendees.AnyAsync(a => a.ReservationId == meeting.Id)).Should().BeFalse();
        (await after.ReservationAttendees.SingleAsync(a => a.ReservationId == pastMeeting.Id && a.UserId == _leaver))
            .DeclineReason.Should().BeNull();

        (await after.WaitlistEntries.AnyAsync()).Should().BeFalse();
        (await after.FavoriteResources.AnyAsync()).Should().BeFalse();
        (await after.PushSubscriptions.AnyAsync()).Should().BeFalse();
        (await after.CalendarFeeds.AnyAsync()).Should().BeFalse();
        (await after.NotificationPreferences.AnyAsync()).Should().BeFalse();
        (await after.InboxMessages.AnyAsync(m => m.RecipientId == _leaver)).Should().BeFalse();
        (await after.InboxMessages.SingleAsync(m => m.SenderId == _leaver)).Reason.Should().BeNull();
        (await after.InboxMessages.SingleAsync(m => m.Kind == InboxMessageKind.MeetingChanged)).Note.Should().BeNull();
        var visit = await after.Visits.SingleAsync();
        visit.VisitorName.Should().Be("Ece Arslan", "a visitor who came stays; one still expected goes");
        visit.Note.Should().BeNull();

        _host.Reservations.Verify(n => n.ReservationCancelledAsync(
            It.Is<ReservationDto>(r => r.Id == theirs.Id), It.IsAny<CancellationToken>()), Times.Once);
        _host.Reservations.Verify(n => n.ReservationUpdatedAsync(
            It.Is<ReservationDto>(r => r.Id == meeting.Id), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task The_history_keeps_what_happened_but_not_their_name_notes_or_passkey_names()
    {
        await PeopleAsync();
        var now = DateTime.UtcNow;
        var room = await _host.Database.AddResourceAsync("Meeting Room B");
        var theirs = await _host.Database.AddReservationAsync(room.Id, now.AddDays(-1), now.AddDays(-1).AddHours(1), userId: _leaver);
        var others = await _host.Database.AddReservationAsync(room.Id, now.AddDays(-2), now.AddDays(-2).AddHours(1), userId: _colleague);
        await using (var context = _host.Database.CreateContext())
        {
            context.AuditEntries.AddRange(
                Entry(_admin, AuditEntityTypes.User, _leaver.ToString(), "Leyla Ayrılan", AuditAction.Created,
                    ("FirstName", null, "Leyla"), ("LastName", null, "Ayrılan"), ("Email", null, "leyla@company.example"), ("Status", null, "Active")),
                Entry(_leaver, AuditEntityTypes.Passkey, "credential-1", "Leyla's iPhone", AuditAction.Created, ("UserId", null, _leaver.ToString())),
                Entry(_colleague, AuditEntityTypes.Passkey, "credential-2", "Mert's Pixel", AuditAction.Created, ("UserId", null, _colleague.ToString())),
                Entry(_leaver, AuditEntityTypes.Reservation, theirs.Id.ToString(), "times", AuditAction.Created,
                    ("Note", null, "Dentist after"), ("UserId", null, _leaver.ToString())),
                Entry(_leaver, AuditEntityTypes.Attendee, $"{others.Id}|{_leaver}", "times", AuditAction.Updated,
                    ("DeclineReason", null, "Sick")),
                Entry(_colleague, AuditEntityTypes.Reservation, others.Id.ToString(), "times", AuditAction.Created, ("Note", null, "Team lunch")));
            await context.SaveChangesAsync();
        }

        await AsAdmin(new ErasePersonalDataCommand(_leaver));

        await using var after = _host.Database.CreateContext();
        var entries = await after.AuditEntries.AsNoTracking().ToListAsync();
        var account = entries.Single(e => e.EntityType == AuditEntityTypes.User);
        account.Label.Should().BeNull();
        Changes(account).Should().Equal(
            new AuditChange("FirstName", null, "***"),
            new AuditChange("LastName", null, "***"),
            new AuditChange("Email", null, "***"),
            new AuditChange("Status", null, "Active"));
        entries.Single(e => e.EntityId == "credential-1").Label.Should().BeNull();
        entries.Single(e => e.EntityId == "credential-2").Label.Should().Be("Mert's Pixel");
        Changes(entries.Single(e => e.EntityId == theirs.Id.ToString()))
            .Should().Contain(new AuditChange("Note", null, "***")).And.Contain(new AuditChange("UserId", null, _leaver.ToString()));
        Changes(entries.Single(e => e.EntityType == AuditEntityTypes.Attendee))
            .Should().Equal(new AuditChange("DeclineReason", null, "***"));
        Changes(entries.Single(e => e.EntityId == others.Id.ToString()))
            .Should().Equal(new AuditChange("Note", null, "Team lunch"));
        entries.Should().OnlyContain(e => !e.Changes.Contains("Leyla") && (e.Label == null || !e.Label.Contains("Leyla")));
    }

    [Fact]
    public async Task Only_a_disabled_account_with_no_team_can_be_erased()
    {
        await PeopleAsync(AccountStatus.Active);
        var pending = await _host.AddUserAsync("waiting@company.example", Roles.Employee, AccountStatus.PendingApproval);

        var active = () => AsAdmin(new ErasePersonalDataCommand(_leaver));
        var waiting = () => AsAdmin(new ErasePersonalDataCommand(pending));
        var self = () => AsAdmin(new ErasePersonalDataCommand(_admin));
        await active.Should().ThrowAsync<ConflictException>().WithMessage("*Disable it first.");
        await waiting.Should().ThrowAsync<ConflictException>().WithMessage("*Disable it first.");
        await self.Should().ThrowAsync<ConflictException>().WithMessage("*Disable it first.");

        // A manager's team has to go somewhere first: its people, and the resources set aside for it.
        await DisableAsync(_manager);
        var withTeam = () => AsAdmin(new ErasePersonalDataCommand(_manager));
        await withTeam.Should().ThrowAsync<ConflictException>().WithMessage("Okan Demir still has 1 team member(s)*");
        await AsAdmin(new AssignManagerCommand(null) { Id = _leaver });
        var room = await _host.Database.AddResourceAsync("Team room");
        await using (var context = _host.Database.CreateContext())
        {
            context.ResourceTeams.Add(new ResourceTeam { ResourceId = room.Id, TeamId = _manager });
            await context.SaveChangesAsync();
        }

        await withTeam.Should().ThrowAsync<ConflictException>().WithMessage("Okan Demir's team still has 1 resource(s)*");
        (await _host.FindAsync(_manager))!.Should().BeEquivalentTo(new { DisplayName = "Okan Demir", ErasedAt = (DateTime?)null });
    }

    [Fact]
    public async Task An_erased_account_cant_be_changed_any_more()
    {
        await PeopleAsync();
        await AsAdmin(new ErasePersonalDataCommand(_leaver));

        var changes = new Func<Task>[]
        {
            () => AsAdmin(new SetAccountStatusCommand(_leaver, Enabled: true)),
            () => AsAdmin(new SetTemporaryPasswordCommand("Brand-New-Pass-1") { Id = _leaver }),
            () => AsAdmin(new ChangeAccountRoleCommand(Roles.Manager) { Id = _leaver }),
            () => AsAdmin(new AssignManagerCommand(_manager) { Id = _leaver }),
            () => AsAdmin(new ErasePersonalDataCommand(_leaver)),
        };
        foreach (var change in changes)
        {
            await change.Should().ThrowAsync<ConflictException>().WithMessage("*erased, so it can't be changed any more.");
        }

        (await _host.FindAsync(_leaver))!.Status.Should().Be(AccountStatus.Disabled);
    }

    private static InboxMessage Message(
        Guid recipient, Guid sender, InboxMessageKind kind, Guid reservation, string? note = null, string? reason = null) => new()
    {
        RecipientId = recipient,
        SenderId = sender,
        Kind = kind,
        ReservationId = reservation,
        ResourceName = "Meeting Room B",
        StartDateTime = DateTime.UtcNow,
        EndDateTime = DateTime.UtcNow.AddHours(1),
        Note = note,
        Reason = reason,
        CreatedAt = DateTime.UtcNow,
    };

    private static AuditEntry Entry(
        Guid by, string type, string id, string label, AuditAction action, params (string Property, string? Old, string? New)[] changes) => new()
    {
        At = DateTime.UtcNow,
        Actor = AuditActor.User,
        UserId = by,
        EntityType = type,
        EntityId = id,
        Action = action,
        Label = label,
        Changes = JsonSerializer.Serialize(changes.Select(c => new AuditChange(c.Property, c.Old, c.New)), Json),
    };

    private static List<AuditChange> Changes(AuditEntry entry) =>
        JsonSerializer.Deserialize<List<AuditChange>>(entry.Changes, Json)!;
}
