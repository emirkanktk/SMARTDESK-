using FluentAssertions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Features.ClosedDays.Commands.AddPublicHolidays;
using SmartDesk.Application.Features.ClosedDays.Common;
using SmartDesk.Application.Features.ClosedDays.Queries.GetPublicHolidays;
using SmartDesk.Domain.Constants;
using SmartDesk.Domain.Enums;
using SmartDesk.Tests.TestSupport;

namespace SmartDesk.Tests.ClosedDays;

// Turkey's public holidays (ADR-0071): the calendar, and closing the office on a year's in one go.
public sealed class PublicHolidayTests : IDisposable
{
    // Wednesday 20 May 2026, 08:00: the year's Ramazan Bayramı is past, its Kurban Bayramı to come.
    private static readonly DateOnly Today = new(2026, 5, 20);
    private static readonly FakeCurrentUser Admin = new(Guid.NewGuid(), Roles.Admin);

    private readonly SqliteTestDatabase _database = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(At(Today, 8)));

    public PublicHolidayTests() => _database.OfficeInAsync("UTC").GetAwaiter().GetResult();

    public void Dispose() => _database.Dispose();

    private static DateTime At(DateOnly day, double hour) => day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(hour);

    private static readonly TimeOnly One = new(13, 0);

    [Fact]
    public void The_years_national_and_religious_holidays_with_their_eves_from_13_00()
    {
        TurkishPublicHolidays.Of(2026).Select(h => (h.Date, h.Name, h.ClosesAt)).Should().Equal(
            (new DateOnly(2026, 1, 1), "New Year's Day", null),
            (new DateOnly(2026, 3, 19), "Ramadan Feast eve", One),
            (new DateOnly(2026, 3, 20), "Ramadan Feast, day 1", null),
            (new DateOnly(2026, 3, 21), "Ramadan Feast, day 2", null),
            (new DateOnly(2026, 3, 22), "Ramadan Feast, day 3", null),
            (new DateOnly(2026, 4, 23), "National Sovereignty and Children's Day", null),
            (new DateOnly(2026, 5, 1), "Labour and Solidarity Day", null),
            (new DateOnly(2026, 5, 19), "Commemoration of Atatürk, Youth and Sports Day", null),
            (new DateOnly(2026, 5, 26), "Feast of the Sacrifice eve", One),
            (new DateOnly(2026, 5, 27), "Feast of the Sacrifice, day 1", null),
            (new DateOnly(2026, 5, 28), "Feast of the Sacrifice, day 2", null),
            (new DateOnly(2026, 5, 29), "Feast of the Sacrifice, day 3", null),
            (new DateOnly(2026, 5, 30), "Feast of the Sacrifice, day 4", null),
            (new DateOnly(2026, 7, 15), "Democracy and National Unity Day", null),
            (new DateOnly(2026, 8, 30), "Victory Day", null),
            (new DateOnly(2026, 10, 28), "Republic Day eve", One),
            (new DateOnly(2026, 10, 29), "Republic Day", null));
    }

    [Fact]
    public void Two_holidays_on_one_day_share_it_with_both_names()
    {
        using var _ = UiCulture.Use("tr-TR");

        var holidays = TurkishPublicHolidays.Of(2027);

        holidays.Should().HaveCount(16);
        holidays.Where(h => h.Date.Month == 3).Select(h => (h.Date.Day, h.Name, h.ClosesAt)).Should().Equal(
            (8, "Ramazan Bayramı arifesi", One),
            (9, "Ramazan Bayramı 1. gün", null),
            (10, "Ramazan Bayramı 2. gün", null),
            (11, "Ramazan Bayramı 3. gün", null));
        holidays.Should().ContainSingle(h => h.Date == new DateOnly(2027, 5, 19)).Which.Name
            .Should().Be("Atatürk'ü Anma, Gençlik ve Spor Bayramı · Kurban Bayramı 4. gün");
        holidays.Should().ContainSingle(h => h.Date == new DateOnly(2027, 5, 15)).Which.ClosesAt.Should().Be(One);
    }

    [Fact]
    public void A_year_whose_religious_holidays_arent_published_isnt_known()
    {
        var result = new GetPublicHolidaysQueryValidator().Validate(new GetPublicHolidaysQuery(2028));

        result.Errors.Should().ContainSingle().Which.ErrorMessage.Should().Be(
            "Turkey's public holidays for 2028 aren't known yet: the dates of the religious holidays are published about a year ahead. Known years: 2026, 2027.");
        new AddPublicHolidaysCommandValidator().Validate(new AddPublicHolidaysCommand(2027)).IsValid.Should().BeTrue();
    }

    [Fact]
    public async Task The_years_list_says_which_are_closed_already_past_or_have_bookings_on_them()
    {
        await _database.AddClosedDayAsync(new DateOnly(2026, 10, 29), "Republic Day (office)");
        var desk = await _database.AddResourceAsync("Desk 1");
        await _database.AddReservationAsync(desk.Id, At(new DateOnly(2026, 7, 15), 10), At(new DateOnly(2026, 7, 15), 11));
        await _database.AddReservationAsync(desk.Id, At(new DateOnly(2026, 5, 26), 14), At(new DateOnly(2026, 5, 26), 15));
        await _database.AddReservationAsync(desk.Id, At(new DateOnly(2026, 5, 26), 9), At(new DateOnly(2026, 5, 26), 10));

        await using var context = _database.CreateContext();
        var holidays = await new GetPublicHolidaysQueryHandler(context, TestClosedDays.Closing(context, Admin, _clock))
            .Handle(new GetPublicHolidaysQuery(2026), CancellationToken.None);

        holidays.Should().HaveCount(17);
        holidays.Where(h => h.Past).Should().HaveCount(8).And.OnlyContain(h => h.Date < Today && h.Bookings == 0);
        holidays.Should().ContainSingle(h => h.Added).Which.Date.Should().Be(new DateOnly(2026, 10, 29));
        holidays.Single(h => h.Date == new DateOnly(2026, 7, 15)).Bookings.Should().Be(1);
        holidays.Single(h => h.Date == new DateOnly(2026, 5, 26)).Bookings.Should().Be(1, "the eve keeps its morning");
    }

    [Fact]
    public async Task Adding_the_years_holidays_closes_those_to_come_the_office_isnt_closed_on_yet()
    {
        await _database.AddClosedDayAsync(new DateOnly(2026, 10, 29), "Republic Day (office)");
        var desk = await _database.AddResourceAsync("Desk 1");
        var booking = await _database.AddReservationAsync(desk.Id, At(new DateOnly(2026, 7, 15), 10), At(new DateOnly(2026, 7, 15), 11));

        var refused = await FluentActions.Awaiting(() => AddAsync(2026, cancel: false)).Should().ThrowAsync<ConflictException>();
        refused.Which.Code.Should().Be(ConflictCodes.ClosedDayHasBookings);

        var added = await AddAsync(2026, cancel: true);

        added.Select(d => d.Date.ToString("MM-dd")).Should().Equal(
            "05-26", "05-27", "05-28", "05-29", "05-30", "07-15", "08-30", "10-28");
        added[0].ClosesAt.Should().Be(One);
        await using var context = _database.CreateContext();
        (await context.ClosedDays.CountAsync()).Should().Be(9);
        (await context.ClosedDays.SingleAsync(d => d.Date == new DateOnly(2026, 10, 29))).Name.Should().Be("Republic Day (office)");
        (await context.Reservations.SingleAsync(r => r.Id == booking.Id)).Status.Should().Be(ReservationStatus.Cancelled);

        (await AddAsync(2026, cancel: false)).Should().BeEmpty("there's nothing left to close");
    }

    private async Task<IReadOnlyList<ClosedDayDto>> AddAsync(int year, bool cancel)
    {
        await using var context = _database.CreateContext();
        return await new AddPublicHolidaysCommandHandler(context, TestClosedDays.Closing(context, Admin, _clock))
            .Handle(new AddPublicHolidaysCommand(year, cancel), CancellationToken.None);
    }
}
