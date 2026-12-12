using Microsoft.EntityFrameworkCore;
using POS.Entities.Services.Catalog;
using POS.DTOs.Common;
using POS.DTOs.Purchasing;
using POS.Entities.Common;
using POS.Entities.Data;
using POS.Entities.Inventory;
using POS.Entities.IServices;
using POS.Entities.Purchasing;

namespace POS.Entities.Services
{
    public class PurchaseReturnService : IPurchaseReturnService
    {
        private readonly ApplicationDbContext _db;
        private readonly ICurrentUserService _currentUser;
        private readonly IPurchaseService _purchaseService; // reused for authoritative purchase/item data

        private readonly IShopLock _shopLock;

        public PurchaseReturnService(
            ApplicationDbContext db, ICurrentUserService currentUser, IPurchaseService purchaseService, IShopLock shopLock)
        {
            _db = db;
            _currentUser = currentUser;
            _purchaseService = purchaseService;
            _shopLock = shopLock;
        }

        private IQueryable<PurchaseReturnDto> ProjectToDto() =>
            _db.PurchaseReturns
                .Include(r => r.Supplier)
                .Include(r => r.PurchaseReturnDetails).ThenInclude(d => d.Product)
                .Select(r => new PurchaseReturnDto
                {
                    Id = r.Id,
                    ReturnNo = r.ReturnNo,
                    SupplierId = r.SupplierId,
                    SupplierName = r.Supplier.Name,
                    PurchaseId = r.PurchaseId,
                    ReturnDate = r.ReturnDate,
                    SubTotal = r.SubTotal,
                    Discount = r.Discount,
                    Tax = r.Tax,
                    GrandTotal = r.GrandTotal,
                    Remarks = r.Remarks,
                    Items = r.PurchaseReturnDetails.Select(d => new PurchaseReturnDetailDto
                    {
                        Id = d.Id,
                        ProductId = d.ProductId,
                        ProductName = d.Product.Name,
                        Quantity = d.Quantity,
                        PackId = d.PackId,
                        PackName = d.Pack != null ? d.Pack.Name : null,
                        PiecesPerPack = d.PiecesPerPack,
                        PurchasePrice = d.PurchasePrice,
                        Discount = d.Discount,
                        Tax = d.Tax,
                        Total = d.Total
                    }).ToList()
                });

        public async Task<PagedResultDto<PurchaseReturnDto>> SearchAsync(PurchaseReturnQueryDto query)
        {
            var q = ProjectToDto();

            if (!string.IsNullOrWhiteSpace(query.ReturnNo))
                q = q.Where(r => r.ReturnNo.ToLower().Contains(query.ReturnNo.ToLower()));

            if (query.SupplierId.HasValue)
                q = q.Where(r => r.SupplierId == query.SupplierId.Value);

            if (query.PurchaseId.HasValue)
                q = q.Where(r => r.PurchaseId == query.PurchaseId.Value);

            if (query.FromDate.HasValue)
                q = q.Where(r => r.ReturnDate >= query.FromDate.Value.Date);

            if (query.ToDate.HasValue)
                q = q.Where(r => r.ReturnDate < query.ToDate.Value.Date.AddDays(1));

            q = q.OrderByDescending(r => r.ReturnDate).ThenByDescending(r => r.Id);

            var totalCount = await q.CountAsync();
            var page = Math.Max(query.Page, 1);
            var pageSize = Math.Clamp(query.PageSize, 1, 100);

            var items = await q.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();

            return new PagedResultDto<PurchaseReturnDto>
            {
                Items = items,
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize
            };
        }

        public async Task<PurchaseReturnDto?> GetByIdAsync(int id)
            => await ProjectToDto().FirstOrDefaultAsync(r => r.Id == id);

        public async Task<PurchaseReturnDto> CreateAsync(CreatePurchaseReturnDto dto)
        {
            ValidateItems(dto.Items);

            var shopId = _currentUser.ShopId
                ?? throw new InvalidOperationException("No shop selected for the current session.");

            using var transaction = await _db.Database.BeginTransactionAsync();
            await _shopLock.AcquireAsync(shopId);

            if (!await _db.Suppliers.AnyAsync(s => s.Id == dto.SupplierId))
                throw new InvalidOperationException($"Supplier {dto.SupplierId} not found.");

            // If linked to a purchase, use IPurchaseService (not a raw query) to
            // get the authoritative item list — same source of truth Purchases
            // itself uses — and validate the supplier matches and quantities
            // don't exceed what was actually purchased minus what's already returned.
            var sizes = await PackSizes.LoadAsync(_db, dto.Items.Select(i => (i.ProductId, i.PackId)));
            if (dto.PurchaseId.HasValue)
                await ValidateAgainstPurchaseAsync(dto.PurchaseId.Value, dto.SupplierId, dto.Items, sizes, excludingReturnId: null);

            try
            {
                var returnNo = await GenerateNextReturnNoAsync(shopId);
                var (subTotal, grandTotal) = CalculateTotals(dto.Items, dto.Discount, dto.Tax);

                var purchaseReturn = new PurchaseReturn
                {
                    ReturnNo = returnNo,
                    SupplierId = dto.SupplierId,
                    PurchaseId = dto.PurchaseId,
                    ReturnDate = dto.ReturnDate,
                    SubTotal = subTotal,
                    Discount = dto.Discount,
                    Tax = dto.Tax,
                    GrandTotal = grandTotal,
                    Remarks = dto.Remarks
                };

                foreach (var item in dto.Items)
                {
                    purchaseReturn.PurchaseReturnDetails.Add(new PurchaseReturnDetail
                    {
                        ProductId = item.ProductId,
                        Quantity = item.Quantity,
                        PackId = item.PackId,
                        PiecesPerPack = sizes.PiecesPer(item.ProductId, item.PackId),
                        PurchasePrice = item.PurchasePrice,
                        Discount = item.Discount,
                        Tax = item.Tax,
                        Total = item.Total
                    });
                }

                _db.PurchaseReturns.Add(purchaseReturn);
                await _db.SaveChangesAsync();

                AddStockTransactions(purchaseReturn);
                await _db.SaveChangesAsync();

                await transaction.CommitAsync();

                return await GetByIdAsync(purchaseReturn.Id)
                    ?? throw new InvalidOperationException("Purchase return was created but could not be reloaded.");
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task<PurchaseReturnDto> UpdateAsync(int id, CreatePurchaseReturnDto dto)
        {
            using var transaction = await _db.Database.BeginTransactionAsync();
            var purchaseReturn = await LockAndLoadAsync(id);

            ValidateItems(dto.Items);

            if (!await _db.Suppliers.AnyAsync(s => s.Id == dto.SupplierId))
                throw new InvalidOperationException($"Supplier {dto.SupplierId} not found.");

            var sizes = await PackSizes.LoadAsync(_db, dto.Items.Select(i => (i.ProductId, i.PackId)),
                purchaseReturn.PurchaseReturnDetails.Select(d => (d.ProductId, d.PackId, d.PiecesPerPack)));
            if (dto.PurchaseId.HasValue)
                await ValidateAgainstPurchaseAsync(dto.PurchaseId.Value, dto.SupplierId, dto.Items, sizes, excludingReturnId: id);

            try
            {
                var oldStockRows = await _db.StockTransactions
                    .Where(s => s.ReferenceType == "PurchaseReturn" && s.ReferenceId == purchaseReturn.Id)
                    .ToListAsync();
                _db.StockTransactions.RemoveRange(oldStockRows);

                _db.PurchaseReturnDetails.RemoveRange(purchaseReturn.PurchaseReturnDetails);
                purchaseReturn.PurchaseReturnDetails.Clear();

                var (subTotal, grandTotal) = CalculateTotals(dto.Items, dto.Discount, dto.Tax);

                purchaseReturn.SupplierId = dto.SupplierId;
                purchaseReturn.PurchaseId = dto.PurchaseId;
                purchaseReturn.ReturnDate = dto.ReturnDate;
                purchaseReturn.SubTotal = subTotal;
                purchaseReturn.Discount = dto.Discount;
                purchaseReturn.Tax = dto.Tax;
                purchaseReturn.GrandTotal = grandTotal;
                purchaseReturn.Remarks = dto.Remarks;

                foreach (var item in dto.Items)
                {
                    purchaseReturn.PurchaseReturnDetails.Add(new PurchaseReturnDetail
                    {
                        ProductId = item.ProductId,
                        Quantity = item.Quantity,
                        PackId = item.PackId,
                        PiecesPerPack = sizes.PiecesPer(item.ProductId, item.PackId),
                        PurchasePrice = item.PurchasePrice,
                        Discount = item.Discount,
                        Tax = item.Tax,
                        Total = item.Total
                    });
                }

                await _db.SaveChangesAsync();

                AddStockTransactions(purchaseReturn);
                await _db.SaveChangesAsync();

                await transaction.CommitAsync();

                return await GetByIdAsync(purchaseReturn.Id)
                    ?? throw new InvalidOperationException("Purchase return was updated but could not be reloaded.");
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task DeleteAsync(int id)
        {
            using var transaction = await _db.Database.BeginTransactionAsync();
            var purchaseReturn = await LockAndLoadAsync(id);

            try
            {
                var stockRows = await _db.StockTransactions
                    .Where(s => s.ReferenceType == "PurchaseReturn" && s.ReferenceId == id)
                    .ToListAsync();

                _db.StockTransactions.RemoveRange(stockRows);
                _db.PurchaseReturnDetails.RemoveRange(purchaseReturn.PurchaseReturnDetails);
                _db.PurchaseReturns.Remove(purchaseReturn);

                await _db.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        /// <summary>Takes the shop lock first, so the return is read after any other change to it is finished.</summary>
        private async Task<PurchaseReturn> LockAndLoadAsync(int id)
        {
            var shopId = await _db.PurchaseReturns.Where(r => r.Id == id).Select(r => (int?)r.ShopId).FirstOrDefaultAsync()
                ?? throw new KeyNotFoundException($"Purchase return {id} not found.");
            await _shopLock.AcquireAsync(shopId);

            return await _db.PurchaseReturns
                .Include(r => r.PurchaseReturnDetails)
                .FirstOrDefaultAsync(r => r.Id == id)
                ?? throw new KeyNotFoundException($"Purchase return {id} not found.");
        }

        // Cross-checks the return against the real purchase via IPurchaseService
        // (not a raw duplicate query) — supplier must match, and quantity
        // returned (across ALL returns against this purchase, minus whatever
        // this specific return already contributed if editing) can never
        // exceed what was actually purchased for that product.
        // Counted in pieces, so a carton can be bought and single pieces of it returned.
        private async Task ValidateAgainstPurchaseAsync(int purchaseId, int supplierId, List<CreatePurchaseReturnDetailDto> items, PackSizes sizes, int? excludingReturnId)
        {
            var purchase = await _purchaseService.GetByIdAsync(purchaseId)
                ?? throw new InvalidOperationException($"Purchase {purchaseId} not found.");

            if (purchase.SupplierId != supplierId)
                throw new InvalidOperationException("The selected purchase does not belong to the selected supplier.");

            var alreadyReturnedQuery = _db.PurchaseReturnDetails
                .Where(d => d.PurchaseReturn.PurchaseId == purchaseId);

            if (excludingReturnId.HasValue)
                alreadyReturnedQuery = alreadyReturnedQuery.Where(d => d.PurchaseReturnId != excludingReturnId.Value);

            var alreadyReturnedByProduct = await alreadyReturnedQuery
                .GroupBy(d => d.ProductId)
                .Select(g => new { ProductId = g.Key, Quantity = g.Sum(x => x.Quantity * x.PiecesPerPack) })
                .ToDictionaryAsync(x => x.ProductId, x => x.Quantity);

            foreach (var group in items.GroupBy(i => i.ProductId))
            {
                var originalLines = purchase.Items.Where(i => i.ProductId == group.Key).ToList();
                if (originalLines.Count == 0)
                    throw new InvalidOperationException($"Product {group.Key} was not part of the original purchase.");

                var bought = originalLines.Sum(l => Packs.Pieces(l.Quantity, l.PiecesPerPack));
                var maxReturnable = bought - alreadyReturnedByProduct.GetValueOrDefault(group.Key, 0);
                var wanted = group.Sum(i => Packs.Pieces(i.Quantity, sizes.PiecesPer(i.ProductId, i.PackId)));

                if (wanted > maxReturnable)
                    throw new InvalidOperationException(
                        $"Cannot return {wanted:0.###} pieces of '{originalLines[0].ProductName}': only {maxReturnable:0.###} can still be returned from this purchase.");
            }
        }

        private void AddStockTransactions(PurchaseReturn purchaseReturn)
        {
            foreach (var d in purchaseReturn.PurchaseReturnDetails)
            {
                _db.StockTransactions.Add(new StockTransaction
                {
                    ProductId = d.ProductId,
                    TransactionType = StockTransactionType.PURCHASE_RETURN,
                    QuantityIn = 0,
                    QuantityOut = d.Pieces(),
                    ReferenceType = "PurchaseReturn",
                    ReferenceId = purchaseReturn.Id,
                    TransactionDate = purchaseReturn.ReturnDate,
                    Remarks = $"Purchase return {purchaseReturn.ReturnNo}"
                });
            }
        }

        private static (decimal subTotal, decimal grandTotal) CalculateTotals(List<CreatePurchaseReturnDetailDto> items, decimal headerDiscount, decimal headerTax)
        {
            var subTotal = items.Sum(i => i.Total);
            var grandTotal = Math.Max(0, subTotal - headerDiscount + headerTax);
            return (subTotal, grandTotal);
        }

        private static void ValidateItems(List<CreatePurchaseReturnDetailDto> items)
        {
            if (items is null || items.Count == 0)
                throw new InvalidOperationException("A purchase return must have at least one item.");

            foreach (var item in items)
            {
                if (item.Quantity <= 0)
                    throw new InvalidOperationException("Item quantity must be greater than zero.");
                if (item.PurchasePrice < 0)
                    throw new InvalidOperationException("Item purchase price cannot be negative.");
            }
        }

        private async Task<string> GenerateNextReturnNoAsync(int shopId)
        {
            return await DocumentNumbers.NextAsync(_db, shopId, "PurchaseReturn", "RET",
                _db.PurchaseReturns.IgnoreQueryFilters().Where(x => x.ShopId == shopId).Select(x => x.ReturnNo));
        }
    }
}