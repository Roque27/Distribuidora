using Distribuidora.Backend.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionConfiguration = Distribuidora.Backend.Configuration.SessionOptions;

namespace Distribuidora.Backend.Identity.Sessions;

public sealed class SessionCleanupBackgroundService : BackgroundService
{
    private readonly SessionService sessionService;
    private readonly SessionConfiguration options;
    private readonly ILogger<SessionCleanupBackgroundService> logger;

    public SessionCleanupBackgroundService(
        SessionService sessionService,
        IOptions<SessionConfiguration> options,
        ILogger<SessionCleanupBackgroundService> logger)
    {
        this.sessionService = sessionService;
        this.options = options.Value;
        this.logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(
                    TimeSpan.FromMinutes(options.CleanupIntervalMinutes),
                    stoppingToken);
                var deleted = await sessionService.DeleteExpiredAsync(stoppingToken);
                if (deleted > 0)
                {
                    logger.LogInformation("Deleted {DeletedSessionCount} expired session records.", deleted);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Session cleanup failed; it will retry on the next interval.");
            }
        }
    }
}