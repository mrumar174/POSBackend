using Microsoft.EntityFrameworkCore;
using POS.Entities.Services.Catalog;
using POS.DTOs.Common;
using POS.DTOs.Sales;
using POS.Entities.Common;
using POS.Entities.Customers;
using POS.Entities.Data;
using POS.Entities.Inventory;
using POS.Entities.IServices;
using POS.Entities.IServices.Finance;
using POS.Entities.IServices.Inventory;
using POS.Entities.IServices.Sales;
using POS.Entities.Sales;
using POS.Entities.Services.Customers;
using POS.Entities.Services.Finance;

namespace POS.Entities.Services.Sales
{
    public class SaleReturnService : ISaleReturnService
    {
        private const string NoInvoicePermission = "SaleReturns.NoInvoice";

        private readonly ApplicationDbContext _db;
        private readonly ICurrentUserService _currentUser;
        private readonly IProductCostService _costs;
        private readonly IBatchService _batchService;
        private readonly ITillPeriodService _periods;
        private readonly IShopLock _shopLock;

        public SaleReturnService(
            ApplicationDbContext db,
            ICurrentUserService currentUser,
            IProductCostService costs,
            IBatchService batchService,
            ITillPeriodService periods,
            IShopLock shopLock)
        {
            _db = db;
            _currentUser = currentUser;
            _costs = costs;
            _batchService = batchService;
            _periods = periods;
            _shopLock = shopLock;
        }

        private IQueryable<SaleReturnDto> ProjectToDto() =>
            _db.SaleReturns
                .Include(r => r.Sale)
                .Include(r => r.SaleReturnDetails).ThenInclude(d => d.Product)
                .Select(r => new SaleReturnDto
                {
                    Id = r.Id,
                    ReturnNo = r.ReturnNo,
                    SaleId = r.SaleId,
                    InvoiceNo = r.Sale != null ? r.Sale.InvoiceNo : null,
                    CustomerName = r.Sale != null ? r.Sale.CustomerName : null,
                    ReturnDate = r.ReturnDate,
                    SubTotal = r.SubTotal,
                    Discount = r.Discount,
                    Tax = r.Tax,
                    GrandTotal = r.GrandTotal,
                    BalanceReduced = r.BalanceReduced,
                    RefundAmount = r.RefundAmount,
                    RefundMethodId = r.RefundMethodId,
                    RefundMethodName = r.RefundMethod != null ? r.RefundMethod.Name : null,
                    Remarks = r.Remarks,
                    Items = r.SaleReturnDetails.Select(d => new SaleReturnDetailDto
                    {
                        Id = d.Id,
                        ProductId = d.ProductId,
                        ProductName = d.Product.Name,
                        Quantity = d.Quantity,
                        PackId = d.PackId,
                        PackName = d.Pack != null ? d.Pack.Name : null,
                        PiecesPerPack = d.PiecesPerPack,
                        SalePrice = d.SalePrice,
                        Discount = d.Discount,
                        Tax = d.Tax,
                        Total = d.Total,
                        SaleDetailId = d.SaleDetailId,
                        BatchId = d.BatchId,
                        BatchNo = d.Batch != null ? d.Batch.BatchNo : null,
                        IsDamaged = d.IsDamaged
                    }).ToList()
                });

        public async Task<PagedResultDto<SaleReturnDto>> SearchAsync(SaleReturnQueryDto query)
        {
            var q = ProjectToDto();

            if (!string.IsNullOrWhiteSpace(query.ReturnNo))
                q = q.Where(r => r.ReturnNo.ToLower().Contains(query.ReturnNo.ToLower()));

            if (query.SaleId.HasValue)
                q = q.Where(r => r.SaleId == query.SaleId.Value);

            if (query.FromDate.HasValue)
                q = q.Where(r => r.ReturnDate >= query.FromDate.Value.Date);

            if (query.ToDate.HasValue)
                q = q.Where(r => r.ReturnDate < query.ToDate.Value.Date.AddDays(1));

            q = q.OrderByDescending(r => r.ReturnDate).ThenByDescending(r => r.Id);

            var totalCount = await q.CountAsync();
            var page = Math.Max(query.Page, 1);
            var pageSize = Math.Clamp(query.PageSize, 1, 100);

            var items = await q.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();

            return new PagedResultDto<SaleReturnDto>
            {
                Items = items,
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize
            };
        }

        public async Task<SaleReturnDto?> GetByIdAsync(int id)
            => await ProjectToDto().FirstOrDefaultAsync(r => r.Id == id);

        public async Task<List<ReturnableLineDto>> GetReturnableLinesAsync(int saleId, int? exceptReturnId)
        {
            var sale = await LoadSaleAsync(saleId);
            var lines = GetLineStates(sale, await GetEarlierReturnsAsync(saleId, exceptReturnId));

            var productIds = lines.Select(l => l.Line.ProductId).ToList();
            var names = await _db.Products.IgnoreQueryFilters().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name);
            var batchIds = lines.Where(l => l.Line.BatchId != null).Select(l => l.Line.BatchId!.Value).ToList();
            var batches = await _db.ProductBatches.Where(b => batchIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id);
            var packIds = lines.Where(l => l.Line.PackId != null).Select(l => l.Line.PackId!.Value).ToList();
            var packNames = await _db.ProductPacks.IgnoreQueryFilters().Where(p => packIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name);

            return lines.Select(l =>
            {
                var batch = l.Line.BatchId is int id ? batches.GetValueOrDefault(id) : null;
                return new ReturnableLineDto
                {
                    SaleDetailId = l.Line.Id,
                    ProductId = l.Line.ProductId,
                    ProductName = names.GetValueOrDefault(l.Line.ProductId),
                    BatchNo = batch?.BatchNo,
                    ExpiryDate = batch?.ExpiryDate,
                    SalePrice = l.Line.SalePrice,
                    PackId = l.Line.PackId,
                    PackName = l.Line.PackId is int packId ? packNames.GetValueOrDefault(packId) : null,
                    PiecesPerPack = l.Line.PiecesPerPack,
                    QuantitySold = l.Line.Quantity,
                    QuantityReturned = l.ReturnedQuantity,
                    QuantityLeft = l.QuantityLeft
                };
            }).ToList();
        }

        public async Task<SaleReturnPreviewDto> PreviewAsync(CreateSaleReturnDto dto, int? exceptReturnId)
        {
            var draft = await CalculateAsync(dto, exceptReturnId);
            return new SaleReturnPreviewDto
            {
                ItemTotals = draft.ItemTotals,
                SubTotal = draft.SubTotal,
                Discount = draft.Discount,
                Tax = draft.Tax,
                GrandTotal = draft.GrandTotal,
                DueReduced = draft.DueReduced,
                BalanceReduced = draft.BalanceReduced,
                RefundAmount = draft.RefundAmount
            };
        }

        public async Task<SaleReturnDto> CreateAsync(CreateSaleReturnDto dto)
        {
            var shopId = _currentUser.ShopId ?? throw new InvalidOperationException("No shop selected.");

            using var transaction = await _db.Database.BeginTransactionAsync();
            await _shopLock.AcquireAsync(shopId);
            await _periods.EnsureCanAddAsync(shopId, dto.ReturnDate);

            var draft = await CalculateAsync(dto, exceptReturnId: null);
            var saleReturn = new SaleReturn
            {
                ReturnNo = await GenerateNextReturnNoAsync(shopId),
                ShopId = shopId,
                RegisterSessionId = await _periods.GetOpenShiftIdAsync(shopId)
            };
            _db.SaleReturns.Add(saleReturn);

            await ApplyAsync(saleReturn, dto, draft);
            await transaction.CommitAsync();

            return await GetByIdAsync(saleReturn.Id) ?? throw new InvalidOperationException("Failed to reload sale return.");
        }

        public async Task<SaleReturnDto> UpdateAsync(int id, CreateSaleReturnDto dto)
        {
            using var transaction = await _db.Database.BeginTransactionAsync();
            var saleReturn = await LockAndLoadAsync(id);
            await _periods.EnsureCanAddAsync(saleReturn.ShopId, dto.ReturnDate);

            var draft = await CalculateAsync(dto, exceptReturnId: id);
            var touched = await ReverseAsync(saleReturn);
            await ApplyAsync(saleReturn, dto, draft);
            await EnsureStockNotNegativeAsync(touched);
            await transaction.CommitAsync();

            return await GetByIdAsync(id) ?? throw new InvalidOperationException("Failed to reload sale return.");
        }

        public async Task DeleteAsync(int id)
        {
            using var transaction = await _db.Database.BeginTransactionAsync();
            var saleReturn = await LockAndLoadAsync(id);

            var touched = await ReverseAsync(saleReturn);
            _db.SaleReturns.Remove(saleReturn);
            await _db.SaveChangesAsync();
            await EnsureStockNotNegativeAsync(touched);
            await transaction.CommitAsync();
        }

        // ---------- working out the amounts ----------

        private sealed class Draft
        {
            public Sale? Sale { get; init; }
            public List<SaleReturnDetail> Details { get; } = new();
            public List<decimal> ItemTotals { get; } = new();
            public decimal SubTotal { get; set; }
            public decimal Discount { get; set; }
            public decimal Tax { get; set; }
            public decimal GrandTotal { get; set; }
            public decimal DueReduced { get; set; }
            public decimal BalanceReduced { get; set; }
            public decimal RefundAmount { get; set; }
        }

        /// <summary>One sold line and what has come back of it so far.</summary>
        private sealed class LineState
        {
            public required SaleDetail Line { get; init; }
            public decimal ReturnedQuantity { get; set; }
            public decimal ReturnedTotal { get; set; }
            public decimal ReturnedTax { get; set; }
            public decimal QuantityLeft => Math.Max(0, Line.Quantity - ReturnedQuantity);
        }

        private async Task<Draft> CalculateAsync(CreateSaleReturnDto dto, int? exceptReturnId)
        {
            if (dto.Items is null || dto.Items.Count == 0)
                throw new InvalidOperationException("A sale return must have at least one item.");
            if (dto.Items.Any(i => i.Quantity <= 0))
                throw new InvalidOperationException("Item quantity must be greater than zero.");

            return dto.SaleId.HasValue
                ? await CalculateFromSaleAsync(dto, dto.SaleId.Value, exceptReturnId)
                : await CalculateWithoutInvoiceAsync(dto);
        }

        private async Task<Draft> CalculateFromSaleAsync(CreateSaleReturnDto dto, int saleId, int? exceptReturnId)
        {
            var sale = await LoadSaleAsync(saleId);
            if (TillPeriodService.ToDay(dto.ReturnDate) < TillPeriodService.ToDay(sale.SaleDate))
                throw new InvalidOperationException("The return date cannot be before the sale date.");

            var earlier = await GetEarlierReturnsAsync(saleId, exceptReturnId);
            var lines = GetLineStates(sale, earlier);
            var draft = new Draft { Sale = sale };

            foreach (var item in dto.Items)
            {
                var matching = lines
                    .Where(l => l.Line.ProductId == item.ProductId && (item.SaleDetailId is null ? l.Line.PackId == item.PackId : l.Line.Id == item.SaleDetailId))
                    .ToList();
                if (matching.Count == 0)
                    throw new InvalidOperationException($"Product {item.ProductId} was not part of the original sale.");

                var left = matching.Sum(l => l.QuantityLeft);
                if (item.Quantity > left)
                {
                    var name = await _db.Products.IgnoreQueryFilters().Where(p => p.Id == item.ProductId).Select(p => p.Name).FirstOrDefaultAsync();
                    throw new InvalidOperationException($"Cannot return {item.Quantity:0.###} of '{name}'. Only {left:0.###} can still be returned from this sale.");
                }

                // A product can be spread over several lines (one per batch).
                var open = item.Quantity;
                var itemTotal = 0m;
                foreach (var state in matching.Where(l => l.QuantityLeft > 0))
                {
                    if (open <= 0) break;
                    var quantity = Math.Min(open, state.QuantityLeft);
                    open -= quantity;

                    var detail = TakeBack(state, quantity, item.IsDamaged);
                    draft.Details.Add(detail);
                    itemTotal += detail.Total;
                }
                draft.ItemTotals.Add(itemTotal);
            }

            draft.SubTotal = draft.Details.Sum(d => d.Total);

            // Share of the invoice discount and tax. What was really taken off: the total never goes below zero.
            var linesTotal = sale.SaleDetails.Sum(d => d.Total);
            var invoiceDiscount = Math.Max(0, linesTotal + sale.Tax - sale.GrandTotal);
            if (lines.All(l => l.QuantityLeft == 0))
            {
                // Everything is back now: take what is left, so no rounding difference stays behind.
                draft.Discount = Math.Max(0, invoiceDiscount - earlier.Sum(r => r.Discount));
                draft.Tax = Math.Max(0, sale.Tax - earlier.Sum(r => r.Tax));
            }
            else if (linesTotal > 0)
            {
                draft.Discount = Round(invoiceDiscount * draft.SubTotal / linesTotal);
                draft.Tax = Round(sale.Tax * draft.SubTotal / linesTotal);
            }

            // All returns together never give back more than the invoice was worth.
            var uncapped = draft.SubTotal - draft.Discount + draft.Tax;
            var mostLeft = Math.Max(0, sale.GrandTotal - earlier.Sum(r => r.GrandTotal));
            draft.GrandTotal = Math.Clamp(uncapped, 0, mostLeft);
            draft.Discount += uncapped - draft.GrandTotal;

            await SplitBetweenBalanceAndRefundAsync(draft, sale, earlier.Sum(r => r.DueReduced), exceptReturnId);
            return draft;
        }

        private static SaleReturnDetail TakeBack(LineState state, decimal quantity, bool isDamaged)
        {
            var line = state.Line;
            var rest = quantity >= state.QuantityLeft;
            var total = rest ? Math.Max(0, line.Total - state.ReturnedTotal) : Round(line.Total * quantity / line.Quantity);
            var tax = rest ? Math.Max(0, line.Tax - state.ReturnedTax) : Round(line.Tax * quantity / line.Quantity);

            state.ReturnedQuantity += quantity;
            state.ReturnedTotal += total;
            state.ReturnedTax += tax;

            return new SaleReturnDetail
            {
                SaleDetailId = line.Id,
                ProductId = line.ProductId,
                BatchId = line.BatchId,
                Quantity = quantity,
                PackId = line.PackId,
                PiecesPerPack = line.PiecesPerPack,
                SalePrice = line.SalePrice,
                Discount = Math.Max(0, Round(quantity * line.SalePrice + tax - total)),
                Tax = tax,
                Total = total,
                UnitCost = line.UnitCost,
                IsDamaged = isDamaged
            };
        }

        // A return first lowers what is still unpaid on the invoice. Only the rest is handed back.
        private async Task SplitBetweenBalanceAndRefundAsync(Draft draft, Sale sale, decimal dueReducedEarlier, int? exceptReturnId)
        {
            var due = Math.Max(0, sale.GrandTotal - sale.PaidAmount - dueReducedEarlier);
            draft.DueReduced = Math.Min(draft.GrandTotal, due);

            var onAccount = sale.CustomerId.HasValue && await _db.CustomerCredits
                .AnyAsync(c => c.SaleId == sale.Id && c.Type == CustomerCreditType.Credit);
            if (!onAccount)
            {
                draft.RefundAmount = draft.GrandTotal - draft.DueReduced;
                return;
            }

            // The customer may have paid without naming this invoice. Then the balance is already lower
            // than the invoice says, and that part is real money to give back.
            var customer = await _db.Customers.IgnoreQueryFilters().FirstAsync(c => c.Id == sale.CustomerId);
            var balance = await CustomerAccount.GetBalanceInAllShopsAsync(_db, customer, exceptReturnId: exceptReturnId);
            draft.BalanceReduced = Math.Min(draft.DueReduced, Math.Max(0, balance));
            draft.RefundAmount = draft.GrandTotal - draft.BalanceReduced;
        }

        private async Task<Draft> CalculateWithoutInvoiceAsync(CreateSaleReturnDto dto)
        {
            if (!_currentUser.HasPermission(NoInvoicePermission))
                throw new InvalidOperationException("Select the original invoice. You are not allowed to take a return without one.");

            var ids = dto.Items.Select(i => i.ProductId).Distinct().ToList();
            if (await _db.Products.CountAsync(p => ids.Contains(p.Id)) != ids.Count)
                throw new InvalidOperationException("One of the products does not exist.");
            if (dto.Discount < 0 || dto.Tax < 0)
                throw new InvalidOperationException("Discount and tax cannot be negative.");

            var costs = await _costs.GetUnitCostsAsync(ids.Select(i => (i, (int?)null)));
            var sizes = await PackSizes.LoadAsync(_db, dto.Items.Select(i => (i.ProductId, i.PackId)));
            var draft = new Draft();
            foreach (var item in dto.Items)
            {
                var amount = Round(item.Quantity * item.SalePrice);
                if (item.SalePrice < 0 || item.Discount < 0 || item.Tax < 0)
                    throw new InvalidOperationException("Price, discount and tax cannot be negative.");
                if (item.Discount > amount)
                    throw new InvalidOperationException("An item's discount cannot be larger than its price.");

                var total = Round(amount - item.Discount + item.Tax);
                draft.ItemTotals.Add(total);
                draft.Details.Add(new SaleReturnDetail
                {
                    ProductId = item.ProductId,
                    Quantity = item.Quantity,
                    PackId = item.PackId,
                    PiecesPerPack = sizes.PiecesPer(item.ProductId, item.PackId),
                    SalePrice = item.SalePrice,
                    Discount = item.Discount,
                    Tax = item.Tax,
                    Total = total,
                    UnitCost = costs[(item.ProductId, null)],
                    IsDamaged = item.IsDamaged
                });
            }

            draft.SubTotal = draft.Details.Sum(d => d.Total);
            if (dto.Discount > draft.SubTotal)
                throw new InvalidOperationException("The discount cannot be larger than the returned amount.");

            draft.Discount = Round(dto.Discount);
            draft.Tax = Round(dto.Tax);
            draft.GrandTotal = draft.SubTotal - draft.Discount + draft.Tax;
            draft.RefundAmount = draft.GrandTotal;
            return draft;
        }

        private async Task<Sale> LoadSaleAsync(int saleId)
        {
            var sale = await _db.Sales.Include(s => s.SaleDetails).FirstOrDefaultAsync(s => s.Id == saleId)
                ?? throw new InvalidOperationException($"Sale {saleId} not found.");
            return sale.Status == Common.SaleStatus.Completed
                ? sale
                : throw new InvalidOperationException("A held bill was never sold, so nothing can be returned from it.");
        }

        private async Task<List<SaleReturn>> GetEarlierReturnsAsync(int saleId, int? exceptReturnId) =>
            await _db.SaleReturns.AsNoTracking()
                .Include(r => r.SaleReturnDetails)
                .Where(r => r.SaleId == saleId && r.Id != exceptReturnId)
                .ToListAsync();

        private static List<LineState> GetLineStates(Sale sale, List<SaleReturn> earlier)
        {
            var lines = sale.SaleDetails.OrderBy(d => d.Id).Select(d => new LineState { Line = d }).ToList();

            foreach (var returned in earlier.SelectMany(r => r.SaleReturnDetails).OrderByDescending(d => d.SaleDetailId.HasValue))
            {
                // Returns from before this link existed only know the product: spread them over its lines.
                var targets = lines.Where(l => returned.SaleDetailId.HasValue
                    ? l.Line.Id == returned.SaleDetailId
                    : l.Line.ProductId == returned.ProductId);

                var open = returned.Quantity;
                foreach (var state in targets)
                {
                    if (open <= 0) break;
                    var quantity = Math.Min(open, state.QuantityLeft);
                    if (quantity <= 0) continue;
                    open -= quantity;
                    state.ReturnedQuantity += quantity;
                    state.ReturnedTotal += Round(returned.Total * quantity / returned.Quantity);
                    state.ReturnedTax += Round(returned.Tax * quantity / returned.Quantity);
                }
            }
            return lines;
        }

        private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

        // ---------- saving and undoing ----------

        private async Task<SaleReturn> LockAndLoadAsync(int id)
        {
            var shopId = await _db.SaleReturns.Where(r => r.Id == id).Select(r => (int?)r.ShopId).FirstOrDefaultAsync()
                ?? throw new KeyNotFoundException($"Sale return {id} not found.");
            await _shopLock.AcquireAsync(shopId);

            var saleReturn = await _db.SaleReturns
                .Include(r => r.SaleReturnDetails)
                .FirstOrDefaultAsync(r => r.Id == id)
                ?? throw new KeyNotFoundException($"Sale return {id} not found.");
            await _periods.EnsureCanChangeAsync(shopId, saleReturn.ReturnDate, saleReturn.RegisterSessionId);
            return saleReturn;
        }

        private async Task ApplyAsync(SaleReturn saleReturn, CreateSaleReturnDto dto, Draft draft)
        {
            if (draft.RefundAmount > 0) await EnsureRefundMethodAsync(dto.RefundMethodId);

            saleReturn.SaleId = dto.SaleId;
            saleReturn.ReturnDate = dto.ReturnDate;
            saleReturn.SubTotal = draft.SubTotal;
            saleReturn.Discount = draft.Discount;
            saleReturn.Tax = draft.Tax;
            saleReturn.GrandTotal = draft.GrandTotal;
            saleReturn.DueReduced = draft.DueReduced;
            saleReturn.BalanceReduced = draft.BalanceReduced;
            saleReturn.RefundAmount = draft.RefundAmount;
            saleReturn.RefundMethodId = draft.RefundAmount > 0 ? dto.RefundMethodId : null;
            saleReturn.Remarks = dto.Remarks;
            foreach (var detail in draft.Details)
                saleReturn.SaleReturnDetails.Add(detail);

            if (draft.Sale != null) draft.Sale.DueAmount -= draft.DueReduced;
            await _db.SaveChangesAsync(); // gives the return its id

            if (draft.BalanceReduced > 0)
            {
                _db.CustomerCredits.Add(new CustomerCredit
                {
                    CreditNo = await CustomerAccount.NextNumberAsync(_db, saleReturn.ShopId, CustomerCreditType.Return),
                    CustomerId = draft.Sale!.CustomerId!.Value,
                    SaleId = draft.Sale.Id,
                    SaleReturnId = saleReturn.Id,
                    TransactionDate = saleReturn.ReturnDate,
                    Type = CustomerCreditType.Return,
                    Amount = draft.BalanceReduced,
                    Remarks = $"Return {saleReturn.ReturnNo} on sale {draft.Sale.InvoiceNo}",
                    ShopId = saleReturn.ShopId
                });
            }

            // Back into the batch it was sold from. An expired batch stays unsellable there.
            foreach (var detail in draft.Details.Where(d => !d.IsDamaged))
            {
                _db.StockTransactions.Add(new StockTransaction
                {
                    ProductId = detail.ProductId,
                    BatchId = detail.BatchId,
                    TransactionType = StockTransactionType.SALE_RETURN,
                    QuantityIn = detail.Pieces(),
                    QuantityOut = 0,
                    ReferenceType = "SaleReturn",
                    ReferenceId = saleReturn.Id,
                    TransactionDate = saleReturn.ReturnDate,
                    Remarks = $"Sale return {saleReturn.ReturnNo}",
                    ShopId = saleReturn.ShopId
                });
            }
            await _db.SaveChangesAsync();
        }

        /// <summary>Undoes everything ApplyAsync did. Returns the stock rows that were taken out again.</summary>
        private async Task<List<StockTransaction>> ReverseAsync(SaleReturn saleReturn)
        {
            var stockRows = await _db.StockTransactions
                .Where(s => s.ReferenceType == "SaleReturn" && s.ReferenceId == saleReturn.Id)
                .ToListAsync();
            _db.StockTransactions.RemoveRange(stockRows);

            var credits = await _db.CustomerCredits.Where(c => c.SaleReturnId == saleReturn.Id).ToListAsync();
            _db.CustomerCredits.RemoveRange(credits);

            if (saleReturn.SaleId.HasValue && saleReturn.DueReduced > 0)
            {
                var sale = await _db.Sales.FirstAsync(s => s.Id == saleReturn.SaleId);
                sale.DueAmount += saleReturn.DueReduced;
            }

            _db.SaleReturnDetails.RemoveRange(saleReturn.SaleReturnDetails);
            saleReturn.SaleReturnDetails.Clear();
            await _db.SaveChangesAsync();
            return stockRows;
        }

        private async Task EnsureStockNotNegativeAsync(List<StockTransaction> removedRows)
        {
            await _batchService.EnsureNoNegativeBatchStockAsync(removedRows.Where(r => r.BatchId.HasValue).Select(r => r.BatchId!.Value));

            var productIds = removedRows.Select(r => r.ProductId).Distinct().ToList();
            var negative = await _db.StockTransactions
                .Where(t => productIds.Contains(t.ProductId))
                .GroupBy(t => t.ProductId)
                .Select(g => new { ProductId = g.Key, Quantity = g.Sum(t => t.QuantityIn - t.QuantityOut) })
                .Where(x => x.Quantity < 0)
                .Select(x => (int?)x.ProductId)
                .FirstOrDefaultAsync();
            if (negative is null) return;

            var name = await _db.Products.Where(p => p.Id == negative).Select(p => p.Name).FirstOrDefaultAsync();
            throw new InvalidOperationException($"The returned '{name}' was already sold again, so this return can't be changed.");
        }

        private async Task EnsureRefundMethodAsync(int? methodId)
        {
            var name = await _db.PaymentMethods.Where(m => m.Id == methodId).Select(m => m.Name).FirstOrDefaultAsync()
                ?? throw new InvalidOperationException("Choose how the money is given back.");
            if (name.Trim().ToLower() is "credit" or "cradit")
                throw new InvalidOperationException("Money can't be given back as credit. Choose another refund method.");
        }

        private async Task<string> GenerateNextReturnNoAsync(int shopId)
        {
            return await DocumentNumbers.NextAsync(_db, shopId, "SaleReturn", "SRET",
                _db.SaleReturns.IgnoreQueryFilters().Where(x => x.ShopId == shopId).Select(x => x.ReturnNo));
        }
    }
}