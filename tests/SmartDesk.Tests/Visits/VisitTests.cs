using FluentAssertions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.Inbox.Common;
using SmartDesk.Application.Features.LobbyScreens.Commands.CreateLobbyScreen;
using SmartDesk.Application.Features.LobbyScreens.Queries.GetLobby;
using SmartDesk.Application.Features.Visits.Commands.CancelVisit;
using SmartDesk.Application.Features.Visits.Commands.CreateVisit;
using SmartDesk.Application.Features.Visits.Commands.ForgetOldVisits;
using SmartDesk.Application.Features.Visits.Commands.NewVisitLink;
using SmartDesk.Application.Features.Visits.Commands.RecordInvitationStep;
using SmartDesk.Application.Features.Visits.Commands.RecordVisitStep;
using SmartDesk.Application.Features.Visits.Common;
using SmartDesk.Application.Features.Visits.Queries.GetInvitation;
using SmartDesk.Application.Features.Visits.Queries.GetVisits;
using SmartDesk.Domain.Constants;
using SmartDesk.Domain.Enums;
using SmartDesk.Domain.Rules;
using SmartDesk.Infrastructure;
using SmartDesk.Tests.TestSupport;

namespace SmartDesk.Tests.Visits;

// Visitors (ADR-0069): registered by their host with a link shown once; with it they open their
// invitation and say they've arrived, and their host is told; reception sees the day's.
public sealed class VisitTests : IDisposable
{
    // Wednesday 9 December 2026, 10:00 in Istanbul (UTC+3).
    private static readonly DateTime NowUtc = new(2026, 12, 9, 7, 0, 0, DateTimeKind.Utc);
    private const string Istanbul = "Europe/Istanbul";

    private static readonly FakeCurrentUser Lutfi = new(Guid.NewGuid(), Roles.Employee);
    private static readonly FakeCurrentUser Zeynep = new(Guid.NewGuid(), Roles.Employee);
    private static readonly FakeCurrentUser Admin = new(Guid.NewGuid(), Roles.Admin);
    private static readonly FakeCurrentUser Nobody = new(null);

    private readonly SqliteTestDatabase _database = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(NowUtc));
    private readonly FrontendLinks _links = new(Options.Create(new AppOptions { FrontendUrl = "http://localhost:4200" }));
    private readonly Mock<IInboxNotifier> _inbox = new();
    private readonly List<InboxMessageDto> _sent = [];
    private readonly FakeIdentityService _names = new(new Dictionary<Guid, string>
    {
        [Lutfi.UserId!.Value] = "Lütfi Akdağ",
        [Zeynep.UserId!.Value] = "Zeynep Kaya",
        [Admin.UserId!.Value] = "Selin Aydın",
    });

    public VisitTests()
    {
        _inbox
            .Setup(n => n.MessagesSentAsync(It.IsAny<IReadOnlyList<InboxMessageDto>>(), It.IsAny<CancellationToken>()))
            .Callback((IReadOnlyList<InboxMessageDto> messages, CancellationToken _) => _sent.AddRange(messages))
            .Returns(Task.CompletedTask);
    }

    public void Dispose() => _database.Dispose();

    private VisitSteps Steps(SmartDesk.Infrastructure.Persistence.SmartDeskDbContext context, FakeCurrentUser caller) =>
        new(context, caller, _names, _inbox.Object, _clock);

    private async Task<NewVisitDto> RegisterAsync(
        FakeCurrentUser? host = null,
        string name = "Ayşe Yılmaz",
        string? company = "Acme",
        double inHours = 1,
        string? note = null,
        bool welcome = false)
    {
        await using var context = _database.CreateContext();
        return await new CreateVisitCommandHandler(context, host ?? Lutfi, _links, _clock)
            .Handle(new CreateVisitCommand(name, company, NowUtc.AddHours(inHours), note, welcome), CancellationToken.None);
    }

    private async Task<VisitInvitationDto> InvitationAsync(Guid visitId, string? token)
    {
        await using var context = _database.CreateContext();
        return await new GetInvitationQueryHandler(Steps(context, Nobody), _names, _clock)
            .Handle(new GetInvitationQuery(visitId, token), CancellationToken.None);
    }

    private async Task<VisitInvitationDto> VisitorSaysAsync(Guid visitId, string? token, VisitStep step)
    {
        await using var context = _database.CreateContext();
        return await new RecordInvitationStepCommandHandler(Steps(context, Nobody), _names, _clock)
            .Handle(new RecordInvitationStepCommand(visitId, token, step), CancellationToken.None);
    }

    private async Task<VisitDto> HostSaysAsync(FakeCurrentUser caller, Guid visitId, VisitStep step)
    {
        await using var context = _database.CreateContext();
        return await new RecordVisitStepCommandHandler(Steps(context, caller), caller)
            .Handle(new RecordVisitStepCommand(visitId, step), CancellationToken.None);
    }

    private async Task CancelAsync(FakeCurrentUser caller, Guid visitId)
    {
        await using var context = _database.CreateContext();
        await new CancelVisitCommandHandler(context, Steps(context, caller))
            .Handle(new CancelVisitCommand(visitId), CancellationToken.None);
    }

    private async Task<LobbyDto> LobbyAsync()
    {
        await using var context = _database.CreateContext();
        var screen = await new CreateLobbyScreenCommandHandler(context, _links, _clock)
            .Handle(new CreateLobbyScreenCommand($"Entrance {Guid.NewGuid():N}", null), CancellationToken.None);
        return await new GetLobbyQueryHandler(context, _links, _names, _clock)
            .Handle(new GetLobbyQuery(TokenOf(screen.Link), Istanbul), CancellationToken.None);
    }

    private static string TokenOf(string link) => link[(link.IndexOf('#') + 1)..];

    private static string TokenOf(NewVisitDto created) => TokenOf(created.Link);

    [Fact]
    public async Task A_visitor_is_registered_with_a_link_shown_once_and_only_its_hash_kept()
    {
        var created = await RegisterAsync(name: "  Ayşe Yılmaz  ", company: "  ", note: " Ask for me at the desk. ", welcome: true);

        created.Visit.HostId.Should().Be(Lutfi.UserId!.Value);
        created.Visit.VisitorName.Should().Be("Ayşe Yılmaz");
        created.Visit.VisitorCompany.Should().BeNull();
        created.Visit.Note.Should().Be("Ask for me at the desk.");
        created.Visit.WelcomeOnLobby.Should().BeTrue();
        created.Visit.ExpectedAt.Should().Be(NowUtc.AddHours(1));
        created.Visit.ArrivedAt.Should().BeNull();
        created.Link.Should().MatchRegex($"^http://localhost:4200/visit/{created.Visit.Id}#[0-9a-f]{{64}}$");

        await using var context = _database.CreateContext();
        var stored = await context.Visits.SingleAsync();
        stored.TokenHash.Should().Be(VisitRules.HashToken(TokenOf(created)));
        stored.TokenHash.Should().NotBe(TokenOf(created));
    }

    [Theory]
    [InlineData("", "Acme", null)]
    [InlineData("Ayşe\u0007", "Acme", null)]
    [InlineData("Ayşe", "Acme\n", null)]
    [InlineData("Ayşe", null, "Bell \u0000")]
    public void A_visitor_needs_a_name_and_no_control_characters(string name, string? company, string? note)
    {
        var result = new CreateVisitCommandValidator().Validate(new CreateVisitCommand(name, company, NowUtc, note, false));

        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void A_note_may_have_lines_and_the_lengths_have_limits()
    {
        var validator = new CreateVisitCommandValidator();

        validator.Validate(new CreateVisitCommand("Ayşe", null, NowUtc, "Gate B.\r\nThird floor.", false)).IsValid.Should().BeTrue();
        validator.Validate(new CreateVisitCommand(new string('a', VisitRules.MaxNameLength + 1), null, NowUtc, null, false))
            .IsValid.Should().BeFalse();
        validator.Validate(new CreateVisitCommand("Ayşe", new string('a', VisitRules.MaxCompanyLength + 1), NowUtc, null, false))
            .IsValid.Should().BeFalse();
        validator.Validate(new CreateVisitCommand("Ayşe", null, NowUtc, new string('a', VisitRules.MaxNoteLength + 1), false))
            .IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task A_visit_may_be_registered_from_an_hour_ago_until_ninety_days_on()
    {
        (await RegisterAsync(inHours: -0.9)).Visit.Should().NotBeNull();
        (await RegisterAsync(inHours: VisitRules.MaxDaysAhead * 24)).Visit.Should().NotBeNull();

        var late = () => RegisterAsync(inHours: -1.1);
        var far = () => RegisterAsync(inHours: VisitRules.MaxDaysAhead * 24 + 1);

        (await late.Should().ThrowAsync<ValidationException>())
            .Which.Errors.Should().ContainSingle(e => e.PropertyName == "ExpectedAt");
        (await far.Should().ThrowAsync<ValidationException>())
            .Which.Errors.Should().ContainSingle(e => e.PropertyName == "ExpectedAt" && e.ErrorMessage.Contains("90"));
    }

    [Fact]
    public async Task One_person_has_at_most_so_many_visitors_still_to_come()
    {
        await using (var context = _database.CreateContext())
        {
            for (var i = 0; i < VisitRules.MaxUpcomingPerHost; i++)
            {
                context.Visits.Add(new SmartDesk.Domain.Entities.Visit
                {
                    Id = Guid.CreateVersion7(),
                    HostUserId = Lutfi.UserId!.Value,
                    VisitorName = $"Visitor {i}",
                    ExpectedAt = NowUtc.AddDays(1 + i % 10),
                    TokenHash = new string('a', 64),
                    CreatedAt = NowUtc,
                });
            }

            // Gone already, or past: not in the count.
            context.Visits.Add(new SmartDesk.Domain.Entities.Visit
            {
                Id = Guid.CreateVersion7(),
                HostUserId = Lutfi.UserId!.Value,
                VisitorName = "Yesterday's",
                ExpectedAt = NowUtc.AddDays(-1),
                TokenHash = new string('b', 64),
                CreatedAt = NowUtc,
            });
            await context.SaveChangesAsync();
        }

        var oneMore = () => RegisterAsync();

        (await oneMore.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(ConflictCodes.VisitsFull);
        (await RegisterAsync(host: Zeynep)).Visit.Should().NotBeNull();
    }

    [Fact]
    public async Task The_link_opens_the_invitation_and_nothing_else_does()
    {
        var created = await RegisterAsync(note: "Gate B, then the third floor.");
        var other = await RegisterAsync(name: "Mert Can");

        var invitation = await InvitationAsync(created.Visit.Id, TokenOf(created));

        invitation.VisitorName.Should().Be("Ayşe Yılmaz");
        invitation.VisitorCompany.Should().Be("Acme");
        invitation.HostName.Should().Be("Lütfi Akdağ");
        invitation.Note.Should().Be("Gate B, then the third floor.");
        invitation.Now.Should().Be(NowUtc);
        invitation.ArrivalOpensAt.Should().Be(NowUtc.AddHours(1) - VisitRules.ArrivalOpensBefore);
        invitation.ArrivalClosesAt.Should().Be(NowUtc.AddHours(1) + VisitRules.ArrivalClosesAfter);

        foreach (var token in new[] { null, "", "not-hex", TokenOf(created).ToUpperInvariant(), TokenOf(other), new string('0', 64) })
        {
            var open = () => InvitationAsync(created.Visit.Id, token);
            await open.Should().ThrowAsync<NotFoundException>();
        }
    }

    [Fact]
    public async Task A_visitor_who_arrives_tells_their_host_once()
    {
        var created = await RegisterAsync();

        var invitation = await VisitorSaysAsync(created.Visit.Id, TokenOf(created), VisitStep.Arrived);
        _clock.Advance(TimeSpan.FromMinutes(1));
        var again = await VisitorSaysAsync(created.Visit.Id, TokenOf(created), VisitStep.Arrived);

        invitation.ArrivedAt.Should().Be(NowUtc);
        again.ArrivedAt.Should().Be(NowUtc);
        var message = _sent.Should().ContainSingle().Which;
        message.RecipientId.Should().Be(Lutfi.UserId!.Value);
        message.Kind.Should().Be(InboxMessageKind.VisitorArrived);
        message.ResourceName.Should().Be("Ayşe Yılmaz");
        message.Note.Should().Be("Acme");
        message.StartDateTime.Should().Be(NowUtc);
        message.SenderId.Should().BeNull();
        message.ReservationId.Should().BeNull();

        await using var context = _database.CreateContext();
        (await context.InboxMessages.CountAsync()).Should().Be(1);
        (await context.Visits.SingleAsync()).ArrivedAt.Should().Be(NowUtc);
    }

    [Fact]
    public async Task A_visitors_link_says_they_have_arrived_only_around_their_time()
    {
        var tomorrow = await RegisterAsync(inHours: 24);
        var early = () => VisitorSaysAsync(tomorrow.Visit.Id, TokenOf(tomorrow), VisitStep.Arrived);
        (await early.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(ConflictCodes.VisitClosed);

        var soon = await RegisterAsync(inHours: 2);
        (await VisitorSaysAsync(soon.Visit.Id, TokenOf(soon), VisitStep.Arrived)).ArrivedAt.Should().Be(NowUtc);

        var past = await RegisterAsync(inHours: 0);
        _clock.Advance(VisitRules.ArrivalClosesAfter);
        var late = () => VisitorSaysAsync(past.Visit.Id, TokenOf(past), VisitStep.Arrived);
        (await late.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(ConflictCodes.VisitClosed);

        await using var context = _database.CreateContext();
        (await context.Visits.CountAsync(v => v.ArrivedAt != null)).Should().Be(1);
    }

    [Fact]
    public async Task The_host_saying_so_tells_nobody_and_an_admin_saying_so_tells_the_host()
    {
        var own = await RegisterAsync(inHours: 30);
        var atReception = await RegisterAsync(name: "Mert Can", company: null, inHours: 30);

        (await HostSaysAsync(Lutfi, own.Visit.Id, VisitStep.Arrived)).ArrivedAt.Should().Be(NowUtc);
        _sent.Should().BeEmpty();

        (await HostSaysAsync(Admin, atReception.Visit.Id, VisitStep.Arrived)).ArrivedAt.Should().Be(NowUtc);
        var message = _sent.Should().ContainSingle().Which;
        message.RecipientId.Should().Be(Lutfi.UserId!.Value);
        message.SenderId.Should().Be(Admin.UserId!.Value);
        message.SenderName.Should().Be("Selin Aydın");
        message.ResourceName.Should().Be("Mert Can");
        message.Note.Should().BeNull();
    }

    [Fact]
    public async Task Someone_elses_visit_is_theirs_and_reception_s_only()
    {
        var created = await RegisterAsync();

        var arrive = () => HostSaysAsync(Zeynep, created.Visit.Id, VisitStep.Arrived);
        var cancel = () => CancelAsync(Zeynep, created.Visit.Id);
        var link = async () =>
        {
            await using var context = _database.CreateContext();
            await new NewVisitLinkCommandHandler(context, Steps(context, Zeynep), _links)
                .Handle(new NewVisitLinkCommand(created.Visit.Id), CancellationToken.None);
        };

        await arrive.Should().ThrowAsync<ForbiddenAccessException>();
        await cancel.Should().ThrowAsync<ForbiddenAccessException>();
        await link.Should().ThrowAsync<ForbiddenAccessException>();
        var unknown = () => HostSaysAsync(Lutfi, Guid.NewGuid(), VisitStep.Arrived);
        await unknown.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task A_visitor_leaves_once_they_have_arrived()
    {
        var created = await RegisterAsync();

        var tooSoon = () => VisitorSaysAsync(created.Visit.Id, TokenOf(created), VisitStep.Left);
        (await tooSoon.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(ConflictCodes.VisitNotArrived);

        await VisitorSaysAsync(created.Visit.Id, TokenOf(created), VisitStep.Arrived);
        _clock.Advance(TimeSpan.FromHours(2));
        var left = await VisitorSaysAsync(created.Visit.Id, TokenOf(created), VisitStep.Left);
        _clock.Advance(TimeSpan.FromMinutes(5));
        var again = await HostSaysAsync(Admin, created.Visit.Id, VisitStep.Left);

        left.LeftAt.Should().Be(NowUtc.AddHours(2));
        again.LeftAt.Should().Be(NowUtc.AddHours(2));
        _sent.Should().ContainSingle(m => m.Kind == InboxMessageKind.VisitorArrived);
    }

    [Fact]
    public async Task A_visit_is_called_off_before_its_visitor_arrives_and_its_link_with_it()
    {
        var created = await RegisterAsync();
        var arrived = await RegisterAsync(name: "Mert Can");
        await HostSaysAsync(Lutfi, arrived.Visit.Id, VisitStep.Arrived);

        await CancelAsync(Admin, created.Visit.Id);
        var cancelArrived = () => CancelAsync(Lutfi, arrived.Visit.Id);

        (await cancelArrived.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(ConflictCodes.VisitArrived);
        var open = () => InvitationAsync(created.Visit.Id, TokenOf(created));
        await open.Should().ThrowAsync<NotFoundException>();
        await using var context = _database.CreateContext();
        (await context.Visits.SingleAsync()).Id.Should().Be(arrived.Visit.Id);
    }

    [Fact]
    public async Task A_new_link_stops_the_old_one()
    {
        var created = await RegisterAsync();

        NewVisitDto renewed;
        await using (var context = _database.CreateContext())
        {
            renewed = await new NewVisitLinkCommandHandler(context, Steps(context, Lutfi), _links)
                .Handle(new NewVisitLinkCommand(created.Visit.Id), CancellationToken.None);
        }

        renewed.Visit.Id.Should().Be(created.Visit.Id);
        TokenOf(renewed).Should().NotBe(TokenOf(created));
        (await InvitationAsync(created.Visit.Id, TokenOf(renewed))).VisitorName.Should().Be("Ayşe Yılmaz");
        var old = () => InvitationAsync(created.Visit.Id, TokenOf(created));
        await old.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Everyone_lists_their_own_visitors_and_reception_a_days_with_their_hosts()
    {
        await RegisterAsync(name: "Later", inHours: 5);
        await RegisterAsync(name: "Sooner", inHours: 1);
        await RegisterAsync(host: Zeynep, name: "Zeynep's", inHours: 3);
        // 01:00 on Thursday in Istanbul, though still Wednesday in UTC.
        await RegisterAsync(name: "Tomorrow", inHours: 15);

        IReadOnlyList<VisitDto> mine;
        IReadOnlyList<VisitDto> today;
        await using (var context = _database.CreateContext())
        {
            var handler = new GetVisitsQueryHandler(context, Lutfi, _names, _clock);
            mine = await handler.Handle(new GetMyVisitsQuery(), CancellationToken.None);
            today = await new GetVisitsQueryHandler(context, Admin, _names, _clock)
                .Handle(new GetVisitsOnDayQuery(null, Istanbul), CancellationToken.None);
        }

        mine.Select(v => v.VisitorName).Should().Equal("Tomorrow", "Later", "Sooner");
        mine.Should().OnlyContain(v => v.HostName == null);
        today.Select(v => (v.VisitorName, v.HostName)).Should().Equal(
            ("Sooner", "Lütfi Akdağ"), ("Zeynep's", "Zeynep Kaya"), ("Later", "Lütfi Akdağ"));
    }

    [Fact]
    public void A_day_for_reception_is_a_real_one_in_a_real_zone()
    {
        var validator = new GetVisitsOnDayQueryValidator();

        validator.Validate(new GetVisitsOnDayQuery(new DateOnly(2026, 12, 9), Istanbul)).IsValid.Should().BeTrue();
        validator.Validate(new GetVisitsOnDayQuery(null, "Mars/Olympus")).IsValid.Should().BeFalse();
        validator.Validate(new GetVisitsOnDayQuery(new DateOnly(1900, 1, 1), Istanbul)).IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task Visits_go_a_month_after_their_time()
    {
        await RegisterAsync(name: "Gone", inHours: 0);
        await RegisterAsync(name: "Kept", inHours: 2);
        _clock.Advance(VisitRules.KeptFor + TimeSpan.FromHours(1));

        int forgotten;
        await using (var context = _database.CreateContext())
        {
            forgotten = await new ForgetOldVisitsCommandHandler(context, _clock)
                .Handle(new ForgetOldVisitsCommand(), CancellationToken.None);
        }

        forgotten.Should().Be(1);
        await using var check = _database.CreateContext();
        (await check.Visits.Select(v => v.VisitorName).ToListAsync()).Should().Equal("Kept");
    }

    [Fact]
    public async Task The_lobby_greets_a_visitor_just_arrived_by_first_names_when_their_host_asks()
    {
        var greeted = await RegisterAsync(name: "Ayşe Nur Yılmaz", welcome: true);
        var quiet = await RegisterAsync(name: "Mert Can", welcome: false);
        await VisitorSaysAsync(greeted.Visit.Id, TokenOf(greeted), VisitStep.Arrived);
        await VisitorSaysAsync(quiet.Visit.Id, TokenOf(quiet), VisitStep.Arrived);

        var lobby = await LobbyAsync();

        lobby.Welcomes.Should().ContainSingle().Which.Should().Be(new LobbyWelcomeDto(greeted.Visit.Id, "Ayşe", "Lütfi"));

        // Ten minutes on, or once they've left, it's over.
        _clock.Advance(VisitRules.WelcomeFor);
        (await LobbyAsync()).Welcomes.Should().BeEmpty();

        var later = await RegisterAsync(name: "Can", welcome: true);
        await VisitorSaysAsync(later.Visit.Id, TokenOf(later), VisitStep.Arrived);
        (await LobbyAsync()).Welcomes.Should().ContainSingle();
        await VisitorSaysAsync(later.Visit.Id, TokenOf(later), VisitStep.Left);
        (await LobbyAsync()).Welcomes.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Ayşe Nur Yılmaz", "Ayşe")]
    [InlineData("  Mert  ", "Mert")]
    [InlineData("someone@example.com", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_first_name_is_a_names_first_word_and_never_an_address(string? name, string? first)
    {
        VisitRules.FirstName(name).Should().Be(first);
    }

    [Fact]
    public async Task A_visitor_isnt_expected_while_the_office_is_shut()
    {
        await _database.AddClosedDayAsync(new DateOnly(2026, 12, 10), "Founders' Day");
        await _database.AddClosedDayAsync(new DateOnly(2026, 12, 11), "Founders' Day eve", new TimeOnly(13, 0));

        var refused = await FluentActions.Awaiting(() => RegisterAsync(inHours: 24)).Should().ThrowAsync<ValidationException>();
        refused.Which.Errors.Should().ContainSingle().Which.Should().Match<FluentValidation.Results.ValidationFailure>(e =>
            e.PropertyName == "ExpectedAt" && e.ErrorMessage == "The office is closed on Thursday 10 December 2026: Founders' Day.");
        await FluentActions.Awaiting(() => RegisterAsync(inHours: 52)).Should().ThrowAsync<ValidationException>();
        await RegisterAsync(inHours: 50);
    }
}
