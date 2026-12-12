using POS.Entities.IServices.Settings;

namespace POS.Web.BackgroundServices
{
    /// <summary>A few times a day, deletes activity log entries older than each owner's setting.</summary>
    public class ActivityLogCleanupHostedService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<ActivityLogCleanupHostedService> _logger;

        public ActivityLogCleanupHostedService(IServiceScopeFactory scopes, ILogger<ActivityLogCleanupHostedService> logger)
        {
            _scopes = scopes;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken); // after start-up
                while (!stoppingToken.IsCancellationRequested)
                {
                    try
                    {
                        using var scope = _scopes.CreateScope();
                        var deleted = await scope.ServiceProvider.GetRequiredService<IActivityLogService>().DeleteOldAsync(stoppingToken);
                        if (deleted > 0) _logger.LogInformation("Deleted {Count} old activity log entries.", deleted);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogError(ex, "Deleting old activity log entries failed.");
                    }
                    await Task.Delay(TimeSpan.FromHours(6), stoppingToken);
                }
            }
            catch (OperationCanceledException)
            {
                // app is shutting down
            }
        }
    }
}
