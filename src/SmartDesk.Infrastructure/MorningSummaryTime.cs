using System.Globalization;
using Microsoft.Extensions.Options;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Domain.Rules;

namespace SmartDesk.Infrastructure;

// MorningSummary:At - when each working day's morning summary goes, on the office's clock
// (ADR-0072): "08:30" by default, a morning's time from 05:00 to 12:00. A demo can set the next
// minute to show one. MorningSummary:IntervalSeconds and MorningSummary:Enabled, for the job that
// sends it, are read by the API's worker.
public sealed class MorningSummaryOptions
{
    public const string SectionName = "MorningSummary";

    public string At { get; init; } = NotificationRules.DefaultSummaryAt.ToString("HH:mm", CultureInfo.InvariantCulture);

    public TimeOnly? Time =>
        TimeOnly.TryParseExact(At, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;

    public bool HasValidAt =>
        Time is { } time && time >= NotificationRules.EarliestSummaryAt && time <= NotificationRules.LatestSummaryAt;
}

public sealed class MorningSummaryTime(IOptions<MorningSummaryOptions> options) : IMorningSummaryTime
{
    public TimeOnly At => options.Value.Time ?? NotificationRules.DefaultSummaryAt;
}
