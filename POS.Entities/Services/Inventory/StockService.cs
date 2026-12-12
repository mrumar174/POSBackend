using Microsoft.EntityFrameworkCore;
using POS.DTOs.Common;
using POS.DTOs.Inventory;
using POS.Entities.Common;
using POS.Entities.Data;
using POS.Entities.Inventory;
using POS.Entities.IServices;
using POS.Entities.IServices.Inventory;

namespace POS.Entities.Services
{
    public class StockService : IStockService
    {
        private readonly ApplicationDbContext _db;
        private readonly ICurrentUserService _currentUser;
        private readonly IShopLock _shopLock;

        public StockService(ApplicationDbContext db, ICurrentUserService currentUser, IShopLock shopLock)
        {
            _db = db;
            _currentUser = currentUser;
            _shopLock = shopLock;
        }

        // ==========================================
        // 1. Stock Summary / Read-Only
        // ==========================================

        public async Task<List<StockSummaryDto>> GetSummaryAsync(int? categoryId, int? brandId, string? search, bool lowStockOnly)
        {
            var shopId = _currentUser.ShopId ?? 0;
            var shopName = shopId > 0
                ? await _db.Shops.Where(s => s.Id == shopId).Select(s => s.Name).FirstOrDefaultAsync()
                : "All Branches";

            var query = _db.Products.AsNoTracking().AsQueryable();

            if (categoryId.HasValue) query = query.Where(p => p.CategoryId == categoryId.Value);
            if (brandId.HasValue) query = query.Where(p => p.BrandId == brandId.Value);
            if (!string.IsNullOrWhiteSpace(search)) query = query.Where(p => p.Name.Contains(search) || p.ProductCode.Contains(search));
            if (lowStockOnly) query = query.Where(p => p.StockTransactions.Sum(t => t.QuantityIn - t.QuantityOut) <= p.MinimumStock);

            return await query
                .Select(p => new StockSummaryDto
                {
                    ProductId = p.Id,
                    ProductCode = p.ProductCode,
                    ProductName = p.Name,
                    CategoryName = p.Category.Name,
                    UnitShortName = p.Unit.ShortName,
                    ShopId = shopId,
                    ShopName = shopName,
                    QuantityOnHand = p.StockTransactions.Sum(t => t.QuantityIn - t.QuantityOut),
                    MinimumStock = p.MinimumStock,
                    IsLowStock = p.StockTransactions.Sum(t => t.QuantityIn - t.QuantityOut) <= p.MinimumStock
                })
                .OrderBy(s => s.ProductName)
                .ToListAsync();
        }

        public async Task<decimal> GetProductStockAsync(int productId)
        {
            return await _db.StockTransactions
                .Where(t => t.ProductId == productId)
                .SumAsync(t => t.QuantityIn - t.QuantityOut);
        }

        // ==========================================
        // 2. Stock Adjustments
        // ==========================================

        private IQueryable<StockAdjustmentDto> ProjectAdjustmentToDto() =>
            _db.StockAdjustments
                .Include(a => a.StockAdjustmentDetails).ThenInclude(d => d.Product)
                .Select(a => new StockAdjustmentDto
                {
                    Id = a.Id,
                    AdjustmentNo = a.AdjustmentNo,
                    AdjustmentDate = a.AdjustmentDate,
                    Reason = a.Reason,
                    Remarks = a.Remarks,
                    Items = a.StockAdjustmentDetails.Select(d => new StockAdjustmentDetailDto
                    {
                        Id = d.Id,
                        ProductId = d.ProductId,
                        ProductName = d.Product.Name,
                        SystemQuantity = d.SystemQuantity,
                        PhysicalQuantity = d.PhysicalQuantity,
                        DifferenceQuantity = d.DifferenceQuantity
                    }).ToList()
                });

        public async Task<PagedResultDto<StockAdjustmentDto>> SearchAdjustmentsAsync(DocumentQueryDto query)
        {
            var q = ProjectAdjustmentToDto();

            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                var text = query.Search.Trim();
                q = q.Where(a => a.AdjustmentNo.Contains(text) || a.Reason.Contains(text));
            }
            if (query.FromDate.HasValue) q = q.Where(a => a.AdjustmentDate >= query.FromDate.Value.Date);
            if (query.ToDate.HasValue) q = q.Where(a => a.AdjustmentDate < query.ToDate.Value.Date.AddDays(1));

            return await q.OrderByDescending(a => a.AdjustmentDate).ThenByDescending(a => a.Id)
                .ToPagedAsync(query.Page, query.PageSize);
        }

        public async Task<StockAdjustmentDto?> GetAdjustmentByIdAsync(int id)
            => await ProjectAdjustmentToDto().FirstOrDefaultAsync(a => a.Id == id);

        public async Task<StockAdjustmentDto> CreateAdjustmentAsync(CreateStockAdjustmentDto dto)
        {
            ValidateItems(dto.Items);
            var shopId = _currentUser.ShopId ?? throw new InvalidOperationException("No shop selected.");

            using var transaction = await _db.Database.BeginTransactionAsync();
            try
            {
                await _shopLock.AcquireAsync(shopId);
                var adjustment = new StockAdjustment
                {
                    AdjustmentNo = await GenerateNextAdjustmentNoAsync(shopId),
                    AdjustmentDate = dto.AdjustmentDate,
                    Reason = dto.Reason,
                    Remarks = dto.Remarks
                };

                _db.StockAdjustments.Add(adjustment);
                await _db.SaveChangesAsync(); // the stock rows below point to this id

                await PopulateDetailsAndStockAsync(adjustment, dto.Items);
                await _db.SaveChangesAsync();
                await transaction.CommitAsync();

                return await GetAdjustmentByIdAsync(adjustment.Id) ?? throw new Exception("Failed to reload adjustment.");
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task<StockAdjustmentDto> UpdateAdjustmentAsync(int id, CreateStockAdjustmentDto dto)
        {
            ValidateItems(dto.Items);

            using var transaction = await _db.Database.BeginTransactionAsync();
            var adjustment = await LockAndLoadAdjustmentAsync(id);
            try
            {
                // Reverse old stock impact
                var oldStockRows = await _db.StockTransactions
                    .Where(s => s.ReferenceType == "StockAdjustment" && s.ReferenceId == adjustment.Id)
                    .ToListAsync();
                _db.StockTransactions.RemoveRange(oldStockRows);

                // Clear old items
                _db.StockAdjustmentDetails.RemoveRange(adjustment.StockAdjustmentDetails);
                adjustment.StockAdjustmentDetails.Clear();

                // Update Header
                adjustment.AdjustmentDate = dto.AdjustmentDate;
                adjustment.Reason = dto.Reason;
                adjustment.Remarks = dto.Remarks;

                // Save the reversal first, so the current stock below no longer contains it
                await _db.SaveChangesAsync();
                await PopulateDetailsAndStockAsync(adjustment, dto.Items);

                await _db.SaveChangesAsync();
                await transaction.CommitAsync();

                return await GetAdjustmentByIdAsync(adjustment.Id) ?? throw new Exception("Failed to reload adjustment.");
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task DeleteAdjustmentAsync(int id)
        {
            using var transaction = await _db.Database.BeginTransactionAsync();
            var adjustment = await LockAndLoadAdjustmentAsync(id);
            try
            {
                var stockRows = await _db.StockTransactions
                    .Where(s => s.ReferenceType == "StockAdjustment" && s.ReferenceId == id)
                    .ToListAsync();

                _db.StockTransactions.RemoveRange(stockRows);
                _db.StockAdjustmentDetails.RemoveRange(adjustment.StockAdjustmentDetails);
                _db.StockAdjustments.Remove(adjustment);

                await _db.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        private async Task<StockAdjustment> LockAndLoadAdjustmentAsync(int id)
        {
            var shopId = await _db.StockAdjustments.Where(a => a.Id == id).Select(a => (int?)a.ShopId).FirstOrDefaultAsync()
                ?? throw new KeyNotFoundException($"Adjustment {id} not found.");
            await _shopLock.AcquireAsync(shopId);

            return await _db.StockAdjustments
                .Include(a => a.StockAdjustmentDetails)
                .FirstOrDefaultAsync(a => a.Id == id)
                ?? throw new KeyNotFoundException($"Adjustment {id} not found.");
        }

        private async Task PopulateDetailsAndStockAsync(StockAdjustment adjustment, List<CreateStockAdjustmentDetailDto> items)
        {
            foreach (var item in items)
            {
                var systemQty = await GetProductStockAsync(item.ProductId);
                var diffQty = item.PhysicalQuantity - systemQty;

                adjustment.StockAdjustmentDetails.Add(new StockAdjustmentDetail
                {
                    ProductId = item.ProductId,
                    SystemQuantity = systemQty,
                    PhysicalQuantity = item.PhysicalQuantity,
                    DifferenceQuantity = diffQty
                });

                if (diffQty != 0)
                {
                    _db.StockTransactions.Add(new StockTransaction
                    {
                        ProductId = item.ProductId,
                        TransactionType = StockTransactionType.ADJUSTMENT,
                        QuantityIn = diffQty > 0 ? diffQty : 0,
                        QuantityOut = diffQty < 0 ? Math.Abs(diffQty) : 0,
                        ReferenceType = "StockAdjustment",
                        ReferenceId = adjustment.Id,
                        TransactionDate = adjustment.AdjustmentDate,
                        Remarks = $"Adjustment {adjustment.AdjustmentNo}: {adjustment.Reason}"
                    });
                }
            }
        }

        private static void ValidateItems(List<CreateStockAdjustmentDetailDto> items)
        {
            if (items is null || items.Count == 0)
                throw new InvalidOperationException("An adjustment must have at least one item.");

            if (items.GroupBy(i => i.ProductId).Any(g => g.Count() > 1))
                throw new InvalidOperationException("Duplicate products are not allowed in the same adjustment.");

            foreach (var item in items)
            {
                if (item.PhysicalQuantity < 0)
                    throw new InvalidOperationException("Physical quantity cannot be negative.");
            }
        }

        private async Task<string> GenerateNextAdjustmentNoAsync(int shopId)
        {
            return await DocumentNumbers.NextAsync(_db, shopId, "StockAdjustment", "ADJ",
                _db.StockAdjustments.IgnoreQueryFilters().Where(x => x.ShopId == shopId).Select(x => x.AdjustmentNo));
        }
        public async Task<Dictionary<int, decimal>> GetStockDictionaryAsync()
        {
            var shopId = _currentUser.ShopId ?? 0;

            // Group stock transactions by ProductId and calculate quantity on hand
            return await _db.StockTransactions
                .AsNoTracking()
                .GroupBy(t => t.ProductId)
                .Select(g => new
                {
                    ProductId = g.Key,
                    Stock = g.Sum(t => t.QuantityIn - t.QuantityOut)
                })
                .ToDictionaryAsync(x => x.ProductId, x => x.Stock);
        }
    }
}