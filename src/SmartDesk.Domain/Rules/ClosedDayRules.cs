namespace SmartDesk.Domain.Rules;

// The days the office is closed (ADR-0071).
public static class ClosedDayRules
{
    // Room for two holidays that fall on the same day, both named.
    public const int MaxNameLength = 150;

    // How far ahead a day may be closed: next year's holidays, with a year to spare; further
    // than that is more likely a typo in the year.
    public const int MaxDaysAhead = 2 * 366;
}
