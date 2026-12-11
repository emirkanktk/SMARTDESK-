using SmartDesk.Application.Features.Notifications.Commands.SendMorningSummaries;

namespace SmartDesk.API.Services;

// Sends each working day's morning summary (ADR-0072): every MorningSummary:IntervalSeconds (a
// minute by default) it runs SendMorningSummariesCommand in a fresh scope, which does something only
// once a day, from MorningSummary:At. Set MorningSummary:Enabled to false to switch it off.
public sealed class MorningSummaryWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    TimeProvider timeProvider,
    ILogger<MorningSummaryWorker> logger)
    : PeriodicCommandWorker<SendMorningSummariesCommand>(scopeFactory, configuration, timeProvider, "MorningSummary", defaultIntervalSeconds: 60)
{
    protected override void LogDone(int count) =>
        logger.LogInformation("Morning summary sent to {Count} person(s)", count);

    protected override void LogFailed(Exception exception, TimeSpan retryIn) =>
        logger.LogWarning(exception, "Sending the morning summary failed; retrying in {Interval}", retryIn);
}
