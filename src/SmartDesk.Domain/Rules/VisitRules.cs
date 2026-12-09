namespace SmartDesk.Domain.Rules;

// Visitors (ADR-0069).
public static class VisitRules
{
    public const int MaxNameLength = 100;

    public const int MaxCompanyLength = 100;

    public const int MaxNoteLength = 500;

    // Visits are planned days or weeks ahead, not seasons.
    public const int MaxDaysAhead = 90;

    // How many visits one person may have still to come: a busy month's worth, and more is a
    // script.
    public const int MaxUpcomingPerHost = 50;

    // A visit may be registered this long after its time: someone who turned up unannounced, or
    // is being let in late.
    public static readonly TimeSpan RegisteredLate = TimeSpan.FromHours(1);

    // A visitor may say they've arrived from a while before their time, early or caught in no
    // traffic, until well after it; outside that, their link only shows the visit. Whoever lets
    // them in - their host, or an Admin at reception - may say so at any time.
    public static readonly TimeSpan ArrivalOpensBefore = TimeSpan.FromHours(2);

    public static readonly TimeSpan ArrivalClosesAfter = TimeSpan.FromHours(12);

    // How long the lobby screens greet a visitor who's just arrived, and how many at once.
    public static readonly TimeSpan WelcomeFor = TimeSpan.FromMinutes(10);

    public const int MaxWelcomes = 3;

    // A visit, and its visitor's name with it, goes this long after its time.
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(30);

    // Its token is a lobby screen's kind: 32 random bytes as 64 hex digits, given out once and
    // kept only as its SHA-256.
    public static string NewToken() => LobbyScreenRules.NewToken();

    public static string HashToken(string token) => LobbyScreenRules.HashToken(token);

    public static bool IsWellFormed(string? token) => LobbyScreenRules.IsWellFormed(token);

    public static DateTime ArrivalOpensAt(DateTime expectedAt) => expectedAt - ArrivalOpensBefore;

    public static DateTime ArrivalClosesAt(DateTime expectedAt) => expectedAt + ArrivalClosesAfter;

    // Whether the visitor's own link may say they've arrived now.
    public static bool ArrivalOpen(DateTime expectedAt, DateTime now) =>
        now >= ArrivalOpensAt(expectedAt) && now < ArrivalClosesAt(expectedAt);

    // What a lobby screen greets someone by: the first word of their name, "Ayşe" of
    // "Ayşe Nur Yılmaz". Null for what isn't a name to greet anyone by, an email address standing
    // in for one.
    public static string? FirstName(string? name)
    {
        var first = name?.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return first is null || first.Contains('@') ? null : first;
    }
}
