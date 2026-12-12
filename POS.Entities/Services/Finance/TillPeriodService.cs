using Microsoft.EntityFrameworkCore;
using POS.Entities.Common;
using POS.Entities.Data;
using POS.Entities.IServices.Finance;

namespace POS.Entities.Services.Finance
{
    public class TillPeriodService : ITillPeriodService
    {
        private readonly ApplicationDbContext _db;
        private readonly ICurrentUserService _currentUser;

        public TillPeriodService(ApplicationDbContext db, ICurrentUserService currentUser)
        {
            _db = db;
            _currentUser = currentUser;
        }

        // The browser sends UTC midnight of the picked date; this recovers the calendar date whatever the server's time zone.
        public static DateTime ToDay(DateTime d) => d.Kind == DateTimeKind.Unspecified ? d.Date : d.ToUniversalTime().Date;

        public async Task<int?> GetOpenShiftIdAsync(int shopId)
        {
            var userId = _currentUser.UserId;
            return await _db.RegisterSessions
                .Where(s => s.ShopId == shopId && s.Status == RegisterSessionStatus.Open)
                .OrderByDescending(s => s.UserId == userId)
                .ThenByDescending(s => s.OpenedAt)
                .Select(s => (int?)s.Id)
                .FirstOrDefaultAsync();
        }

        public async Task<bool> IsCashAsync(int? paymentMethodId) =>
            paymentMethodId.HasValue &&
            await _db.PaymentMethods.IgnoreQueryFilters()
                .AnyAsync(m => m.Id == paymentMethodId && m.TenantId == _currentUser.TenantId && m.IsCash);

        public async Task EnsureCanAddAsync(int shopId, DateTime date)
        {
            if (ToDay(date) < DateTime.Today) await EnsureDayOpenAsync(shopId, date);
        }

        public async Task EnsureCanChangeAsync(int shopId, DateTime date, int? shiftId = null)
        {
            await EnsureDayOpenAsync(shopId, date);

            if (shiftId is null) return;
            var closedShift = await _db.RegisterSessions
                .Where(s => s.Id == shiftId && s.Status == RegisterSessionStatus.Closed)
                .Select(s => s.SessionNo)
                .FirstOrDefaultAsync();
            if (closedShift is not null)
                throw new InvalidOperationException($"This belongs to shift {closedShift}, which is already closed, so it can't be changed.");
        }

        private async Task EnsureDayOpenAsync(int shopId, DateTime date)
        {
            var day = ToDay(date);
            if (await _db.DailyCashClosings.AnyAsync(c => c.ShopId == shopId && c.ClosingDate == day))
                throw new InvalidOperationException($"{day:dd MMM yyyy} is already closed. Reopen its cash closing first.");
        }
    }
}
