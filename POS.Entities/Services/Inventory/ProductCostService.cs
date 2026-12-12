using Microsoft.EntityFrameworkCore;
using POS.Entities.Data;
using POS.Entities.IServices.Inventory;

namespace POS.Entities.Services
{
    public class ProductCostService : IProductCostService
    {
        private readonly ApplicationDbContext _db;

        public ProductCostService(ApplicationDbContext db) => _db = db;

        public async Task<Dictionary<(int ProductId, int? BatchId), decimal>> GetUnitCostsAsync(
            IEnumerable<(int ProductId, int? BatchId)> items)
        {
            var keys = items.Distinct().ToList();
            var productIds = keys.Select(k => k.ProductId).Distinct().ToList();

            // Line cost after its own discount and its share of the invoice discount.
            var purchased = await _db.PurchaseDetails
                .Where(d => productIds.Contains(d.ProductId) && d.Quantity > 0)
                // An explicit join keeps this one grouped query; through d.Purchase EF makes a subquery per group.
                .Join(_db.Purchases, d => d.PurchaseId, p => p.Id, (d, p) => new
                {
                    d.ProductId,
                    d.BatchId,
                    Quantity = d.Quantity * d.PiecesPerPack, // a carton's price is shared by its pieces
                    Cost = d.Quantity * d.PurchasePrice - d.Discount
                        - (p.SubTotal > 0 ? d.Total * p.Discount / p.SubTotal : 0m)
                })
                .GroupBy(d => new { d.ProductId, d.BatchId })
                .Select(g => new { g.Key.ProductId, g.Key.BatchId, Quantity = g.Sum(x => x.Quantity), Cost = g.Sum(x => x.Cost) })
                .ToListAsync();

            var listPrices = await _db.Products
                .Where(p => productIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.PurchasePrice);

            return keys.ToDictionary(k => k, k =>
            {
                var rows = purchased.Where(p => p.ProductId == k.ProductId).ToList();
                var batchRows = rows.Where(p => k.BatchId != null && p.BatchId == k.BatchId).ToList();
                if (batchRows.Count > 0) rows = batchRows;

                return rows.Count > 0
                    ? Math.Max(0, Math.Round(rows.Sum(r => r.Cost) / rows.Sum(r => r.Quantity), 4))
                    : listPrices.GetValueOrDefault(k.ProductId);
            });
        }
    }
}
