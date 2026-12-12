using POS.Entities.Services.Reports;
using Microsoft.EntityFrameworkCore;
using POS.DTOs.Catalog;
using POS.DTOs.Dashboard;
using POS.Entities.Common;
using POS.Entities.Data;
using POS.Entities.IServices;
using POS.Entities.IServices.Dashboard;

namespace POS.Entities.Services.Dashboard
{
    public class DashboardService : IDashboardService
    {
        private readonly ApplicationDbContext _db;
        private readonly ICurrentUserService _currentUser;
        private readonly IBatchService _batchService;
        public DashboardService(ApplicationDbContext db, ICurrentUserService currentUser, IBatchService batchService)
        {
            _db = db;
            _currentUser = currentUser;
            _batchService = batchService;
        }

        public async Task<DashboardDto> GetDashboardDataAsync()
        {
            var today = DateTime.Today;
            var yesterday = today.AddDays(-1);
            var firstOfThisMonth = new DateTime(today.Year, today.Month, 1);
            var firstOfLastMonth = firstOfThisMonth.AddMonths(-1);
            var thirtyDaysAgo = today.AddDays(-29);

            var dto = new DashboardDto();

            // Sales per day since the start of last month, with returns taken off on the day they were made
            var tradeFrom = firstOfLastMonth < thirtyDaysAgo ? firstOfLastMonth : thirtyDaysAgo;
            var salesByDay = await _db.Sales
                .Where(s => s.Status == SaleStatus.Completed && s.SaleDate >= tradeFrom)
                .GroupBy(s => s.SaleDate.Date)
                .Select(g => new { Date = g.Key, Amount = g.Sum(s => s.GrandTotal), Count = g.Count() })
                .ToListAsync();
            var returnsByDay = await _db.SaleReturns
                .Where(r => r.ReturnDate >= tradeFrom)
                .GroupBy(r => r.ReturnDate.Date)
                .Select(g => new { Date = g.Key, Amount = g.Sum(r => r.GrandTotal) })
                .ToListAsync();
            decimal NetSales(DateTime from, DateTime toExclusive) =>
                salesByDay.Where(d => d.Date >= from && d.Date < toExclusive).Sum(d => d.Amount) -
                returnsByDay.Where(d => d.Date >= from && d.Date < toExclusive).Sum(d => d.Amount);

            // 1. Core KPIs
            dto.Kpis.TodaySales = NetSales(today, DateTime.MaxValue);
            dto.Kpis.TodayInvoiceCount = salesByDay.Where(d => d.Date >= today).Sum(d => d.Count);
            dto.Kpis.YesterdaySales = NetSales(yesterday, today);
            dto.Kpis.TodaySalesChangePercent = CalculatePercentChange(dto.Kpis.YesterdaySales, dto.Kpis.TodaySales);

            dto.Kpis.ThisMonthSales = NetSales(firstOfThisMonth, DateTime.MaxValue);
            dto.Kpis.LastMonthSales = NetSales(firstOfLastMonth, firstOfThisMonth);
            dto.Kpis.MonthSalesChangePercent = CalculatePercentChange(dto.Kpis.LastMonthSales, dto.Kpis.ThisMonthSales);

            var monthProducts = await ProductFigures.LoadAsync(_db, _currentUser.TenantId, firstOfThisMonth, DateTime.MaxValue);
            if (_currentUser.HasPermission("Reports.Profit"))
                dto.Kpis.ThisMonthProfit = monthProducts.Sum(p => p.Profit);

            // 2. Inventory KPIs & Low Stock
            var stockBalances = await _db.Products
                .Select(p => new
                {
                    p.Id,
                    p.Name,
                    p.MinimumStock,
                    QoH = p.StockTransactions.Sum(t => t.QuantityIn - t.QuantityOut)
                }).ToListAsync();

            dto.Kpis.TotalProductsCount = stockBalances.Count;
            dto.Kpis.OutOfStockCount = stockBalances.Count(p => p.QoH <= 0);
            dto.Kpis.LowStockCount = stockBalances.Count(p => p.QoH > 0 && p.QoH <= p.MinimumStock);

            dto.LowStockAlerts = stockBalances
                .Where(p => p.QoH <= p.MinimumStock)
                .OrderBy(p => p.QoH - p.MinimumStock) // Most urgently low first
                .Take(10)
                .Select(p => new DashboardLowStockItemDto
                {
                    ProductId = p.Id,
                    ProductName = p.Name,
                    QuantityOnHand = p.QoH,
                    MinimumStock = p.MinimumStock
                }).ToList();

            // 2b. Expiry KPIs (batches that still hold stock)
            var expiryRows = await _batchService.GetExpiryReportAsync(withinDays: null, includeExpired: true);
            dto.Kpis.ExpiredBatchCount = expiryRows.Count(r => r.Status == BatchExpiryStatus.Expired);
            dto.Kpis.NearExpiryBatchCount = expiryRows.Count(r => r.Status == BatchExpiryStatus.NearExpiry);

            // 3. Supplier Dues
            var supplierDues = await _db.Purchases
                .Where(p => p.DueAmount > 0)
                .GroupBy(p => new { p.SupplierId, p.Supplier.Name })
                .Select(g => new { g.Key.SupplierId, g.Key.Name, TotalDue = g.Sum(x => x.DueAmount) })
                .ToListAsync();

            dto.Kpis.TotalSupplierDue = supplierDues.Sum(s => s.TotalDue);
            dto.Kpis.SuppliersWithDueCount = supplierDues.Count;

            dto.TopSupplierDues = supplierDues
                .OrderByDescending(s => s.TotalDue)
                .Take(5)
                .Select(s => new DashboardSupplierDueDto
                {
                    SupplierId = s.SupplierId,
                    SupplierName = s.Name,
                    TotalDue = s.TotalDue
                }).ToList();

            // 4. Sales Trend (Last 30 Days)
            for (int i = 0; i <= 29; i++)
            {
                var targetDate = thirtyDaysAgo.AddDays(i).Date;
                dto.SalesTrend.Add(new SalesTrendPointDto
                {
                    Date = targetDate,
                    Sales = NetSales(targetDate, targetDate.AddDays(1))
                });
            }

            // 5. Category Share (This Month)
            var catSales = monthProducts
                .GroupBy(p => p.CategoryName)
                .Select(g => new { CategoryName = g.Key, Revenue = g.Sum(p => p.LineTotal) })
                .Where(c => c.Revenue != 0)
                .ToList();

            var totalCatSales = catSales.Sum(c => c.Revenue);
            dto.SalesByCategory = catSales
                .OrderByDescending(c => c.Revenue)
                .Select(c => new DashboardCategoryShareDto
                {
                    CategoryName = c.CategoryName,
                    Revenue = c.Revenue,
                    PercentOfTotal = totalCatSales > 0 ? (c.Revenue / totalCatSales) * 100 : 0
                }).ToList();

            // 6. Top Products (This Month)
            dto.TopProducts = monthProducts
                .Where(p => p.Quantity > 0)
                .OrderByDescending(p => p.LineTotal)
                .Take(5)
                .Select(p => new DashboardTopProductDto
                {
                    ProductId = p.ProductId,
                    ProductName = p.ProductName,
                    QuantitySold = p.Quantity,
                    Revenue = p.LineTotal
                })
                .ToList();

            // 7. Recent Sales
            dto.RecentSales = await _db.Sales
                .Include(s => s.PaymentMethod)
                .Where(s => s.Status == SaleStatus.Completed)
                .OrderByDescending(s => s.SaleDate).ThenByDescending(s => s.Id)
                .Take(10)
                .Select(s => new DashboardRecentSaleDto
                {
                    SaleId = s.Id,
                    InvoiceNo = s.InvoiceNo,
                    SaleDate = s.SaleDate,
                    CustomerName = s.CustomerName,
                    GrandTotal = s.GrandTotal,
                    PaymentMethodName = s.PaymentMethod != null ? s.PaymentMethod.Name : "N/A"
                }).ToListAsync();

            // 8. Payment Method Breakdown (Today): taken at the sale, less change and refunds
            var taken = await _db.SalePayments
                .Where(p => p.Sale.Status == SaleStatus.Completed && p.Sale.SaleDate >= today)
                .Select(p => new { p.PaymentMethodId, p.PaymentMethod.Name, p.PaymentMethod.IsCash, p.Amount })
                .ToListAsync();
            var change = await _db.Sales
                .Where(s => s.Status == SaleStatus.Completed && s.SaleDate >= today && s.SalePayments.Any(p => p.PaymentMethod.IsCash))
                .SumAsync(s => s.ChangeAmount);
            var refunds = await _db.SaleReturns
                .Where(r => r.ReturnDate >= today && r.RefundMethod != null)
                .Select(r => new { r.RefundMethod!.Name, r.RefundAmount })
                .ToListAsync();
            var changeMethod = taken.FirstOrDefault(p => p.IsCash)?.Name;

            var pmSales = taken.Select(p => new { Method = p.Name, p.Amount })
                .Concat(refunds.Select(r => new { Method = r.Name, Amount = -r.RefundAmount }))
                .Concat(changeMethod is null ? [] : [new { Method = changeMethod, Amount = -change }])
                .GroupBy(p => p.Method)
                .Select(g => new { Method = g.Key, Amount = g.Sum(p => p.Amount) })
                .OrderByDescending(p => p.Amount)
                .ToList();

            var totalPmSales = pmSales.Sum(p => p.Amount);
            dto.TodayPaymentMethodBreakdown = pmSales
                .Select(p => new DashboardPaymentMethodShareDto
                {
                    PaymentMethodName = p.Method,
                    Amount = p.Amount,
                    PercentOfTotal = totalPmSales > 0 ? (p.Amount / totalPmSales) * 100 : 0
                }).ToList();

            // 9. Expenses (Stubbed gracefully)
            dto.Kpis.TodayExpenses = null;

            return dto;
        }

        private static decimal CalculatePercentChange(decimal oldVal, decimal newVal)
        {
            if (oldVal == 0) return newVal > 0 ? 100 : 0;
            return Math.Round(((newVal - oldVal) / oldVal) * 100, 2);
        }
    }
}