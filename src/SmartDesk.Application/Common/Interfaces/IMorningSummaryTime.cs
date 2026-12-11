namespace SmartDesk.Application.Common.Interfaces;

// When each working day's morning summary goes, on the office's clock (ADR-0072): configuration
// (MorningSummary:At, 08:30 by default), so a demo can send one in a minute's time.
public interface IMorningSummaryTime
{
    TimeOnly At { get; }
}
