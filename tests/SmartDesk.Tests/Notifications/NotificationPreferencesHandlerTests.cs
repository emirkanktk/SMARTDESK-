using FluentAssertions;
using FluentValidation.TestHelper;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Moq;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.Notifications.Commands.SaveNotificationPreferences;
using SmartDesk.Application.Features.Notifications.Common;
using SmartDesk.Application.Features.Notifications.Queries.GetNotificationPreferences;
using SmartDesk.Domain.Constants;
using SmartDesk.Tests.TestSupport;

namespace SmartDesk.Tests.Notifications;

// Someone's own notification preferences, read and saved (ADR-0072).
public sealed class NotificationPreferencesHandlerTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 10, 8, 9, 0, 0, DateTimeKind.Utc);
    private static readonly TimeOnly SummaryAt = new(8, 30);

    private readonly SqliteTestDatabase _database = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(Now));
    private readonly IMorningSummaryTime _summaryTime = Mock.Of<IMorningSummaryTime>(t => t.At == SummaryAt);
    private readonly FakeCurrentUser _ayse = new(Guid.NewGuid(), Roles.Employee);

    public void Dispose() => _database.Dispose();

    private async Task<NotificationPreferencesDto> GetAsync(FakeCurrentUser user)
    {
        await using var context = _database.CreateContext();
        return await new GetNotificationPreferencesQueryHandler(context, user, _summaryTime)
            .Handle(new GetNotificationPreferencesQuery(), CancellationToken.None);
    }

    private async Task<NotificationPreferencesDto> SaveAsync(FakeCurrentUser user, SaveNotificationPreferencesCommand command)
    {
        await using var context = _database.CreateContext();
        return await new SaveNotificationPreferencesCommandHandler(context, user, _summaryTime, _clock)
            .Handle(command, CancellationToken.None);
    }

    private static SaveNotificationPreferencesCommand Everything(TimeOnly? quietFrom = null, TimeOnly? quietUntil = null) =>
        new(true, true, true, true, true, true, quietFrom, quietUntil);

    [Fact]
    public async Task Someone_who_never_chose_has_every_kind_and_no_quiet_hours()
    {
        var preferences = await GetAsync(_ayse);

        preferences.Should().Be(new NotificationPreferencesDto(
            true, true, true, true, true, true, null, null, SummaryAt, "Europe/Istanbul"));
        await using var context = _database.CreateContext();
        (await context.NotificationPreferences.AnyAsync()).Should().BeFalse("reading saves nothing");
    }

    [Fact]
    public async Task Saving_keeps_them_for_that_person_alone_and_saving_again_changes_them()
    {
        var saved = await SaveAsync(_ayse, Everything(new TimeOnly(22, 0), new TimeOnly(7, 0)) with { Meetings = false });

        saved.Meetings.Should().BeFalse();
        saved.QuietFrom.Should().Be(new TimeOnly(22, 0));
        (await GetAsync(_ayse)).Should().Be(saved);
        (await GetAsync(new FakeCurrentUser(Guid.NewGuid(), Roles.Employee))).Meetings
            .Should().BeTrue("someone else's are their own");

        _clock.Advance(TimeSpan.FromHours(1));
        var again = await SaveAsync(_ayse, Everything() with { MorningSummary = false });

        again.Should().Match<NotificationPreferencesDto>(p =>
            !p.MorningSummary && p.Meetings && p.QuietFrom == null && p.QuietUntil == null);
        await using var context = _database.CreateContext();
        var row = await context.NotificationPreferences.SingleAsync();
        row.UserId.Should().Be(_ayse.UserId!.Value);
        row.UpdatedAt.Should().Be(Now.AddHours(1));
    }

    [Fact]
    public async Task Only_someone_signed_in_has_them()
    {
        var nobody = new FakeCurrentUser(null);

        await FluentActions.Awaiting(() => GetAsync(nobody)).Should().ThrowAsync<UnauthorizedException>();
        await FluentActions.Awaiting(() => SaveAsync(nobody, Everything())).Should().ThrowAsync<UnauthorizedException>();
    }

    [Fact]
    public void Quiet_hours_have_both_ends_on_the_quarter_hour_and_arent_empty()
    {
        var validator = new SaveNotificationPreferencesCommandValidator();

        validator.TestValidate(Everything()).ShouldNotHaveAnyValidationErrors();
        validator.TestValidate(Everything(new TimeOnly(22, 0), new TimeOnly(7, 0))).ShouldNotHaveAnyValidationErrors();
        validator.TestValidate(Everything(new TimeOnly(22, 0))).ShouldHaveValidationErrorFor(x => x.QuietFrom);
        validator.TestValidate(Everything(null, new TimeOnly(7, 0))).ShouldHaveValidationErrorFor(x => x.QuietFrom);
        validator.TestValidate(Everything(new TimeOnly(22, 10), new TimeOnly(7, 0))).ShouldHaveValidationErrorFor(x => x.QuietFrom);
        validator.TestValidate(Everything(new TimeOnly(22, 0), new TimeOnly(7, 5))).ShouldHaveValidationErrorFor(x => x.QuietUntil);
        validator.TestValidate(Everything(new TimeOnly(8, 0), new TimeOnly(8, 0))).ShouldHaveValidationErrorFor(x => x.QuietUntil);
    }
}
