using SmartDesk.Application.Resources;

namespace SmartDesk.Application.Features.ClosedDays.Common;

// Turkey's public holidays (ADR-0071), as Law 2429 sets them: the national ones on fixed
// dates, and Ramazan Bayramı (three days) and Kurban Bayramı (four) on the dates the Presidency
// of Religious Affairs (Diyanet) publishes about a year ahead - so a year is known only once
// they're out. Each holiday's eve, and Republic Day's, is a half day: closed from 13:00.
public static class TurkishPublicHolidays
{
    public static readonly TimeOnly EveClosesAt = new(13, 0);

    // The first day of each religious holiday, by year, from Diyanet's calendar. Add next year's
    // here once it's published.
    private static readonly SortedDictionary<int, (DateOnly Ramazan, DateOnly Kurban)> Religious = new()
    {
        [2026] = (new DateOnly(2026, 3, 20), new DateOnly(2026, 5, 27)),
        [2027] = (new DateOnly(2027, 3, 9), new DateOnly(2027, 5, 16)),
    };

    private const int RamazanDays = 3;
    private const int KurbanDays = 4;

    public static IReadOnlyCollection<int> KnownYears => Religious.Keys;

    public static bool IsKnown(int year) => Religious.ContainsKey(year);

    // The year's holidays, earliest first, named in the request's language; a day two of them
    // share is one, with both their names, closed all day if either is.
    public static IReadOnlyList<PublicHoliday> Of(int year)
    {
        var (ramazan, kurban) = Religious[year];
        var holidays = new List<PublicHoliday>
        {
            new(new DateOnly(year, 1, 1), Messages.Holiday_NewYear, null),
            new(new DateOnly(year, 4, 23), Messages.Holiday_Sovereignty, null),
            new(new DateOnly(year, 5, 1), Messages.Holiday_Labour, null),
            new(new DateOnly(year, 5, 19), Messages.Holiday_Youth, null),
            new(new DateOnly(year, 7, 15), Messages.Holiday_Democracy, null),
            new(new DateOnly(year, 8, 30), Messages.Holiday_Victory, null),
            new(new DateOnly(year, 10, 28), Messages.Holiday_RepublicEve, EveClosesAt),
            new(new DateOnly(year, 10, 29), Messages.Holiday_Republic, null),
            new(ramazan.AddDays(-1), Messages.Holiday_RamazanEve, EveClosesAt),
            new(kurban.AddDays(-1), Messages.Holiday_KurbanEve, EveClosesAt),
        };
        holidays.AddRange(Enumerable.Range(0, RamazanDays)
            .Select(i => new PublicHoliday(ramazan.AddDays(i), string.Format(Messages.Holiday_Ramazan, i + 1), null)));
        holidays.AddRange(Enumerable.Range(0, KurbanDays)
            .Select(i => new PublicHoliday(kurban.AddDays(i), string.Format(Messages.Holiday_Kurban, i + 1), null)));

        return holidays
            .GroupBy(h => h.Date)
            .Select(day => new PublicHoliday(
                day.Key,
                string.Join(" · ", day.Select(h => h.Name)),
                day.Any(h => h.ClosesAt is null) ? null : day.Min(h => h.ClosesAt)))
            .OrderBy(h => h.Date)
            .ToList();
    }
}

// A day off: closed all day, or from ClosesAt on.
public sealed record PublicHoliday(DateOnly Date, string Name, TimeOnly? ClosesAt);
