using Microsoft.EntityFrameworkCore;
using POS.Entities.Common;
using POS.Entities.Data;

namespace POS.Entities.Services.Reports
{
    /// <summary>Sales per product with returns already taken off. Used by the reports and the dashboard, so they agree.</summary>
    public sealed class ProductFigures
    {
        public int ProductId { get; init; }
        public string ProductName { get; init; } = default!;
        public string ProductCode { get; init; } = default!;
        public int CategoryId { get; init; }
        public string CategoryName { get; init; } = default!;
        public decimal Quantity { get; init; }
        /// <summary>Line totals: after line discounts, with line tax, before the invoice discount.</summary>
        public decimal LineTotal { get; init; }
        public decimal LineDiscount { get; init; }
        /// <summary>After all discounts and without tax.</summary>
        public decimal NetRevenue { get; init; }
        /// <summary>The cost saved when the goods were sold. Damaged returns stay a cost.</summary>
        public decimal Cost { get; init; }
        public decimal Profit => NetRevenue - Cost;

        /// <summary>Sales count on the sale date, returns on the return date.</summary>
        public static async Task<List<ProductFigures>> LoadAsync(
            ApplicationDbContext db, int tenantId, DateTime from, DateTime toExclusive, int? categoryId = null)
        {
            // Explicit joins keep these two grouped queries; through d.Sale EF makes a subquery per product.
            var sales = db.Sales.Where(s => s.Status == SaleStatus.Completed && s.SaleDate >= from && s.SaleDate < toExclusive);
            var sold = await db.SaleDetails
                .Join(sales, d => d.SaleId, s => s.Id, (d, s) => new
                {
                    d.ProductId,
                    Quantity = d.Quantity * d.PiecesPerPack, // in pieces
                    d.Total,
                    d.Discount,
                    Net = d.Total - d.Tax - (s.SubTotal > 0 ? d.Total * s.Discount / s.SubTotal : 0m),
                    Cost = d.Quantity * d.PiecesPerPack * d.UnitCost
                })
                .GroupBy(d => d.ProductId)
                .Select(g => new Row(
                    g.Key, g.Sum(x => x.Quantity), g.Sum(x => x.Total), g.Sum(x => x.Discount), g.Sum(x => x.Net), g.Sum(x => x.Cost)))
                .ToListAsync();

            var returns = db.SaleReturns.Where(r => r.ReturnDate >= from && r.ReturnDate < toExclusive);
            var returned = await db.SaleReturnDetails
                .Join(returns, d => d.SaleReturnId, r => r.Id, (d, r) => new
                {
                    d.ProductId,
                    Quantity = d.Quantity * d.PiecesPerPack, // in pieces
                    d.Total,
                    d.Discount,
                    Net = d.Total - d.Tax - (r.SubTotal > 0 ? d.Total * r.Discount / r.SubTotal : 0m),
                    Cost = d.IsDamaged ? 0m : d.Quantity * d.PiecesPerPack * d.UnitCost
                })
                .GroupBy(d => d.ProductId)
                .Select(g => new Row(
                    g.Key, g.Sum(x => x.Quantity), g.Sum(x => x.Total), g.Sum(x => x.Discount), g.Sum(x => x.Net), g.Sum(x => x.Cost)))
                .ToListAsync();

            // Deleted products too: what was sold of them still counts.
            var products = await db.Products.IgnoreQueryFilters()
                .Where(p => p.TenantId == tenantId && (categoryId == null || p.CategoryId == categoryId))
                .Select(p => new { p.Id, p.Name, p.ProductCode, p.CategoryId, CategoryName = p.Category.Name })
                .ToDictionaryAsync(p => p.Id);

            return sold
                .Concat(returned.Select(r => new Row(r.ProductId, -r.Quantity, -r.Total, -r.Discount, -r.Net, -r.Cost)))
                .GroupBy(r => r.ProductId)
                .Where(g => products.ContainsKey(g.Key))
                .Select(g => new ProductFigures
                {
                    ProductId = g.Key,
                    ProductName = products[g.Key].Name,
                    ProductCode = products[g.Key].ProductCode,
                    CategoryId = products[g.Key].CategoryId,
                    CategoryName = products[g.Key].CategoryName,
                    Quantity = g.Sum(r => r.Quantity),
                    LineTotal = g.Sum(r => r.Total),
                    LineDiscount = g.Sum(r => r.Discount),
                    NetRevenue = Math.Round(g.Sum(r => r.Net), 2),
                    Cost = Math.Round(g.Sum(r => r.Cost), 2)
                })
                .ToList();
        }

        private sealed record Row(int ProductId, decimal Quantity, decimal Total, decimal Discount, decimal Net, decimal Cost);
    }
}
