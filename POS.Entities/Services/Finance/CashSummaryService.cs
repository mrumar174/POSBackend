using Microsoft.EntityFrameworkCore;
using POS.Entities.Common;
using POS.Entities.Customers;
using POS.Entities.Data;
using POS.Entities.Finance;
using POS.Entities.IServices.Finance;
using POS.Entities.Purchasing;
using POS.Entities.Sales;

namespace POS.Entities.Services.Finance
{
    public class CashSummaryService : ICashSummaryService
    {
        private readonly ApplicationDbContext _db;
        private readonly ICurrentUserService _currentUser;

        public CashSummaryService(ApplicationDbContext db, ICurrentUserService currentUser)
        {
            _db = db;
            _currentUser = currentUser;
        }

        public Task<CashSummary> ForShiftAsync(RegisterSession session, DateTime endBoundary) => SumAsync(
            ShiftSales(_db, session, endBoundary),
            _db.CustomerCredits.Where(c => c.RegisterSessionId == session.Id),
            _db.SaleReturns.Where(r => r.RegisterSessionId == session.Id),
            _db.Expenses.Where(e => e.RegisterSessionId == session.Id),
            _db.SupplierPayments.Where(p => p.RegisterSessionId == session.Id),
            _db.RegisterCashMovements.Where(m => m.RegisterSessionId == session.Id));

        public Task<CashSummary> ForDayAsync(int shopId, DateTime day)
        {
            var next = day.AddDays(1);
            return SumAsync(
                _db.Sales.Where(s => s.ShopId == shopId && s.Status == SaleStatus.Completed && s.SaleDate >= day && s.SaleDate < next),
                _db.CustomerCredits.Where(c => c.ShopId == shopId && c.TransactionDate >= day && c.TransactionDate < next),
                _db.SaleReturns.Where(r => r.ShopId == shopId && r.ReturnDate >= day && r.ReturnDate < next),
                _db.Expenses.Where(e => e.ShopId == shopId && e.ExpenseDate >= day && e.ExpenseDate < next),
                _db.SupplierPayments.Where(p => p.ShopId == shopId && p.PaymentDate >= day && p.PaymentDate < next),
                _db.RegisterCashMovements.Where(m => m.ShopId == shopId && m.TransactionDate >= day && m.TransactionDate < next));
        }

        // Sales linked to this shift, or unlinked sales the cashier made while it was open.
        public static IQueryable<Sale> ShiftSales(ApplicationDbContext db, RegisterSession session, DateTime endBoundary) =>
            db.Sales.Where(s => s.Status == SaleStatus.Completed &&
                (s.RegisterSessionId == session.Id ||
                 (s.RegisterSessionId == null && s.AddedBy == session.UserId && s.AddedOn >= session.OpenedAt && s.AddedOn <= endBoundary)));

        private async Task<CashSummary> SumAsync(
            IQueryable<Sale> sales, IQueryable<CustomerCredit> credits, IQueryable<SaleReturn> returns,
            IQueryable<Expense> expenses, IQueryable<SupplierPayment> supplierPayments, IQueryable<RegisterCashMovement> movements)
        {
            // Deleted methods count too: the money they stood for is still in the drawer.
            var cashIds = await _db.PaymentMethods.IgnoreQueryFilters()
                .Where(m => m.TenantId == _currentUser.TenantId && m.IsCash)
                .Select(m => m.Id)
                .ToListAsync();

            var paidAtSale = await GetPaidAtSaleAsync(sales, cashIds);

            return new CashSummary
            {
                PaidAtSale = paidAtSale,
                CashSales = paidAtSale.Where(p => cashIds.Contains(p.Key)).Sum(p => p.Value.Amount),
                CustomerPayments = await credits
                    .Where(c => c.Type == CustomerCreditType.Payment && c.PaymentMethodId != null && cashIds.Contains(c.PaymentMethodId.Value))
                    .SumAsync(c => c.Amount),
                ManualIn = await movements.Where(m => m.Type == RegisterCashMovementType.CashIn).SumAsync(m => m.Amount),
                Refunds = await returns
                    .Where(r => r.RefundMethodId != null && cashIds.Contains(r.RefundMethodId.Value))
                    .SumAsync(r => r.RefundAmount),
                Expenses = await expenses.Where(e => cashIds.Contains(e.PaymentMethodId)).SumAsync(e => e.Amount),
                SupplierPayments = await supplierPayments.Where(p => cashIds.Contains(p.PaymentMethodId)).SumAsync(p => p.Amount),
                ManualOut = await movements.Where(m => m.Type == RegisterCashMovementType.CashOut).SumAsync(m => m.Amount)
            };
        }

        private async Task<Dictionary<int, MethodTotal>> GetPaidAtSaleAsync(IQueryable<Sale> sales, List<int> cashIds)
        {
            var rows = await sales.AsNoTracking()
                .Select(s => new
                {
                    s.Id,
                    s.PaidAmount,
                    s.ChangeAmount,
                    s.PaymentMethodId,
                    Payments = s.SalePayments.Select(p => new { p.PaymentMethodId, p.Amount }).ToList()
                })
                .ToListAsync();

            // Sales from before split payments have no payment rows. Their PaidAmount also contains
            // what the customer paid later, which is counted on the day of that payment instead.
            var oldIds = rows.Where(r => r.Payments.Count == 0 && r.PaidAmount > 0).Select(r => r.Id).ToList();
            var paidLater = oldIds.Count == 0
                ? new Dictionary<int, decimal>()
                : await _db.CustomerCredits
                    .Where(c => c.Type == CustomerCreditType.Payment && c.SaleId != null && oldIds.Contains(c.SaleId.Value))
                    .GroupBy(c => c.SaleId!.Value)
                    .Select(g => new { SaleId = g.Key, Amount = g.Sum(c => c.Amount) })
                    .ToDictionaryAsync(x => x.SaleId, x => x.Amount);

            var totals = new Dictionary<int, MethodTotal>();
            foreach (var sale in rows)
            {
                var payments = sale.Payments.Select(p => (p.PaymentMethodId, p.Amount)).ToList();
                if (payments.Count == 0 && sale.PaymentMethodId.HasValue)
                    payments.Add((sale.PaymentMethodId.Value, sale.PaidAmount - paidLater.GetValueOrDefault(sale.Id)));

                var change = sale.ChangeAmount;
                foreach (var (methodId, paid) in payments)
                {
                    if (paid <= 0) continue;

                    var changeFromThis = cashIds.Contains(methodId) ? Math.Min(change, paid) : 0m;
                    change -= changeFromThis;

                    var sum = totals.GetValueOrDefault(methodId, new MethodTotal(0, 0m));
                    totals[methodId] = new MethodTotal(sum.Count + 1, sum.Amount + paid - changeFromThis);
                }
            }
            return totals;
        }
    }
}
