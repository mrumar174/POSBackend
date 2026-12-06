using Microsoft.EntityFrameworkCore;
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
        private readonly ApplicationDbContext _db;
        private readonly ICurrentUserService _currentUser;
        private readonly IStockService _stockService;
        private readonly IBatchService _batchService;

        public SaleService(
            ApplicationDbContext db, 
            ICurrentUserService currentUser, 
            IStockService stockService,
            IBatchService batchService
            )
        {
            _db = db;
            _currentUser = currentUser;
            _stockService = stockService;
            _batchService = batchService;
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

        public async Task<List<SaleDto>> GetAllAsync()
            => await ProjectToDto(_db.Sales.Where(s => s.Status == Common.SaleStatus.Completed))
                .OrderByDescending(s => s.SaleDate)
                .ThenByDescending(s => s.Id)
                .ToListAsync();

        public async Task<List<SaleDto>> GetHeldAsync()
            => await ProjectToDto(_db.Sales.Where(s => s.Status == Common.SaleStatus.Held))
                .OrderByDescending(s => s.SaleDate)
                .ThenByDescending(s => s.Id)
                .ToListAsync();

        public async Task<SaleDto?> GetByIdAsync(int id)
            => await ProjectToDto(_db.Sales.Where(s => s.Id == id)).FirstOrDefaultAsync();

        public async Task<SaleDto> CreateAsync(CreateSaleDto dto)
        {
            ValidateItems(dto.Items);

            var shopId = _currentUser.ShopId ?? throw new InvalidOperationException("No shop selected.");
            var invoiceNo = dto.IsHeld
                ? await GenerateNextHoldNoAsync(shopId)
                : await GenerateNextInvoiceNoAsync(shopId);

            var (subTotal, grandTotal) = CalculateTotals(dto.Items, dto.DiscountType, dto.DiscountValue, dto.Tax, out var headerDiscount);
            var (payments, paidAmount, primaryPmId) = await ResolvePaymentsAsync(dto);

            using var transaction = await _db.Database.BeginTransactionAsync();
            try
            {
                var sale = new Sale
                {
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
                    RegisterSessionId = dto.IsHeld ? null : await GetOpenRegisterSessionIdAsync(shopId),
                    Status = dto.IsHeld ? Common.SaleStatus.Held : Common.SaleStatus.Completed,
                    HoldReference = dto.IsHeld ? dto.HoldReference : null,
                    Remarks = dto.Remarks
                };

                if (dto.IsHeld)
                {
                    // Held/parked carts do not reserve/deduct stock or create credit/payment rows.
                    foreach (var item in dto.Items)
                        sale.SaleDetails.Add(BuildHeldDetail(item));

                    _db.Sales.Add(sale);
                    await _db.SaveChangesAsync();
                    await transaction.CommitAsync();

                    return await GetByIdAsync(sale.Id) ?? throw new InvalidOperationException("Held sale created but failed to reload.");
                }

                var productDemands = dto.Items
                    .GroupBy(i => i.ProductId)
                    .Select(g => new { ProductId = g.Key, TotalQuantity = g.Sum(x => x.Quantity) })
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
                    var allocations = TakeAllocations(slotsByProduct[item.ProductId], item.Quantity);
                    foreach (var detail in BuildDetails(item, allocations))
                        sale.SaleDetails.Add(detail);
                }

                foreach (var p in payments)
                    sale.SalePayments.Add(p);

                _db.Sales.Add(sale);
                await _db.SaveChangesAsync();

                ApplyStockTransactions(sale);

                // If customer is selected and there is a due/credit amount, record customer credit
                if (sale.CustomerId.HasValue && sale.DueAmount > 0)
                {
                    var creditNo = await GenerateNextCreditNoAsync(shopId);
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
            var sale = await _db.Sales
                .Include(s => s.SaleDetails)
                .Include(s => s.SalePayments)
                .FirstOrDefaultAsync(s => s.Id == id)
                ?? throw new KeyNotFoundException($"Sale {id} not found.");

            var hasReturns = await _db.SaleReturns.AnyAsync(r => r.SaleId == id);
            if (hasReturns)
                throw new InvalidOperationException("Cannot edit a sale that has returns recorded against it.");

            ValidateItems(dto.Items);

            var wasHeld = sale.Status == Common.SaleStatus.Held;
            var willBeHeld = dto.IsHeld;

            if (!wasHeld && willBeHeld)
                throw new InvalidOperationException("A completed sale cannot be converted back into a held sale.");

            var (subTotal, grandTotal) = CalculateTotals(dto.Items, dto.DiscountType, dto.DiscountValue, dto.Tax, out var headerDiscount);
            var (payments, paidAmount, primaryPmId) = await ResolvePaymentsAsync(dto);

            using var transaction = await _db.Database.BeginTransactionAsync();
            try
            {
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
                        sale.SaleDetails.Add(BuildHeldDetail(item));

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
                    sale.RegisterSessionId ??= await GetOpenRegisterSessionIdAsync(sale.ShopId);
                }

                var productDemands = dto.Items
                    .GroupBy(i => i.ProductId)
                    .Select(g => new { ProductId = g.Key, TotalQuantity = g.Sum(x => x.Quantity) })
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
                    var allocations = TakeAllocations(slotsByProduct[item.ProductId], item.Quantity);
                    foreach (var detail in BuildDetails(item, allocations))
                        sale.SaleDetails.Add(detail);
                }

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
                        var creditNo = await GenerateNextCreditNoAsync(sale.ShopId);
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
            var sale = await _db.Sales
                .Include(s => s.SaleDetails)
                .Include(s => s.SalePayments)
                .FirstOrDefaultAsync(s => s.Id == id)
                ?? throw new KeyNotFoundException($"Sale {id} not found.");

            var hasReturns = await _db.SaleReturns.AnyAsync(r => r.SaleId == id);
            if (hasReturns)
                throw new InvalidOperationException("Cannot delete a sale that has returns recorded against it. Delete the return(s) first.");

            using var transaction = await _db.Database.BeginTransactionAsync();
            try
            {
                if (sale.Status == Common.SaleStatus.Completed)
                {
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
                        Amount = p.Amount,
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
                    Amount = dto.PaidAmount
                });
                return (payments, dto.PaidAmount, dto.PaymentMethodId.Value);
            }

            return (payments, 0m, dto.PaymentMethodId);
        }

        private static SaleDetail BuildHeldDetail(CreateSaleDetailDto item)
        {
            var baseAmount = item.Quantity * item.SalePrice;
            var discount = ComputeDiscountAmount(item.DiscountType, item.DiscountValue, baseAmount, item.Quantity);
            return new SaleDetail
            {
                ProductId = item.ProductId,
                BatchId = null,
                Quantity = item.Quantity,
                SalePrice = item.SalePrice,
                DiscountType = item.DiscountType,
                DiscountValue = item.DiscountValue,
                Discount = discount,
                Tax = item.Tax,
                Total = Math.Max(0, baseAmount - discount + item.Tax)
            };
        }

        private async Task<int?> GetOpenRegisterSessionIdAsync(int shopId)
        {
            var userId = _currentUser.UserId;
            var q = _db.RegisterSessions
                .Where(s => s.ShopId == shopId && s.Status == Common.RegisterSessionStatus.Open);

            if (userId.HasValue)
            {
                var own = await q.Where(s => s.UserId == userId.Value)
                    .OrderByDescending(s => s.OpenedAt)
                    .Select(s => (int?)s.Id)
                    .FirstOrDefaultAsync();
                if (own.HasValue) return own;
            }

            return await q.OrderByDescending(s => s.OpenedAt)
                .Select(s => (int?)s.Id)
                .FirstOrDefaultAsync();
        }

        private async Task<string> GenerateNextHoldNoAsync(int shopId)
        {
            var latest = await _db.Sales
                .IgnoreQueryFilters()
                .Where(s => s.ShopId == shopId && s.InvoiceNo.StartsWith("HLD-"))
                .OrderByDescending(s => s.Id)
                .Select(s => s.InvoiceNo)
                .FirstOrDefaultAsync();

            var nextNum = 1;
            if (latest != null && latest.Length > 4 && int.TryParse(latest.Substring(4), out var num))
                nextNum = num + 1;

            return $"HLD-{nextNum:D5}";
        }

        private async Task<string> GenerateNextCreditNoAsync(int shopId)
        {
            var latest = await _db.CustomerCredits
                .IgnoreQueryFilters()
                .Where(c => c.ShopId == shopId && c.CreditNo.StartsWith("CCR"))
                .OrderByDescending(c => c.Id)
                .Select(c => c.CreditNo)
                .FirstOrDefaultAsync();

            var nextNum = 1;
            if (latest != null && latest.Length > 4)
            {
                var suffix = latest.Substring(4);
                if (int.TryParse(suffix, out var num))
                    nextNum = num + 1;
            }

            return $"CCR-{nextNum:D5}";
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
                    QuantityOut = d.Quantity,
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
                subTotal += Math.Max(0, baseAmount - itemDiscount + item.Tax);
            }

            headerDiscountAmount = ComputeDiscountAmount(headerDiscountType, headerDiscountValue, subTotal, items.Sum(i => i.Quantity));
            var grandTotal = Math.Max(0, subTotal - headerDiscountAmount + headerTax);

            return (subTotal, grandTotal);
        }

        private static decimal ComputeDiscountAmount(DiscountType type, decimal discountValue, decimal baseAmount, decimal quantity)
        {
            return type switch
            {
                DiscountType.Percentage => Math.Round(baseAmount * (discountValue / 100m), 2),
                DiscountType.PerPiece => Math.Round(discountValue * quantity, 2),
                DiscountType.Flat => discountValue,
                _ => discountValue
            };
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
                if (item.DiscountType == DiscountType.Percentage && item.DiscountValue > 100)
                    throw new InvalidOperationException("Percentage discount cannot exceed 100.");
            }
        }

        private async Task<string> GenerateNextInvoiceNoAsync(int shopId)
        {
            var shop = await _db.Shops.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.Id == shopId)
                ?? throw new InvalidOperationException("Shop not found.");

            var prefix = string.IsNullOrWhiteSpace(shop.InvoicePrefix) ? "SAL" : shop.InvoicePrefix;

            var invoiceNos = await _db.Sales
                .IgnoreQueryFilters()
                .Where(s => s.ShopId == shopId)
                .Select(s => s.InvoiceNo)
                .ToListAsync();

            var maxNumber = 0;
            var searchPrefix = prefix + "-";
            foreach (var invoiceNo in invoiceNos)
            {
                if (invoiceNo.StartsWith(searchPrefix) &&
                    int.TryParse(invoiceNo.AsSpan(searchPrefix.Length), out var num) && num > maxNumber)
                    maxNumber = num;
            }

            return $"{prefix}-{(maxNumber + 1):D5}";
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

        private static List<SaleDetail> BuildDetails(CreateSaleDetailDto item, List<BatchAllocation> allocations)
        {
            var details = new List<SaleDetail>();
            var taxLeft = item.Tax;
            var flatLeft = item.DiscountValue;

            for (var i = 0; i < allocations.Count; i++)
            {
                var a = allocations[i];
                var last = i == allocations.Count - 1;
                var ratio = a.Quantity / item.Quantity;

                var tax = last ? taxLeft : Math.Round(item.Tax * ratio, 2);
                taxLeft -= tax;

                var discountValue = item.DiscountValue;
                if (item.DiscountType == DiscountType.Flat)
                {
                    discountValue = last ? flatLeft : Math.Round(item.DiscountValue * ratio, 2);
                    flatLeft -= discountValue;
                }

                var baseAmount = a.Quantity * item.SalePrice;
                var discount = ComputeDiscountAmount(item.DiscountType, discountValue, baseAmount, a.Quantity);

                details.Add(new SaleDetail
                {
                    ProductId = item.ProductId,
                    BatchId = a.BatchId,
                    Quantity = a.Quantity,
                    SalePrice = item.SalePrice,
                    DiscountType = item.DiscountType,
                    DiscountValue = discountValue,
                    Discount = discount,
                    Tax = tax,
                    Total = Math.Max(0, baseAmount - discount + tax)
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
