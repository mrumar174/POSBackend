using Microsoft.EntityFrameworkCore;
using POS.DTOs.Common;
using POS.DTOs.Settings;
using POS.Entities.Common;
using POS.Entities.Data;
using POS.Entities.IServices.Settings;

namespace POS.Entities.Services.Settings
{
    public class ActivityLogService : IActivityLogService
    {
        public const int DefaultMonths = 12;
        private readonly ApplicationDbContext _db;
        private readonly ICurrentUserService _currentUser;

        public ActivityLogService(ApplicationDbContext db, ICurrentUserService currentUser)
        {
            _db = db;
            _currentUser = currentUser;
        }

        public async Task<PagedResultDto<ActivityLogDto>> SearchAsync(ActivityLogQueryDto query)
        {
            // The names of users and shops are read past the filters (a deleted user keeps their name here), and that
            // switches off every filter of the query: so the tenant is checked here, by hand.
            var tenant = _currentUser.TenantId;
            var logs = _db.ActivityLogs.IgnoreQueryFilters().AsNoTracking().Where(l => l.TenantId == tenant);
            if (query.FromDate.HasValue) logs = logs.Where(l => l.Time >= query.FromDate.Value.Date);
            if (query.ToDate.HasValue) logs = logs.Where(l => l.Time < query.ToDate.Value.Date.AddDays(1));
            if (query.UserId.HasValue) logs = logs.Where(l => l.UserId == query.UserId);
            if (!string.IsNullOrWhiteSpace(query.Action)) logs = logs.Where(l => l.Action == query.Action);

            var rows =
                from l in logs
                join u in _db.Users.IgnoreQueryFilters().Where(u => u.TenantId == tenant) on l.UserId equals (int?)u.Id into users
                from u in users.DefaultIfEmpty()
                join s in _db.Shops.IgnoreQueryFilters().Where(s => s.TenantId == tenant) on l.ShopId equals (int?)s.Id into shops
                from s in shops.DefaultIfEmpty()
                select new { l, UserName = u != null ? u.FullName : l.UserName, LoginName = u != null ? u.UserName : l.UserName, ShopName = s != null ? s.Name : null };

            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                var text = query.Search.Trim();
                rows = rows.Where(r => (r.l.Summary != null && r.l.Summary.Contains(text)) || (r.l.Record != null && r.l.Record.Contains(text))
                    || (r.UserName != null && r.UserName.Contains(text)) || (r.LoginName != null && r.LoginName.Contains(text)));
            }

            return await rows
                .OrderByDescending(r => r.l.Time).ThenByDescending(r => r.l.Id)
                .Select(r => new ActivityLogDto
                {
                    Id = r.l.Id,
                    Time = r.l.Time,
                    ShopId = r.l.ShopId,
                    ShopName = r.ShopName,
                    UserId = r.l.UserId,
                    UserName = r.UserName,
                    Action = r.l.Action,
                    Entity = r.l.Entity,
                    RecordId = r.l.RecordId,
                    Record = r.l.Record,
                    Summary = r.l.Summary,
                    Before = r.l.Before,
                    After = r.l.After
                })
                .ToPagedAsync(query.Page, query.PageSize);
        }

        public async Task<ActivityLogFiltersDto> GetFiltersAsync()
        {
            // Every user of the tenant, also deleted ones: their entries stay.
            var tenant = _currentUser.TenantId;
            var tenantUsers = await _db.Users.IgnoreQueryFilters()
                .Where(u => u.TenantId == tenant && _db.ActivityLogs.Any(l => l.TenantId == tenant && l.UserId == u.Id))
                .OrderBy(u => u.FullName)
                .Select(u => new ActivityLogUserDto { Id = u.Id, Name = u.FullName + " (" + u.UserName + ")" })
                .ToListAsync();

            var months = await _db.CompanySettings.Select(c => (int?)c.ActivityLogMonths).FirstOrDefaultAsync();
            return new ActivityLogFiltersDto
            {
                Users = tenantUsers,
                Actions = ActivityActions.All.ToList(),
                KeepMonths = months is > 0 ? months.Value : DefaultMonths
            };
        }

        public async Task<int> DeleteOldAsync(CancellationToken cancellationToken = default)
        {
            var tenants = await _db.Tenants.IgnoreQueryFilters().Select(t => t.Id).ToListAsync(cancellationToken);
            var settings = await _db.CompanySettings.IgnoreQueryFilters()
                .Where(c => c.IsActive)
                .GroupBy(c => c.TenantId)
                .Select(g => new { TenantId = g.Key, Months = g.Max(c => c.ActivityLogMonths) })
                .ToDictionaryAsync(x => x.TenantId, x => x.Months, cancellationToken);

            var deleted = 0;
            foreach (var tenant in tenants)
            {
                var months = settings.GetValueOrDefault(tenant, DefaultMonths);
                months = months <= 0 ? DefaultMonths : Math.Min(months, 120);
                deleted += await _db.DeleteActivityBeforeAsync(tenant, DateTime.Now.AddMonths(-months), cancellationToken);
            }
            return deleted;
        }
    }
}
