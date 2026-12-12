using POS.Entities.IServices.Finance;
using POS.Entities.Services.Customers;
using Microsoft.EntityFrameworkCore;
using POS.Entities.Services.Catalog;
using POS.DTOs.Common;
using POS.DTOs.Sales;
using POS.Entities.Common;
using POS.Entities.Customers;
using POS.Entities.Data;
using POS.Entities.Inventory;
using POS.Entities.IServices;
using POS.Entities.IServices.Inventory;
using POS.Entities.IServices.Sales;
using POS.Entities.Sales;

namespace POS.Entities.Services.Sales
{
    public class SaleService : ISaleService
    {
        private const string ChangePricePermission = "Sales.ChangePrice";
        private const string ExtraDiscountPermission = "Sales.ExtraDiscount";

        private readonly ApplicationDbContext _db;
        private readonly ICurrentUserService _currentUser;
        private readonly IStockService _stockService;
        private readonly IBatchService _batchService;
        private readonly IProductCostService _costs;
        private readonly ITillPeriodService _periods;
        private readonly IShopLock _shopLock;

        public SaleService(
            ApplicationDbContext db, 
            ICurrentUserService currentUser, 
            IStockService stockService,
            IBatchService batchService,
            IProductCostService costs,
            ITillPeriodService periods,
            IShopLock shopLock
            )
        {
            _db = db;
            _currentUser = currentUser;
            _stockService = stockService;
            _batchService = batchService;
            _costs = costs;
            _periods = periods;
            _shopLock = shopLock;
        }

        private IQueryable<SaleDto> ProjectToDto(IQueryable<Sale> query) =>
            query
                .Include(s => s.PaymentMethod)
                .Include(s => s.SalePayments).ThenInclude(p => p.PaymentMethod)
                .Include(s => s.SaleDetails).ThenInclude(d => d.Product)
                .Select(s => new SaleDto
                {
                    Id = s.Id,
                    InvoiceNo = s.InvoiceNo,
                    CustomerId = s.CustomerId,
                    CustomerName = s.CustomerName,
                    SaleDate = s.SaleDate,
                    SubTotal = s.SubTotal,
                    DiscountType = s.DiscountType,
                    DiscountValue = s.DiscountValue,
                    Discount = s.Discount,
                    Tax = s.Tax,
                    GrandTotal = s.GrandTotal,
                    PaidAmount = s.PaidAmount,
                    DueAmount = s.DueAmount,
                    ChangeAmount = s.ChangeAmount,
                    PaymentMethodId = s.PaymentMethodId,
                    PaymentMethodName = s.PaymentMethod != null ? s.PaymentMethod.Name : null,
                    Status = s.Status == Common.SaleStatus.Held
                        ? POS.DTOs.Sales.SaleStatus.Held
                        : POS.DTOs.Sales.SaleStatus.Completed,
                    HoldReference = s.HoldReference,
                    Remarks = s.Remarks,
                    Items = s.SaleDetails.Select(d => new SaleDetailDto
                    {
                        Id = d.Id,
                        ProductId = d.ProductId,
                        ProductName = d.Product.Name,
                        Quantity = d.Quantity,
                        PackId = d.PackId,
                        PackName = d.Pack != null ? d.Pack.Name : null,
                        PiecesPerPack = d.PiecesPerPack,
                        SalePrice = d.SalePrice,
                        DiscountType = d.DiscountType,
                        DiscountValue = d.DiscountValue,
                        Discount = d.Discount,
                        Tax = d.Tax,
                        Total = d.Total,
                        BatchId = d.BatchId,
                        BatchNo = d.Batch != null ? d.Batch.BatchNo : null,
                        ExpiryDate = d.Batch != null ? d.Batch.ExpiryDate : null,
                    }).ToList(),
                    Payments = s.SalePayments.Select(p => new SalePaymentDto
                    {
                        Id = p.Id,
                        PaymentMethodId = p.PaymentMethodId,
                        PaymentMethodName = p.PaymentMethod.Name,
                        Amount = p.Amount,
                        ReferenceNo = p.ReferenceNo
                    }).ToList()
                });

        public async Task<PagedResultDto<SaleDto>> SearchAsync(DocumentQueryDto query)
        {
            var sales = _db.Sales.Where(s => s.Status == Common.SaleStatus.Completed);

            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                var text = query.Search.Trim();
                sales = sales.Where(s => s.InvoiceNo.Contains(text) || (s.CustomerName != null && s.CustomerName.Contains(text))
                    || (s.Customer != null && s.Customer.Name.Contains(text)));
            }
            if (query.FromDate.HasValue) sales = sales.Where(s => s.SaleDate >= query.FromDate.Value.Date);
            if (query.ToDate.HasValue) sales = sales.Where(s => s.SaleDate < query.ToDate.Value.Date.AddDays(1));

            return await ProjectToDto(sales.OrderByDescending(s => s.SaleDate).ThenByDescending(s => s.Id))
                .ToPagedAsync(query.Page, query.PageSize);
        }

        public async Task<List<SaleDto>> GetHeldAsync()
            => await ProjectToDto(_db.Sales.Where(s => s.Status == Common.SaleStatus.Held))
                .OrderByDescending(s => s.SaleDate)
                .ThenByDescending(s => s.Id)
                .ToListAsync();

        public async Task<SaleDto?> GetByIdAsync(int id)
            => await ProjectToDto(_db.Sales.Where(s => s.Id == id)).FirstOrDefaultAsync();

        public async Task<SaleDto> CreateAsync(CreateSaleDto dto)
        {
            ValidateAmounts(dto);

            var shopId = _currentUser.ShopId ?? throw new InvalidOperationException("No shop selected.");
            var (subTotal, grandTotal) = CalculateTotals(dto.Items, dto.DiscountType, dto.DiscountValue, dto.Tax, out var headerDiscount);

            using var transaction = await _db.Database.BeginTransactionAsync();
            try
            {
                await _shopLock.AcquireAsync(shopId);

                var alreadySaved = await FindByRequestIdAsync(shopId, dto.RequestId, grandTotal);
                if (alreadySaved != null) return alreadySaved;

                var sizes = await PackSizes.LoadAsync(_db, dto.Items.Select(i => (i.ProductId, i.PackId)));
                var notes = await EnsurePriceAndDiscountAllowedAsync(dto, subTotal, headerDiscount, savedLines: null, sizes);
                await _periods.EnsureCanAddAsync(shopId, dto.SaleDate);
                var (payments, paidAmount, primaryPmId) = await ResolvePaymentsAsync(dto);
                await EnsureCustomerCanOweAsync(dto, Math.Max(0, grandTotal - paidAmount), savedSale: null);

                var invoiceNo = dto.IsHeld
                    ? await GenerateNextHoldNoAsync(shopId)
                    : await GenerateNextInvoiceNoAsync(shopId);

                var sale = new Sale
                {
                    RequestId = dto.RequestId,
                    InvoiceNo = invoiceNo,
                    CustomerId = dto.CustomerId,
                    CustomerName = dto.CustomerName,
                    SaleDate = dto.SaleDate,
                    SubTotal = subTotal,
                    DiscountType = dto.DiscountType,
                    DiscountValue = dto.DiscountValue,
                    Discount = headerDiscount,
                    Tax = dto.Tax,
                    GrandTotal = grandTotal,
                    PaidAmount = dto.IsHeld ? 0 : paidAmount,
                    DueAmount = dto.IsHeld ? 0 : Math.Max(0, grandTotal - paidAmount),
                    ChangeAmount = dto.IsHeld ? 0 : (paidAmount > grandTotal ? paidAmount - grandTotal : 0),
                    PaymentMethodId = dto.IsHeld ? null : primaryPmId,
                    RegisterSessionId = dto.IsHeld ? null : await _periods.GetOpenShiftIdAsync(shopId),
                    Status = dto.IsHeld ? Common.SaleStatus.Held : Common.SaleStatus.Completed,
                    HoldReference = dto.IsHeld ? dto.HoldReference : null,
                    Remarks = dto.Remarks
                };
                AddNotes(notes, sale);

                if (dto.IsHeld)
                {
                    // Held/parked carts do not reserve/deduct stock or create credit/payment rows.
                    foreach (var item in dto.Items)
                        sale.SaleDetails.Add(BuildHeldDetail(item, sizes.PiecesPer(item.ProductId, item.PackId)));

                    _db.Sales.Add(sale);
                    await _db.SaveChangesAsync();
                    await transaction.CommitAsync();

                    return await GetByIdAsync(sale.Id) ?? throw new InvalidOperationException("Held sale created but failed to reload.");
                }

                var productDemands = dto.Items
                    .GroupBy(i => i.ProductId)
                    .Select(g => new { ProductId = g.Key, TotalQuantity = g.Sum(x => Packs.Pieces(x.Quantity, sizes.PiecesPer(x.ProductId, x.PackId))) })
                    .ToList();

                foreach (var demand in productDemands)
                {
                    var currentStock = await _stockService.GetProductStockAsync(demand.ProductId);
                    if (demand.TotalQuantity > currentStock)
                    {
                        var productName = await _db.Products.Where(p => p.Id == demand.ProductId).Select(p => p.Name).FirstOrDefaultAsync();
                        throw new InvalidOperationException($"Insufficient stock for '{productName}'. Available: {currentStock:0.###}, Requested: {demand.TotalQuantity:0.###}");
                    }
                }

                var slotsByProduct = await AllocateBatchesAsync(productDemands.Select(d => (d.ProductId, d.TotalQuantity)));

                foreach (var item in dto.Items)
                {
                    var pieces = sizes.PiecesPer(item.ProductId, item.PackId);
                    var allocations = TakeAllocations(slotsByProduct[item.ProductId], Packs.Pieces(item.Quantity, pieces));
                    foreach (var detail in BuildDetails(item, allocations, pieces))
                        sale.SaleDetails.Add(detail);
                }
                await SetUnitCostsAsync(sale.SaleDetails, savedLines: null);

                foreach (var p in payments)
                    sale.SalePayments.Add(p);

                _db.Sales.Add(sale);
                await _db.SaveChangesAsync();

                ApplyStockTransactions(sale);

                // If customer is selected and there is a due/credit amount, record customer credit
                if (sale.CustomerId.HasValue && sale.DueAmount > 0)
                {
                    var creditNo = await CustomerAccount.NextNumberAsync(_db, shopId, CustomerCreditType.Credit);
                    _db.CustomerCredits.Add(new CustomerCredit
                    {
                        CreditNo = creditNo,
                        CustomerId = sale.CustomerId.Value,
                        SaleId = sale.Id,
                        TransactionDate = sale.SaleDate,
                        Type = CustomerCreditType.Credit,
                        Amount = sale.DueAmount,
                        Remarks = $"Credit on Sale #{invoiceNo}",
                        TenantId = _currentUser.TenantId,
                        ShopId = shopId
                    });
                }

                await _db.SaveChangesAsync();
                await transaction.CommitAsync();

                return await GetByIdAsync(sale.Id) ?? throw new InvalidOperationException("Sale created but failed to reload.");
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task<SaleDto> UpdateAsync(int id, CreateSaleDto dto)
        {
            ValidateAmounts(dto);
            var (subTotal, grandTotal) = CalculateTotals(dto.Items, dto.DiscountType, dto.DiscountValue, dto.Tax, out var headerDiscount);

            using var transaction = await _db.Database.BeginTransactionAsync();
            try
            {
                var sale = await LockAndLoadAsync(id);
                var wasHeld = sale.Status == Common.SaleStatus.Held;
                var willBeHeld = dto.IsHeld;

                // The same request again: this held bill was already completed by the first one.
                if (!wasHeld && dto.RequestId.HasValue && sale.RequestId == dto.RequestId)
                    return (await GetByIdAsync(id))!;

                if (!wasHeld && willBeHeld)
                    throw new InvalidOperationException("A completed sale cannot be converted back into a held sale.");

                if (!wasHeld) await EnsureCanChangeAsync(sale);
                await _periods.EnsureCanAddAsync(sale.ShopId, dto.SaleDate);

                var savedLines = sale.SaleDetails.ToList();
                var sizes = await PackSizes.LoadAsync(_db, dto.Items.Select(i => (i.ProductId, i.PackId)),
                    savedLines.Select(l => (l.ProductId, l.PackId, l.PiecesPerPack)));
                AddNotes(await EnsurePriceAndDiscountAllowedAsync(dto, subTotal, headerDiscount, savedLines, sizes), sale);
                var (payments, paidAmount, primaryPmId) = await ResolvePaymentsAsync(dto);
                await EnsureCustomerCanOweAsync(dto, Math.Max(0, grandTotal - paidAmount), sale);

                if (!wasHeld)
                {
                    var oldStockRows = await _db.StockTransactions
                        .Where(s => s.ReferenceType == "Sale" && s.ReferenceId == sale.Id)
                        .ToListAsync();
                    _db.StockTransactions.RemoveRange(oldStockRows);
                    await _db.SaveChangesAsync();
                }

                _db.SaleDetails.RemoveRange(sale.SaleDetails);
                sale.SaleDetails.Clear();

                _db.SalePayments.RemoveRange(sale.SalePayments);
                sale.SalePayments.Clear();

                sale.CustomerId = dto.CustomerId;
                sale.CustomerName = dto.CustomerName;
                sale.SaleDate = dto.SaleDate;
                sale.SubTotal = subTotal;
                sale.DiscountType = dto.DiscountType;
                sale.DiscountValue = dto.DiscountValue;
                sale.Discount = headerDiscount;
                sale.Tax = dto.Tax;
                sale.Remarks = dto.Remarks;

                if (willBeHeld)
                {
                    sale.Status = Common.SaleStatus.Held;
                    sale.HoldReference = dto.HoldReference;
                    sale.GrandTotal = grandTotal;
                    sale.PaidAmount = 0;
                    sale.DueAmount = 0;
                    sale.ChangeAmount = 0;
                    sale.PaymentMethodId = null;

                    foreach (var item in dto.Items)
                        sale.SaleDetails.Add(BuildHeldDetail(item, sizes.PiecesPer(item.ProductId, item.PackId)));

                    await _db.SaveChangesAsync();
                    await transaction.CommitAsync();

                    return await GetByIdAsync(sale.Id) ?? throw new InvalidOperationException("Held sale updated but failed to reload.");
                }

                // Completing a held sale -> assign a real invoice number
                if (wasHeld)
                {
                    sale.InvoiceNo = await GenerateNextInvoiceNoAsync(sale.ShopId);
                    sale.Status = Common.SaleStatus.Completed;
                    sale.HoldReference = null;
                    sale.RequestId = dto.RequestId ?? sale.RequestId;
                    sale.RegisterSessionId ??= await _periods.GetOpenShiftIdAsync(sale.ShopId);
                }

                var productDemands = dto.Items
                    .GroupBy(i => i.ProductId)
                    .Select(g => new { ProductId = g.Key, TotalQuantity = g.Sum(x => Packs.Pieces(x.Quantity, sizes.PiecesPer(x.ProductId, x.PackId))) })
                    .ToList();

                foreach (var demand in productDemands)
                {
                    var currentStock = await _stockService.GetProductStockAsync(demand.ProductId);

                    if (demand.TotalQuantity > currentStock)
                    {
                        var productName = await _db.Products.Where(p => p.Id == demand.ProductId).Select(p => p.Name).FirstOrDefaultAsync();
                        throw new InvalidOperationException($"Insufficient stock for '{productName}'. Available: {currentStock:0.###}, Requested: {demand.TotalQuantity:0.###}");
                    }
                }

                // Allocate batches (FEFO) once per product, using total demand.
                var slotsByProduct = await AllocateBatchesAsync(
                    productDemands.Select(d => (d.ProductId, d.TotalQuantity)));

                sale.GrandTotal = grandTotal;
                sale.PaidAmount = paidAmount;
                sale.DueAmount = Math.Max(0, grandTotal - paidAmount);
                sale.ChangeAmount = paidAmount > grandTotal ? paidAmount - grandTotal : 0;
                sale.PaymentMethodId = primaryPmId;

                foreach (var item in dto.Items)
                {
                    var pieces = sizes.PiecesPer(item.ProductId, item.PackId);
                    var allocations = TakeAllocations(slotsByProduct[item.ProductId], Packs.Pieces(item.Quantity, pieces));
                    foreach (var detail in BuildDetails(item, allocations, pieces))
                        sale.SaleDetails.Add(detail);
                }
                await SetUnitCostsAsync(sale.SaleDetails, wasHeld ? null : savedLines);

                foreach (var p in payments)
                    sale.SalePayments.Add(p);

                // Sync customer credit record
                var existingCredit = await _db.CustomerCredits
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(c => c.SaleId == sale.Id && c.Type == CustomerCreditType.Credit && c.IsActive);

                if (sale.CustomerId.HasValue && sale.DueAmount > 0)
                {
                    if (existingCredit != null)
                    {
                        existingCredit.CustomerId = sale.CustomerId.Value;
                        existingCredit.Amount = sale.DueAmount;
                        existingCredit.TransactionDate = sale.SaleDate;
                    }
                    else
                    {
                        var creditNo = await CustomerAccount.NextNumberAsync(_db, sale.ShopId, CustomerCreditType.Credit);
                        _db.CustomerCredits.Add(new CustomerCredit
                        {
                            CreditNo = creditNo,
                            CustomerId = sale.CustomerId.Value,
                            SaleId = sale.Id,
                            TransactionDate = sale.SaleDate,
                            Type = CustomerCreditType.Credit,
                            Amount = sale.DueAmount,
                            Remarks = $"Credit on Sale #{sale.InvoiceNo}",
                            TenantId = _currentUser.TenantId,
                            ShopId = sale.ShopId
                        });
                    }
                }
                else if (existingCredit != null)
                {
                    _db.CustomerCredits.Remove(existingCredit);
                }

                await _db.SaveChangesAsync();

                ApplyStockTransactions(sale);

                await _db.SaveChangesAsync();
                await transaction.CommitAsync();

                return await GetByIdAsync(sale.Id) ?? throw new InvalidOperationException("Sale updated but failed to reload.");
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
            try
            {
                var sale = await LockAndLoadAsync(id);
                if (sale.Status == Common.SaleStatus.Completed)
                {
                    if (!_currentUser.HasPermission("Sales.Delete"))
                        throw new UnauthorizedAccessException("You are not allowed to delete a completed bill.");
                    await EnsureCanChangeAsync(sale);

                    var stockRows = await _db.StockTransactions
                        .Where(s => s.ReferenceType == "Sale" && s.ReferenceId == id)
                        .ToListAsync();

                    // Remove associated customer credit rows
                    var creditRows = await _db.CustomerCredits
                        .Where(c => c.SaleId == id)
                        .ToListAsync();
                    _db.CustomerCredits.RemoveRange(creditRows);
                    _db.StockTransactions.RemoveRange(stockRows);
                }

                _db.SalePayments.RemoveRange(sale.SalePayments);
                _db.SaleDetails.RemoveRange(sale.SaleDetails);
                _db.Sales.Remove(sale);

                await _db.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        /// <summary>Takes the shop lock first, so the sale is read after any other change to it is finished.</summary>
        private async Task<Sale> LockAndLoadAsync(int id)
        {
            var shopId = await _db.Sales.Where(s => s.Id == id).Select(s => (int?)s.ShopId).FirstOrDefaultAsync()
                ?? throw new KeyNotFoundException($"Sale {id} not found.");
            await _shopLock.AcquireAsync(shopId);

            return await _db.Sales
                .Include(s => s.SaleDetails)
                .Include(s => s.SalePayments)
                .FirstOrDefaultAsync(s => s.Id == id)
                ?? throw new KeyNotFoundException($"Sale {id} not found.");
        }

        private async Task<SaleDto?> FindByRequestIdAsync(int shopId, Guid? requestId, decimal grandTotal)
        {
            if (requestId is null) return null;

            var saved = await _db.Sales.IgnoreQueryFilters()
                .Where(s => s.ShopId == shopId && s.RequestId == requestId)
                .Select(s => new { s.Id, s.InvoiceNo, s.GrandTotal, s.IsActive })
                .FirstOrDefaultAsync();
            if (saved is null) return null;

            if (!saved.IsActive || saved.GrandTotal != grandTotal)
                throw new InvalidOperationException(
                    $"This bill was already saved as {saved.InvoiceNo} ({saved.GrandTotal:0.00}). Check it in the sales list, then clear the cart.");

            return await GetByIdAsync(saved.Id);
        }

        /// <summary>A completed sale can only change while nothing that was saved later depends on it.</summary>
        private async Task EnsureCanChangeAsync(Sale sale)
        {
            if (await _db.SaleReturns.AnyAsync(r => r.SaleId == sale.Id))
                throw new InvalidOperationException("This sale has returns recorded against it. Delete the return(s) first.");

            if (await _db.CustomerCredits.AnyAsync(c => c.SaleId == sale.Id && c.Type == CustomerCreditType.Payment))
                throw new InvalidOperationException("The customer already paid towards this sale. Delete the payment(s) first.");

            await _periods.EnsureCanChangeAsync(sale.ShopId, sale.SaleDate, sale.RegisterSessionId);
        }

        /// <summary>
        /// Refuses a price or discount the user may not give. What a user with the right gives anyway goes to the
        /// activity log: the returned entries, saved with the bill.
        /// </summary>
        private async Task<List<ActivityLog>> EnsurePriceAndDiscountAllowedAsync(
            CreateSaleDto dto, decimal subTotal, decimal headerDiscount, List<SaleDetail>? savedLines, PackSizes sizes)
        {
            var notes = new List<ActivityLog>();
            var canChangePrice = _currentUser.HasPermission(ChangePricePermission);
            var ids = dto.Items.Select(i => i.ProductId).Distinct().ToList();
            var products = await _db.Products.Where(p => ids.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => new { p.Name, p.SalePrice });

            string NameOf(CreateSaleDetailDto item)
            {
                var pack = sizes.Pack(item.PackId);
                var name = products.TryGetValue(item.ProductId, out var p) ? p.Name : $"Product {item.ProductId}";
                return pack != null ? $"{name} ({pack.Name})" : name;
            }

            foreach (var item in dto.Items)
            {
                if (!products.TryGetValue(item.ProductId, out var product))
                    throw new InvalidOperationException($"Product {item.ProductId} not found.");

                // A pack has its own price, otherwise the price of its pieces.
                var pack = sizes.Pack(item.PackId);
                var price = pack?.SalePrice ?? Math.Round(product.SalePrice * sizes.PiecesPer(item.ProductId, item.PackId), 2);

                // A saved bill keeps its own price even if the product's price changed since.
                var allowed = item.SalePrice == price ||
                    savedLines?.Any(l => l.ProductId == item.ProductId && l.PackId == item.PackId && l.SalePrice == item.SalePrice) == true;
                if (allowed) continue;
                if (!canChangePrice)
                    throw new InvalidOperationException($"You are not allowed to change the price of '{NameOf(item)}' ({price:0.00}).");

                if (!dto.IsHeld)
                    notes.Add(Note(ActivityActions.SoldAtOtherPrice,
                        $"Sold '{NameOf(item)}' at {item.SalePrice:N2} instead of {price:N2}",
                        new { Product = NameOf(item), Price = price }, new { Product = NameOf(item), Price = item.SalePrice }));
            }

            var limit = await _db.CompanySettings.Select(c => c.MaxDiscountPercent).FirstOrDefaultAsync();
            if (limit is null) return notes;
            var canGiveMore = _currentUser.HasPermission(ExtraDiscountPermission);

            decimal gross = 0, lineDiscounts = 0;
            foreach (var item in dto.Items)
            {
                var amount = item.Quantity * item.SalePrice;
                var discount = ComputeDiscountAmount(item.DiscountType, item.DiscountValue, amount, item.Quantity);
                if (OverLimit(discount, amount, limit.Value, canGiveMore) && !dto.IsHeld)
                    notes.Add(DiscountNote($"'{NameOf(item)}'", discount, amount, limit.Value));
                gross += amount;
                lineDiscounts += discount;
            }
            if (OverLimit(lineDiscounts + headerDiscount, gross, limit.Value, canGiveMore) && !dto.IsHeld)
                notes.Add(DiscountNote("the bill", lineDiscounts + headerDiscount, gross, limit.Value));
            return notes;
        }

        /// <summary>True when the discount is above the limit and the user may give that; throws when they may not.</summary>
        private static bool OverLimit(decimal discount, decimal amount, decimal limitPercent, bool canGiveMore)
        {
            // One paisa of room for rounding.
            if (discount <= amount * limitPercent / 100m + 0.01m) return false;
            if (!canGiveMore) throw new InvalidOperationException($"You can give at most {limitPercent:0.##}% discount.");
            return true;
        }

        private static ActivityLog DiscountNote(string what, decimal discount, decimal amount, decimal limitPercent)
        {
            var percent = amount == 0 ? 0 : Math.Round(discount / amount * 100m, 2);
            return Note(ActivityActions.DiscountOverLimit,
                $"Discount of {discount:N2} ({percent:0.##}%) on {what} is above the {limitPercent:0.##}% limit",
                new { Limit = $"{limitPercent:0.##}%" }, new { Discount = discount, Percent = $"{percent:0.##}%", On = what.Trim('\'') });
        }

        private static ActivityLog Note(string action, string summary, object before, object after) => new()
        {
            Action = action,
            Summary = summary,
            Before = System.Text.Json.JsonSerializer.Serialize(before),
            After = System.Text.Json.JsonSerializer.Serialize(after)
        };

        /// <summary>The notes are about this bill: they get its id and number when it is saved.</summary>
        private void AddNotes(List<ActivityLog> notes, Sale sale)
        {
            foreach (var note in notes)
            {
                note.Source = sale;
                _db.ActivityLogs.Add(note);
            }
        }

        private async Task EnsureCustomerCanOweAsync(CreateSaleDto dto, decimal due, Sale? savedSale)
        {
            if (!dto.CustomerId.HasValue) return;

            var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == dto.CustomerId.Value)
                ?? throw new InvalidOperationException("The selected customer does not exist.");

            if (dto.IsHeld || due <= 0 || customer.CreditLimit <= 0) return; // 0 = no limit
            if (savedSale?.CustomerId == customer.Id && due <= savedSale.DueAmount) return;

            var balance = await CustomerAccount.GetBalanceInAllShopsAsync(_db, customer, exceptCreditOfSaleId: savedSale?.Id);
            if (balance + due > customer.CreditLimit)
                throw new InvalidOperationException(
                    $"Credit limit exceeded for '{customer.Name}'. Limit: {customer.CreditLimit:0.00}, already owes: {balance:0.00}, this bill: {due:0.00}.");
        }

        // An edited sale keeps the cost it was sold at; only products that are new on the bill get today's cost.
        private async Task SetUnitCostsAsync(ICollection<SaleDetail> details, List<SaleDetail>? savedLines)
        {
            var costs = await _costs.GetUnitCostsAsync(details.Select(d => (d.ProductId, d.BatchId)));
            foreach (var d in details)
                d.UnitCost = savedLines?.FirstOrDefault(l => l.ProductId == d.ProductId && l.BatchId == d.BatchId)?.UnitCost
                    ?? costs[(d.ProductId, d.BatchId)];
        }

        private static bool IsCreditMethodName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            var n = name.Trim().ToLowerInvariant();
            return n == "credit" || n == "cradit";
        }

        private async Task<(List<SalePayment> payments, decimal paidAmount, int? primaryPaymentMethodId)> ResolvePaymentsAsync(CreateSaleDto dto)
        {
            if (dto.IsHeld)
                return (new List<SalePayment>(), 0m, null);

            var pmIds = new HashSet<int>();
            if (dto.PaymentMethodId.HasValue && dto.PaymentMethodId.Value > 0)
                pmIds.Add(dto.PaymentMethodId.Value);
            if (dto.Payments != null)
            {
                foreach (var p in dto.Payments.Where(x => x.PaymentMethodId > 0))
                    pmIds.Add(p.PaymentMethodId);
            }

            var pmNames = pmIds.Count > 0
                ? await _db.PaymentMethods
                    .Where(m => pmIds.Contains(m.Id))
                    .ToDictionaryAsync(m => m.Id, m => m.Name)
                : new Dictionary<int, string>();

            if (pmIds.Any(id => !pmNames.ContainsKey(id)))
                throw new InvalidOperationException("The selected payment method does not exist.");

            bool IsCreditId(int id) => pmNames.TryGetValue(id, out var name) && IsCreditMethodName(name);

            var payments = new List<SalePayment>();
            if (dto.Payments != null && dto.Payments.Any(p => p.Amount > 0))
            {
                var usedCredit = false;
                foreach (var p in dto.Payments.Where(p => p.Amount > 0))
                {
                    if (p.PaymentMethodId <= 0)
                        throw new InvalidOperationException("Each split payment must have a valid payment method.");

                    if (IsCreditId(p.PaymentMethodId))
                    {
                        usedCredit = true;
                        continue; // Credit portion stays as DueAmount -> recorded in CustomerCredits
                    }

                    payments.Add(new SalePayment
                    {
                        PaymentMethodId = p.PaymentMethodId,
                        Amount = Round(p.Amount),
                        ReferenceNo = string.IsNullOrWhiteSpace(p.ReferenceNo) ? null : p.ReferenceNo.Trim()
                    });
                }

                if (usedCredit && !dto.CustomerId.HasValue)
                    throw new InvalidOperationException("Please select a customer when using the Credit payment method.");

                var totalPaid = payments.Sum(p => p.Amount);
                var primaryId = payments.Count > 0
                    ? payments[0].PaymentMethodId
                    : (dto.PaymentMethodId ?? dto.Payments.First(p => p.Amount > 0).PaymentMethodId);

                return (payments, totalPaid, primaryId);
            }

            if (dto.PaymentMethodId.HasValue && IsCreditId(dto.PaymentMethodId.Value))
            {
                if (!dto.CustomerId.HasValue)
                    throw new InvalidOperationException("Please select a customer when using the Credit payment method.");

                // Entire bill is on credit -> PaidAmount = 0 so DueAmount = GrandTotal -> CustomerCredit is created
                return (payments, 0m, dto.PaymentMethodId.Value);
            }

            if (dto.PaidAmount > 0)
            {
                if (!dto.PaymentMethodId.HasValue || dto.PaymentMethodId.Value <= 0)
                    throw new InvalidOperationException("Please select a payment method.");

                payments.Add(new SalePayment
                {
                    PaymentMethodId = dto.PaymentMethodId.Value,
                    Amount = Round(dto.PaidAmount)
                });
                return (payments, Round(dto.PaidAmount), dto.PaymentMethodId.Value);
            }

            return (payments, 0m, dto.PaymentMethodId);
        }

        private static SaleDetail BuildHeldDetail(CreateSaleDetailDto item, decimal pieces)
        {
            var baseAmount = item.Quantity * item.SalePrice;
            var discount = ComputeDiscountAmount(item.DiscountType, item.DiscountValue, baseAmount, item.Quantity);
            return new SaleDetail
            {
                ProductId = item.ProductId,
                BatchId = null,
                Quantity = item.Quantity,
                PackId = item.PackId,
                PiecesPerPack = pieces,
                SalePrice = item.SalePrice,
                DiscountType = item.DiscountType,
                DiscountValue = item.DiscountValue,
                Discount = discount,
                Tax = item.Tax,
                Total = LineTotal(baseAmount, discount, item.Tax)
            };
        }

        private async Task<string> GenerateNextHoldNoAsync(int shopId)
        {
            return await DocumentNumbers.NextAsync(_db, shopId, "HeldSale", "HLD",
                _db.Sales.IgnoreQueryFilters().Where(x => x.ShopId == shopId).Select(x => x.InvoiceNo));
        }

        private void ApplyStockTransactions(Sale sale)
        {
            foreach (var d in sale.SaleDetails)
            {
                _db.StockTransactions.Add(new StockTransaction
                {
                    ProductId = d.ProductId,
                    BatchId = d.BatchId,
                    TransactionType = StockTransactionType.SALE,
                    QuantityIn = 0,
                    QuantityOut = d.Pieces(),
                    ReferenceType = "Sale",
                    ReferenceId = sale.Id,
                    TransactionDate = sale.SaleDate,
                    Remarks = $"Sale against invoice No.: {sale.InvoiceNo}"
                });
            }
        }

        private static (decimal subTotal, decimal grandTotal) CalculateTotals(
            List<CreateSaleDetailDto> items,
            DiscountType headerDiscountType,
            decimal headerDiscountValue,
            decimal headerTax,
            out decimal headerDiscountAmount)
        {
            decimal subTotal = 0;

            foreach (var item in items)
            {
                var baseAmount = item.Quantity * item.SalePrice;
                var itemDiscount = ComputeDiscountAmount(item.DiscountType, item.DiscountValue, baseAmount, item.Quantity);
                subTotal += LineTotal(baseAmount, itemDiscount, item.Tax);
            }

            headerDiscountAmount = ComputeDiscountAmount(headerDiscountType, headerDiscountValue, subTotal, items.Sum(i => i.Quantity));
            var grandTotal = Round(Math.Max(0, subTotal - headerDiscountAmount + headerTax));

            return (subTotal, grandTotal);
        }

        private static decimal ComputeDiscountAmount(DiscountType type, decimal discountValue, decimal baseAmount, decimal quantity)
        {
            return type switch
            {
                DiscountType.Percentage => Round(baseAmount * (discountValue / 100m)),
                DiscountType.PerPiece => Round(discountValue * quantity),
                DiscountType.Flat => discountValue,
                _ => discountValue
            };
        }

        // Same rounding as the till screen, so both always show the same total.
        private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

        private static decimal LineTotal(decimal baseAmount, decimal discount, decimal tax) =>
            Round(Math.Max(0, baseAmount - discount + tax));

        private static void ValidateAmounts(CreateSaleDto dto)
        {
            ValidateItems(dto.Items);

            if (dto.DiscountValue < 0) throw new InvalidOperationException("Discount cannot be negative.");
            if (dto.Tax < 0) throw new InvalidOperationException("Tax cannot be negative.");
            if (dto.PaidAmount < 0 || dto.Payments?.Any(p => p.Amount < 0) == true)
                throw new InvalidOperationException("The paid amount cannot be negative.");

            var (subTotal, _) = CalculateTotals(dto.Items, dto.DiscountType, dto.DiscountValue, dto.Tax, out var discount);
            if (discount > subTotal)
                throw new InvalidOperationException("The discount cannot be larger than the bill.");
        }

        private static void ValidateItems(List<CreateSaleDetailDto> items)
        {
            if (items is null || items.Count == 0)
                throw new InvalidOperationException("A sale must have at least one item.");

            foreach (var item in items)
            {
                if (item.Quantity <= 0)
                    throw new InvalidOperationException("Item quantity must be greater than zero.");
                if (item.SalePrice < 0)
                    throw new InvalidOperationException("Item sale price cannot be negative.");
                if (item.DiscountValue < 0)
                    throw new InvalidOperationException("Item discount cannot be negative.");
                if (item.Tax < 0)
                    throw new InvalidOperationException("Item tax cannot be negative.");

                var amount = Round(item.Quantity * item.SalePrice);
                if (ComputeDiscountAmount(item.DiscountType, item.DiscountValue, amount, item.Quantity) > amount)
                    throw new InvalidOperationException("An item's discount cannot be larger than its price.");
            }
        }

        private async Task<string> GenerateNextInvoiceNoAsync(int shopId)
        {
            var shop = await _db.Shops.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.Id == shopId)
                ?? throw new InvalidOperationException("Shop not found.");

            var prefix = string.IsNullOrWhiteSpace(shop.InvoicePrefix) ? "SAL" : shop.InvoicePrefix;
            return await DocumentNumbers.NextAsync(_db, shopId, "Sale", prefix,
                _db.Sales.IgnoreQueryFilters().Where(x => x.ShopId == shopId).Select(x => x.InvoiceNo));
        }

        // Allocate once per PRODUCT (total demand), not per line.
        private async Task<Dictionary<int, List<AllocationSlot>>> AllocateBatchesAsync(
            IEnumerable<(int ProductId, decimal TotalQuantity)> demands)
        {
            var list = demands.ToList();
            var ids = list.Select(d => d.ProductId).ToList();
            var products = await _db.Products.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);

            var result = new Dictionary<int, List<AllocationSlot>>();
            foreach (var d in list)
            {
                if (!products.TryGetValue(d.ProductId, out var product))
                    throw new InvalidOperationException($"Product {d.ProductId} not found.");

                var allocations = await _batchService.AllocateFefoAsync(product, d.TotalQuantity);
                result[d.ProductId] = allocations
                    .Select(a => new AllocationSlot { BatchId = a.BatchId, Remaining = a.Quantity })
                    .ToList();
            }
            return result;
        }

        private static List<BatchAllocation> TakeAllocations(List<AllocationSlot> slots, decimal quantity)
        {
            var result = new List<BatchAllocation>();
            foreach (var s in slots)
            {
                if (quantity <= 0) break;
                if (s.Remaining <= 0) continue;

                var take = Math.Min(s.Remaining, quantity);
                s.Remaining -= take;
                quantity -= take;
                result.Add(new BatchAllocation(s.BatchId, take));
            }
            return result;
        }

        /// <param name="allocations">Pieces per batch.</param>
        /// <param name="pieces">Pieces in one unit of the line.</param>
        private static List<SaleDetail> BuildDetails(CreateSaleDetailDto item, List<BatchAllocation> allocations, decimal pieces)
        {
            var details = new List<SaleDetail>();
            var taxLeft = item.Tax;
            var flatLeft = item.DiscountValue;

            // The last batch gets what is left, so the parts always add up to the line the cashier saw.
            var lineAmount = item.Quantity * item.SalePrice;
            var discountLeft = ComputeDiscountAmount(item.DiscountType, item.DiscountValue, lineAmount, item.Quantity);
            var totalLeft = LineTotal(lineAmount, discountLeft, item.Tax);

            // A pack from more batches stays a pack when every part is whole packs; otherwise its parts are written in pieces.
            var wholePacks = pieces == 1 || allocations.All(a => a.Quantity % pieces == 0);

            for (var i = 0; i < allocations.Count; i++)
            {
                var a = allocations[i];
                var last = i == allocations.Count - 1;
                var units = a.Quantity / pieces; // in the unit of the line
                var ratio = units / item.Quantity;

                var tax = last ? taxLeft : Math.Round(item.Tax * ratio, 2);
                taxLeft -= tax;

                var discountValue = item.DiscountValue;
                if (item.DiscountType == DiscountType.Flat)
                {
                    discountValue = last ? flatLeft : Math.Round(item.DiscountValue * ratio, 2);
                    flatLeft -= discountValue;
                }

                var baseAmount = units * item.SalePrice;
                var discount = last ? discountLeft : ComputeDiscountAmount(item.DiscountType, discountValue, baseAmount, units);
                discountLeft -= discount;
                var total = last ? totalLeft : LineTotal(baseAmount, discount, tax);
                totalLeft -= total;

                details.Add(new SaleDetail
                {
                    ProductId = item.ProductId,
                    BatchId = a.BatchId,
                    Quantity = wholePacks ? units : a.Quantity,
                    PackId = wholePacks ? item.PackId : null,
                    PiecesPerPack = wholePacks ? pieces : 1,
                    SalePrice = wholePacks ? item.SalePrice : Math.Round(item.SalePrice / pieces, 2, MidpointRounding.AwayFromZero),
                    DiscountType = item.DiscountType,
                    DiscountValue = discountValue,
                    Discount = discount,
                    Tax = tax,
                    Total = total
                });
            }
            return details;
        }

        private sealed class AllocationSlot
        {
            public int? BatchId { get; init; }
            public decimal Remaining { get; set; }
        }
    }
}
