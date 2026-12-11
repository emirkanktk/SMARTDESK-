using FluentAssertions;
using FluentValidation;
using Microsoft.Extensions.Time.Testing;
using Moq;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.BookingRules.Common;
using SmartDesk.Application.Features.Reports.Queries.GetUsageReport;
using SmartDesk.Application.Features.Reservations.Commands.CreateReservation;
using SmartDesk.Application.Features.Reservations.Commands.ExtendReservation;
using SmartDesk.Application.Features.Reservations.Common;
using SmartDesk.Application.Features.Reservations.Queries.GetExtensionOptions;
using SmartDesk.Application.Features.Reservations.Queries.GetSeriesPreview;
using SmartDesk.Application.Features.Resources.Queries.GetAvailableResources;
using SmartDesk.Application.Features.Waitlist.Commands.JoinWaitlist;
using SmartDesk.Domain.Constants;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;
using SmartDesk.Infrastructure.Persistence.Seed;
using SmartDesk.Tests.TestSupport;

namespace SmartDesk.Tests.ClosedDays;

// Every way of booking keeps to the days the office is closed (ADR-0071), whatever the kind of
// resource; and so does everything that offers times.
public sealed class ClosedDayBookingTests : IDisposable
{
    // Monday 5 October 2026, 08:00. The office keeps to UTC here, so the times read as they are.
    private static readonly DateTime Now = new(2026, 10, 5, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Eve = new(2026, 10, 28);
    private static readonly DateOnly Republic = new(2026, 10, 29);

    private static readonly FakeCurrentUser Ayse = new(Guid.NewGuid(), Roles.Employee);
    private static readonly FakeCurrentUser Mehmet = new(Guid.NewGuid(), Roles.Employee);

    private readonly SqliteTestDatabase _database = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(Now));

    public ClosedDayBookingTests()
    {
        _database.OfficeInAsync("UTC").GetAwaiter().GetResult();
        _database.AddClosedDayAsync(Eve, "Republic Day eve", new TimeOnly(13, 0)).GetAwaiter().GetResult();
        _database.AddClosedDayAsync(Republic).GetAwaiter().GetResult();
    }

    public void Dispose() => _database.Dispose();

    private static DateTime At(DateOnly day, double hour) => day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(hour);

    private async Task<ReservationDto> BookAsync(Guid resourceId, DateTime start, DateTime end, FakeCurrentUser? user = null)
    {
        var caller = user ?? Ayse;
        await using var context = _database.CreateContext();
        return await new CreateReservationCommandHandler(
                context, caller, new FakeIdentityService(), Mock.Of<IReservationNotifier>(), TestInvitations.For(context, caller),
                TestPolicy.For(context, _clock), TestApprovals.For(context, _clock))
            .Handle(new CreateReservationCommand(resourceId, start, end, null), CancellationToken.None);
    }

    private static async Task<FluentValidation.Results.ValidationFailure> RefusedAsync(Func<Task> act) =>
        (await act.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainSingle().Subject;

    [Fact]
    public async Task Nothing_is_booked_while_the_office_is_shut_whatever_the_kind()
    {
        var car = await _database.AddResourceAsync("Company Car", ResourceTypeSeedData.CompanyCarId, capacity: 4);
        var desk = await _database.AddResourceAsync("Desk 1", ResourceTypeSeedData.DeskId, capacity: 1);

        var evening = await RefusedAsync(() => BookAsync(car.Id, At(Republic, 20), At(Republic, 21)));
        evening.PropertyName.Should().Be("StartDateTime");
        evening.ErrorMessage.Should().Be("The office is closed on Thursday 29 October 2026: Republic Day.");
        (await RefusedAsync(() => BookAsync(car.Id, At(Eve, 22), At(Republic, 1)))).ErrorMessage.Should().Contain("Republic Day eve");
        (await RefusedAsync(() => BookAsync(desk.Id, At(Republic, 9), At(Republic, 10)))).ErrorMessage.Should().Contain("Republic Day");

        await BookAsync(car.Id, At(Republic.AddDays(1), 0), At(Republic.AddDays(1), 2));
    }

    [Fact]
    public async Task A_day_that_closes_early_is_booked_in_its_morning_only()
    {
        var desk = await _database.AddResourceAsync("Desk 1", ResourceTypeSeedData.DeskId, capacity: 1);

        await BookAsync(desk.Id, At(Eve, 9), At(Eve, 13));

        (await RefusedAsync(() => BookAsync(desk.Id, At(Eve, 13), At(Eve, 14)))).ErrorMessage
            .Should().Be("The office closes at 13:00 on Wednesday 28 October 2026: Republic Day eve.");
    }

    [Fact]
    public async Task A_series_skips_its_dates_on_the_closed_days()
    {
        var room = await _database.AddResourceAsync("Board Room");
        await using var context = _database.CreateContext();

        var preview = await new GetSeriesPreviewQueryHandler(context, Ayse, TestPolicy.For(context, _clock))
            .Handle(
                new GetSeriesPreviewQuery(room.Id, At(Eve.AddDays(-1), 12), At(Eve.AddDays(-1), 14), RecurrenceFrequency.Daily, Republic.AddDays(1), "UTC"),
                CancellationToken.None);

        preview.Dates.Select(d => (d.Free, d.Code, d.Reason)).Should().Equal(
            (true, null, null),
            (false, ConflictCodes.OfficeClosed, "The office closes at 13:00 that day: Republic Day eve."),
            (false, ConflictCodes.OfficeClosed, "The office is closed that day: Republic Day."),
            (true, null, null));
    }

    [Fact]
    public async Task Running_longer_stops_when_the_office_shuts()
    {
        var desk = await _database.AddResourceAsync("Desk 1", ResourceTypeSeedData.DeskId, capacity: 1);
        var booking = await _database.AddReservationAsync(desk.Id, At(Eve, 11), At(Eve, 12.5), userId: Ayse.UserId);
        _clock.SetUtcNow(new DateTimeOffset(At(Eve, 12.25)));

        await using (var context = _database.CreateContext())
        {
            (await new GetExtensionOptionsQueryHandler(context, Ayse, _clock, TestPolicy.For(context, _clock))
                .Handle(new GetExtensionOptionsQuery(booking.Id), CancellationToken.None)).Minutes.Should().Equal(15, 30);
        }

        await using var extend = _database.CreateContext();
        var tooLate = await FluentActions.Awaiting(() => new ExtendReservationCommandHandler(
                    extend, Ayse, new FakeIdentityService(), Mock.Of<IReservationNotifier>(), _clock,
                    TestInvitations.For(extend, Ayse, clock: _clock), TestPolicy.For(extend, _clock))
                .Handle(new ExtendReservationCommand(60) { Id = booking.Id }, CancellationToken.None))
            .Should().ThrowAsync<ConflictException>();
        tooLate.Which.Message.Should().Be("The office closes at 13:00 on Wednesday 28 October 2026: Republic Day eve.");
    }

    [Fact]
    public async Task The_search_finds_nothing_while_the_office_is_shut()
    {
        await _database.AddResourceAsync("Board Room");

        (await SearchAsync(At(Republic, 10), At(Republic, 11))).Should().BeEmpty();
        (await SearchAsync(At(Eve, 10), At(Eve, 11))).Should().Equal("Board Room");
    }

    private async Task<IReadOnlyList<string>> SearchAsync(DateTime start, DateTime end)
    {
        await using var context = _database.CreateContext();
        var found = await new GetAvailableResourcesQueryHandler(context, Ayse, TestAccess.Reader(), TestPolicy.For(context, _clock))
            .Handle(new GetAvailableResourcesQuery(start, end), CancellationToken.None);
        return found.Select(r => r.Name).ToList();
    }

    [Fact]
    public async Task The_times_suggested_instead_keep_clear_of_the_closed_days()
    {
        var room = await _database.AddResourceAsync("Board Room");
        await BookAsync(room.Id, At(Eve, 11), At(Eve, 13), Mehmet);
        var command = new CreateReservationCommand(room.Id, At(Eve, 11), At(Eve, 12), null);

        await using var context = _database.CreateContext();
        var policy = TestPolicy.For(context, _clock);
        var handler = new CreateReservationCommandHandler(
            context, Ayse, new FakeIdentityService(), Mock.Of<IReservationNotifier>(), TestInvitations.For(context, Ayse), policy,
            TestApprovals.For(context, _clock));
        var behavior = new BookingSuggestionsBehavior<CreateReservationCommand>(new BookingSuggester(context, Ayse, _clock, policy));
        var conflict = await FluentActions.Awaiting(() => behavior.Handle(command, ct => handler.Handle(command, ct), CancellationToken.None))
            .Should().ThrowAsync<ConflictException>();

        var times = conflict.Which.Suggestions.Should().BeOfType<BookingSuggestions>().Subject.Times;
        times.Should().NotBeEmpty().And.OnlyContain(t => t.End <= At(Eve, 13) || t.Start >= At(Republic, 24));
    }

    [Fact]
    public async Task The_waiting_list_takes_no_place_on_a_closed_day()
    {
        var room = await _database.AddResourceAsync("Board Room");
        await using var context = _database.CreateContext();

        var refused = await RefusedAsync(() => new JoinWaitlistCommandHandler(context, Ayse, _clock, TestPolicy.For(context, _clock))
            .Handle(new JoinWaitlistCommand(room.Id, At(Republic, 10), At(Republic, 11)), CancellationToken.None));

        refused.PropertyName.Should().Be("StartDateTime");
    }

    [Fact]
    public async Task The_usage_report_measures_against_the_days_the_office_was_open()
    {
        var room = await _database.AddResourceAsync("Board Room");
        await _database.AddReservationAsync(room.Id, At(Eve, 9), At(Eve, 13), userId: Ayse.UserId);
        await using var context = _database.CreateContext();

        var report = await new GetUsageReportQueryHandler(context, new FakeIdentityService())
            .Handle(new GetUsageReportQuery(Eve, Republic, "UTC"), CancellationToken.None);

        report.WorkingHoursPerResource.Should().Be(4, "the eve's morning was all the office was open");
        report.Resources.Should().ContainSingle().Which.Utilization.Should().Be(1);
    }
}
