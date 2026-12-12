using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using POS.Entities.Data;

namespace POS.Web.Hosting
{
    /// <summary>Healthy when the database answers and has all migrations.</summary>
    public class DatabaseHealthCheck : IHealthCheck
    {
        private readonly ApplicationDbContext _db;

        public DatabaseHealthCheck(ApplicationDbContext db) => _db = db;

        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            if (!await _db.Database.CanConnectAsync(cancellationToken))
                return HealthCheckResult.Unhealthy("The database can't be reached.");

            var missing = _db.Database.IsRelational()
                ? (await _db.Database.GetPendingMigrationsAsync(cancellationToken)).Count()
                : 0;
            return missing == 0
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Degraded($"{missing} database update(s) are missing. Run Update-Database.");
        }
    }
}
