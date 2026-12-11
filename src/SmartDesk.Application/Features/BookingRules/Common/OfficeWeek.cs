using System.Globalization;
using SmartDesk.Application.Common.Extensions;
using SmartDesk.Application.Features.Reservations.Common;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;

namespace SmartDesk.Application.Features.BookingRules.Common;

// The office's hours (ADR-0046) in a time zone, for instants in UTC. The hours keep to the local
// clock: the office opens at 09:00 on either side of a clock change. With them, the days it's
// closed or closes early (ADR-0071) - those whoever made it loaded, which are those the times
// it's asked about fall on. Pure, so the rules are easy to test.
public sealed record OfficeWeek(TimeZoneInfo Zone, TimeOnly Opens, TimeOnly Closes, WeekDays Days)
{
    private static readonly IReadOnlyDictionary<DateOnly, OfficeClosure> NoClosures = new Dictionary<DateOnly, OfficeClosure>();

    // The days it's closed, or closes early, by their date on its calendar.
    public IReadOnlyDictionary<DateOnly, OfficeClosure> Closures { get; init; } = NoClosures;

    // The office's hours in their own zone, or in another: the usage report reads them in the
    // zone it's asked for, as it reads its days - and its closed days with them.
    public static OfficeWeek Of(OfficeHours hours, TimeZoneInfo? zone = null, IEnumerable<ClosedDay>? closedDays = null) =>
        new(zone ?? TimeZoneInfo.FindSystemTimeZoneById(hours.TimeZone), hours.OpensAt, hours.ClosesAt, hours.Workdays)
        {
            Closures = closedDays is null ? NoClosures : closedDays.ToDictionary(d => d.Date, OfficeClosure.Of),
        };

    public bool IsWorkday(DayOfWeek day) => Days.HasFlag(RecurrenceRules.Flag(day));

    // When the office opens and closes on a local date, in UTC, on a day it keeps its hours.
    public DateTime OpensOn(DateOnly date) => Zone.LocalToUtc(date.ToDateTime(Opens));

    public DateTime ClosesOn(DateOnly date) => Zone.LocalToUtc(date.ToDateTime(Closes));

    // The local date an instant falls on, and when a local date begins.
    public DateOnly DateOf(DateTime utc) => RecurrenceRules.LocalDate(utc, Zone);

    public DateTime MidnightOf(DateOnly date) => Zone.LocalToUtc(date.ToDateTime(TimeOnly.MinValue));

    // The closed day a local date is, if it is one.
    public OfficeClosure? ClosureOn(DateOnly date) => Closures.GetValueOrDefault(date);

    // When a closed day keeps the office shut, in UTC: from midnight, or from when it closes
    // early, to the next midnight.
    public (DateTime Start, DateTime End) Shut(OfficeClosure closure) =>
        (Zone.LocalToUtc(closure.Date.ToDateTime(closure.ClosesAt ?? TimeOnly.MinValue)), MidnightOf(closure.Date.AddDays(1)));

    // When the office is open on a local date, in UTC: its hours, ended early on a day it closes
    // early; none on a day it isn't open at all.
    public (DateTime Opens, DateTime Closes)? HoursOn(DateOnly date)
    {
        if (!IsWorkday(date.DayOfWeek))
        {
            return null;
        }

        var opens = OpensOn(date);
        var closes = ClosesOn(date);
        if (ClosureOn(date) is { } closure)
        {
            closes = Min(closes, Shut(closure).Start);
        }

        return opens < closes ? (opens, closes) : null;
    }

    // Whether [start, end) lies within the hours of one day the office is open.
    public bool Covers(DateTime start, DateTime end) =>
        HoursOn(DateOf(start)) is { } hours && start >= hours.Opens && end <= hours.Closes;

    // The first closed day [start, end) runs into, whatever the hours: nothing can be booked
    // while the office is shut. Null when it runs into none.
    public OfficeClosure? ClosureDuring(DateTime start, DateTime end) =>
        Closures.Values
            .Where(closure => Shut(closure) is var shut && shut.Start < end && start < shut.End)
            .OrderBy(closure => closure.Date)
            .FirstOrDefault();

    // When the office is next shut for a closed day, from `instant` on: `instant` itself when
    // it's shut already; null when no closed day is to come.
    public DateTime? NextShut(DateTime instant) =>
        Closures.Values
            .Select(Shut)
            .Where(shut => shut.End > instant)
            .Select(shut => (DateTime?)Max(shut.Start, instant))
            .Min();

    // The stretches of [from, to) closed days keep the office shut, earliest first.
    public IReadOnlyList<(DateTime Start, DateTime End)> ShutBetween(DateTime from, DateTime to) =>
        Closures.Values
            .Select(Shut)
            .Where(shut => shut.Start < to && from < shut.End)
            .Select(shut => (Start: Max(shut.Start, from), End: Min(shut.End, to)))
            .OrderBy(shut => shut.Start)
            .ToList();

    // The hours the office is open within [from, to), earliest first.
    public IReadOnlyList<(DateTime Start, DateTime End)> OpenBetween(DateTime from, DateTime to)
    {
        var open = new List<(DateTime Start, DateTime End)>();
        for (var date = DateOf(from); date <= DateOf(to); date = date.AddDays(1))
        {
            if (HoursOn(date) is not { } hours)
            {
                continue;
            }

            var start = Max(hours.Opens, from);
            var end = Min(hours.Closes, to);
            if (start < end)
            {
                open.Add((start, end));
            }
        }

        return open;
    }

    // The rest of [from, to): the hours it's closed, earliest first.
    public IReadOnlyList<(DateTime Start, DateTime End)> ClosedBetween(DateTime from, DateTime to)
    {
        var closed = new List<(DateTime Start, DateTime End)>();
        var cursor = from;
        foreach (var (start, end) in OpenBetween(from, to))
        {
            if (start > cursor)
            {
                closed.Add((cursor, start));
            }

            cursor = end;
        }

        if (cursor < to)
        {
            closed.Add((cursor, to));
        }

        return closed;
    }

    // "Mon-Fri 09:00-18:00", with the days as the request's language shortens them: days in a
    // row from Monday on are a range, the others are listed.
    public string Describe()
    {
        var names = CultureInfo.CurrentUICulture.DateTimeFormat.AbbreviatedDayNames;
        var week = RecurrenceRules.Week;
        var days = new List<string>();
        for (var i = 0; i < week.Count; i++)
        {
            if (!IsWorkday(week[i]))
            {
                continue;
            }

            var last = i;
            while (last + 1 < week.Count && IsWorkday(week[last + 1]))
            {
                last++;
            }

            days.Add(last > i ? $"{names[(int)week[i]]}-{names[(int)week[last]]}" : names[(int)week[i]]);
            i = last;
        }

        var hours = $"{Opens.ToString("HH:mm", CultureInfo.InvariantCulture)}-{Closes.ToString("HH:mm", CultureInfo.InvariantCulture)}";
        return $"{string.Join(", ", days)} {hours}";
    }

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
}
