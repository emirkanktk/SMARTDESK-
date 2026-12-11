namespace SmartDesk.Domain.Entities;

// A day the office is closed (ADR-0071): a public holiday, or a day of the office's own. Nothing
// can be booked for it, of any kind of resource: the office is shut. A day it closes early - a
// holiday's eve, closed from 13:00 - keeps its morning, and is closed from ClosesAt on.
public class ClosedDay
{
    public Guid Id { get; set; }

    // The day on the office's calendar, in its own time zone (OfficeHours.TimeZone). One row a
    // day: a day two holidays share has both their names.
    public DateOnly Date { get; set; }

    // Why it's closed, as everyone sees it: "Republic Day".
    public string Name { get; set; } = string.Empty;

    // When it closes, on the office's clock, on a day it closes early; null when it's closed
    // all day.
    public TimeOnly? ClosesAt { get; set; }

    // The Admin who closed it, with no foreign key across the Identity boundary; null once that
    // account is gone.
    public Guid? CreatedByUserId { get; set; }

    public DateTime CreatedAt { get; set; }
}
