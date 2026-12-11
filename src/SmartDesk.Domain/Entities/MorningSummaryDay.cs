namespace SmartDesk.Domain.Entities;

// A working day whose morning summary (ADR-0072) has gone out. The job that sends it claims the
// day with this row before it sends anything, so the summary goes once a day, however often the
// job runs and however many servers run it.
public class MorningSummaryDay
{
    // The day on the office's calendar (OfficeHours.TimeZone).
    public DateOnly Date { get; set; }

    public DateTime SentAt { get; set; }

    // How many people it went to.
    public int Recipients { get; set; }
}
