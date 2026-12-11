using FluentAssertions;
using SmartDesk.Application.Features.BookingRules.Common;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;
using SmartDesk.Tests.TestSupport;

namespace SmartDesk.Tests.BookingRules;

// The days the office is closed or closes early (ADR-0071), worked out for instants in UTC.
public class OfficeClosureTests
{
    // Republic Day's eve, Wednesday 28 October 2026, closes at 13:00; the day itself is closed.
    // Istanbul is UTC+3 all year.
    private static readonly DateOnly Eve = new(2026, 10, 28);
    private static readonly DateOnly Republic = new(2026, 10, 29);
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

    private const WeekDays Weekdays =
        WeekDays.Monday | WeekDays.Tuesday | WeekDays.Wednesday | WeekDays.Thursday | WeekDays.Friday;

    private static readonly OfficeWeek Office = OfficeWeek.Of(
        new OfficeHours { TimeZone = "Europe/Istanbul", OpensAt = new TimeOnly(9, 0), ClosesAt = new TimeOnly(18, 0), Workdays = Weekdays },
        closedDays:
        [
            new ClosedDay { Date = Eve, Name = "Republic Day eve", ClosesAt = new TimeOnly(13, 0) },
            new ClosedDay { Date = Republic, Name = "Republic Day" },
        ]);

    // A local time in Istanbul, as UTC.
    private static DateTime Local(DateOnly day, double hour) =>
        day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(hour - 3);

    [Fact]
    public void OnADayItsClosed_TheOfficeHasNoHours()
    {
        Office.HoursOn(Republic).Should().BeNull();
        Office.Covers(Local(Republic, 10), Local(Republic, 11)).Should().BeFalse();
    }

    [Fact]
    public void OnADayItClosesEarly_ItsHoursEndThen()
    {
        Office.HoursOn(Eve).Should().Be((Local(Eve, 9), Local(Eve, 13)));
        Office.Covers(Local(Eve, 9), Local(Eve, 13)).Should().BeTrue();
        Office.Covers(Local(Eve, 12), Local(Eve, 14)).Should().BeFalse();
    }

    [Fact]
    public void ClosingEarlierThanItOpens_IsClosingAllDay()
    {
        var office = Office with
        {
            Closures = new Dictionary<DateOnly, OfficeClosure> { [Eve] = new(Eve, "Power cut", new TimeOnly(8, 0)) },
        };

        office.HoursOn(Eve).Should().BeNull();
    }

    [Fact]
    public void OpenBetween_LeavesOutWhatTheClosedDaysTake()
    {
        var from = Local(Eve.AddDays(-1), 0);
        var to = Local(Republic.AddDays(2), 0);

        Office.OpenBetween(from, to).Should().Equal(
            (Local(Eve.AddDays(-1), 9), Local(Eve.AddDays(-1), 18)),
            (Local(Eve, 9), Local(Eve, 13)),
            (Local(Republic.AddDays(1), 9), Local(Republic.AddDays(1), 18)));
    }

    [Theory]
    [InlineData(-1, 20, 0, 1, false)]   // the night before the eve, which closes only at 13:00
    [InlineData(0, 20, 1, 1, true)]     // the eve's evening, into the closed day
    [InlineData(1, 20, 1, 21, true)]    // the closed day's evening: shut all day, whatever the hours
    [InlineData(0, 9, 0, 13, false)]    // the eve's morning
    [InlineData(0, 12, 0, 13.25, true)] // past the eve's closing
    [InlineData(2, 9, 2, 10, false)]    // the day after
    public void ABookingRunsIntoAClosedDay_WhenItOverlapsTheTimeTheOfficeIsShut(
        int fromDay, double fromHour, int toDay, double toHour, bool runsInto)
    {
        var closure = Office.ClosureDuring(Local(Eve.AddDays(fromDay), fromHour), Local(Eve.AddDays(toDay), toHour));

        (closure is not null).Should().Be(runsInto);
    }

    [Fact]
    public void TheFirstClosedDayABookingRunsInto_IsTheOneItsToldAbout()
    {
        Office.ClosureDuring(Local(Eve, 12), Local(Republic, 12))!.Name.Should().Be("Republic Day eve");
    }

    [Fact]
    public void WhenTheOfficeNextShuts_IsWhenTheNextClosedDayBegins_OrNowWhenItHas()
    {
        Office.NextShut(Local(Eve, 10)).Should().Be(Local(Eve, 13));
        Office.NextShut(Local(Republic, 10)).Should().Be(Local(Republic, 10));
        Office.NextShut(Local(Republic.AddDays(1), 0)).Should().BeNull();
    }

    [Fact]
    public void ShutBetween_IsTheClosedDaysTime_CutToTheStretchAskedAbout()
    {
        Office.ShutBetween(Local(Eve, 12), Local(Republic, 12)).Should().Equal(
            (Local(Eve, 13), Local(Republic, 0)),
            (Local(Republic, 0), Local(Republic, 12)));
    }

    [Theory]
    [InlineData("en-US", "The office is closed on Thursday 29 October 2026: Republic Day.", "The office closes at 13:00 on Wednesday 28 October 2026: Republic Day eve.")]
    [InlineData("tr-TR", "Ofis 29 Ekim 2026 Perşembe günü kapalı: Republic Day.", "Ofis 28 Ekim 2026 Çarşamba günü saat 13:00 itibarıyla kapalı: Republic Day eve.")]
    public void WhyABookingCantBeMade_SaysTheDayAndWhy(string culture, string closed, string closesEarly)
    {
        using var _ = UiCulture.Use(culture);

        Office.Closures[Republic].Refusal.Should().Be(closed);
        Office.Closures[Eve].Refusal.Should().Be(closesEarly);
    }

    [Fact]
    public void ADateOfASeries_IsSkippedWithTheClosedDaysName()
    {
        Office.Closures[Republic].DateRefusal.Should().Be("The office is closed that day: Republic Day.");
        Office.Closures[Eve].DateRefusal.Should().Be("The office closes at 13:00 that day: Republic Day eve.");
    }

    // --- The rules (BookingLimits) ---

    private static BookingLimits Limits(bool officeHoursOnly) =>
        new(Guid.NewGuid(), "Desk", null, null, null, officeHoursOnly, Office);

    private static readonly DateTime Now = Local(Eve.AddDays(-7), 8);

    [Fact]
    public void NothingIsBookedWhileTheOfficeIsShut_WhateverTheKind()
    {
        Limits(officeHoursOnly: false).TimeProblems(Local(Republic, 20), Local(Republic, 21), Now)
            .Should().ContainSingle().Which.Should().Be(("StartDateTime", Office.Closures[Republic].Refusal));
        Limits(officeHoursOnly: false).TimeProblems(Local(Eve, 9), Local(Eve, 13), Now).Should().BeEmpty();
    }

    [Fact]
    public void ForAKindKeptToOfficeHours_TheClosedDayIsTheReasonGiven()
    {
        Limits(officeHoursOnly: true).TimeProblems(Local(Eve, 12), Local(Eve, 14), Now)
            .Should().ContainSingle().Which.Message.Should().Be(Office.Closures[Eve].Refusal);
        Limits(officeHoursOnly: true).TimeProblems(Local(Eve, 8), Local(Eve, 10), Now)
            .Should().ContainSingle().Which.Message.Should().StartWith("Desk bookings must be within office hours");
    }

    [Fact]
    public void OfABookingUnderWay_OnlyWhatsStillToComeIsAskedAbout()
    {
        // Under way since before the eve closed, as it was cut short to end then.
        var now = Local(Eve, 13);

        Limits(officeHoursOnly: false).TimeProblems(Local(Eve, 9), Local(Eve, 13), now).Should().BeEmpty();
    }

    [Fact]
    public void ABookingRunsLongerOnlyUntilTheOfficeShuts()
    {
        var limits = Limits(officeHoursOnly: false);

        limits.LatestEnd(Local(Eve, 9)).Should().Be(Local(Eve, 13));
        limits.RunningOnProblem(Local(Eve, 9), Local(Eve, 14)).Should().Be(Office.Closures[Eve].Refusal);
        limits.RunningOnProblem(Local(Eve, 9), Local(Eve, 13)).Should().BeNull();
    }
}
