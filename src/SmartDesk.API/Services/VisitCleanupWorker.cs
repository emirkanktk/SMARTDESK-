using SmartDesk.Application.Features.Visits.Commands.ForgetOldVisits;

namespace SmartDesk.API.Services;

// Lets go of old visits, and their visitors' names (ADR-0069): every Visits:IntervalSeconds (an
// hour by default; a visit goes a month after its time, so an hour more or less is nothing) it
// runs ForgetOldVisitsCommand in a fresh scope. Set Visits:Enabled to false to switch it off.
public sealed class VisitCleanupWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    TimeProvider timeProvider,
    ILogger<VisitCleanupWorker> logger)
    : PeriodicCommandWorker<ForgetOldVisitsCommand>(scopeFactory, configuration, timeProvider, "Visits", defaultIntervalSeconds: 3600)
{
    protected override void LogDone(int count) =>
        logger.LogInformation("{Count} old visit(s) forgotten", count);

    protected override void LogFailed(Exception exception, TimeSpan retryIn) =>
        logger.LogWarning(exception, "Forgetting old visits failed; retrying in {Interval}", retryIn);
}
