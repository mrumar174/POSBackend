using Microsoft.EntityFrameworkCore;
using POS.Entities.Common;
using POS.Entities.Customers;
using POS.Entities.Data;

namespace POS.Entities.Services.Customers
{
    /// <summary>One customer's sales and credit rows, added up by the database.</summary>
    public sealed record CustomerTotals(
        decimal TotalSales = 0, decimal TotalCredit = 0, decimal TotalPaid = 0, int UnpaidCount = 0, DateTime? OldestUnpaid = null)
    {
        public decimal Balance(decimal openingBalance) => openingBalance + TotalCredit - TotalPaid;
    }

    /// <summary>How credit rows add up to what a customer owes.</summary>
    public static class CustomerAccount
    {
        /// <summary>Totals per customer id. A customer without sales and credit rows is not in the result.</summary>
        public static async Task<Dictionary<int, CustomerTotals>> GetTotalsAsync(ApplicationDbContext db, int? customerId = null)
        {
            var sales = await db.Sales
                .Where(s => s.CustomerId != null && s.Status == SaleStatus.Completed && (customerId == null || s.CustomerId == customerId))
                .GroupBy(s => s.CustomerId!.Value)
                .Select(g => new
                {
                    CustomerId = g.Key,
                    Total = g.Sum(s => s.GrandTotal),
                    Unpaid = g.Sum(s => s.DueAmount > 0 ? 1 : 0),
                    Oldest = g.Min(s => s.DueAmount > 0 ? (DateTime?)s.SaleDate : null)
                })
                .ToDictionaryAsync(x => x.CustomerId);

            var credits = await db.CustomerCredits
                .Where(c => customerId == null || c.CustomerId == customerId)
                .GroupBy(c => new { c.CustomerId, c.Type })
                .Select(g => new { g.Key.CustomerId, g.Key.Type, Amount = g.Sum(c => c.Amount) })
                .ToListAsync();
            var creditsByCustomer = credits.ToLookup(c => c.CustomerId);

            return sales.Keys.Union(credits.Select(c => c.CustomerId)).ToDictionary(id => id, id =>
            {
                var sale = sales.GetValueOrDefault(id);
                decimal Sum(CustomerCreditType type) => creditsByCustomer[id].Where(c => c.Type == type).Sum(c => c.Amount);
                return new CustomerTotals(
                    sale?.Total ?? 0,
                    Sum(CustomerCreditType.Credit) - Sum(CustomerCreditType.Return),
                    Sum(CustomerCreditType.Payment),
                    sale?.Unpaid ?? 0,
                    sale?.Oldest);
            });
        }

        /// <summary>Goods taken on credit, less goods brought back.</summary>
        public static decimal TotalCredit(IEnumerable<CustomerCredit> credits) =>
            credits.Sum(c => c.Type == CustomerCreditType.Credit ? c.Amount : c.Type == CustomerCreditType.Return ? -c.Amount : 0m);

        public static decimal TotalPaid(IEnumerable<CustomerCredit> credits) =>
            credits.Where(c => c.Type == CustomerCreditType.Payment).Sum(c => c.Amount);

        public static decimal Balance(Customer customer) =>
            customer.OpeningBalance + TotalCredit(customer.Credits) - TotalPaid(customer.Credits);

        /// <summary>What the customer owes in all shops together, leaving out one sale or one return.</summary>
        public static async Task<decimal> GetBalanceInAllShopsAsync(
            ApplicationDbContext db, Customer customer, int? exceptCreditOfSaleId = null, int? exceptReturnId = null)
        {
            var moved = await db.CustomerCredits.IgnoreQueryFilters()
                .Where(c => c.TenantId == customer.TenantId && c.CustomerId == customer.Id && c.IsActive)
                .Where(c => exceptCreditOfSaleId == null || c.SaleId != exceptCreditOfSaleId || c.Type != CustomerCreditType.Credit)
                .Where(c => exceptReturnId == null || c.SaleReturnId != exceptReturnId)
                .SumAsync(c => c.Type == CustomerCreditType.Credit ? c.Amount : -c.Amount);
            return customer.OpeningBalance + moved;
        }

        /// <summary>CCR-00001 (credit), CPY-00001 (payment), CRT-00001 (return).</summary>
        public static async Task<string> NextNumberAsync(ApplicationDbContext db, int shopId, CustomerCreditType type)
        {
            var prefix = type switch
            {
                CustomerCreditType.Payment => "CPY-",
                CustomerCreditType.Return => "CRT-",
                _ => "CCR-"
            };

            var latest = await db.CustomerCredits
                .IgnoreQueryFilters()
                .Where(c => c.ShopId == shopId && c.CreditNo.StartsWith(prefix))
                .OrderByDescending(c => c.Id)
                .Select(c => c.CreditNo)
                .FirstOrDefaultAsync();

            var next = latest != null && int.TryParse(latest.AsSpan(prefix.Length), out var number) ? number + 1 : 1;
            return $"{prefix}{next:D5}";
        }
    }
}
