using Microsoft.EntityFrameworkCore;
using POS.DTOs.Common;
using POS.DTOs.Customers;
using POS.Entities.Common;
using POS.Entities.Customers;
using POS.Entities.Data;
using POS.Entities.Finance;
using POS.Entities.IServices;
using POS.Entities.IServices.Customers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace POS.Entities.Services.Customers
{
    public class CustomerCreditService : ICustomerCreditService
    {
        private readonly ApplicationDbContext _db;
        private readonly ICurrentUserService _currentUser;

        public CustomerCreditService(ApplicationDbContext db, ICurrentUserService currentUser)
        {
            _db = db;
            _currentUser = currentUser;
        }

        private IQueryable<CustomerCreditDto> ProjectToDto() =>
            _db.CustomerCredits
                .Include(c => c.Customer)
                .Include(c => c.PaymentMethod)
                .Include(c => c.Sale)
                .Select(c => new CustomerCreditDto
                {
                    Id = c.Id,
                    CreditNo = c.CreditNo,
                    CustomerId = c.CustomerId,
                    CustomerName = c.Customer.Name,
                    CustomerPhone = c.Customer.Phone,
                    SaleId = c.SaleId,
                    InvoiceNo = c.Sale != null ? c.Sale.InvoiceNo : null,
                    TransactionDate = c.TransactionDate,
                    Type = c.Type.ToString(),
                    Amount = c.Amount,
                    PaymentMethodId = c.PaymentMethodId,
                    PaymentMethodName = c.PaymentMethod != null ? c.PaymentMethod.Name : null,
                    ReferenceNo = c.ReferenceNo,
                    Remarks = c.Remarks
                });

        public async Task<PagedResultDto<CustomerCreditDto>> SearchAsync(CustomerCreditQueryDto query)
        {
            var q = ProjectToDto();

            if (query.CustomerId.HasValue)
                q = q.Where(c => c.CustomerId == query.CustomerId.Value);

            if (query.Type.HasValue)
            {
                var typeStr = query.Type.Value.ToString();
                q = q.Where(c => c.Type == typeStr);
            }

            if (!string.IsNullOrWhiteSpace(query.CreditNo))
                q = q.Where(c => c.CreditNo.ToLower().Contains(query.CreditNo.ToLower()));

            if (query.FromDate.HasValue)
                q = q.Where(c => c.TransactionDate >= query.FromDate.Value.Date);

            if (query.ToDate.HasValue)
                q = q.Where(c => c.TransactionDate < query.ToDate.Value.Date.AddDays(1));

            q = q.OrderByDescending(c => c.TransactionDate).ThenByDescending(c => c.Id);

            var totalCount = await q.CountAsync();
            var page = Math.Max(query.Page, 1);
            var pageSize = Math.Clamp(query.PageSize, 1, 100);

            var items = await q.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();

            return new PagedResultDto<CustomerCreditDto>
            {
                Items = items,
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize
            };
        }

        public async Task<CustomerCreditDto?> GetByIdAsync(int id)
            => await ProjectToDto().FirstOrDefaultAsync(c => c.Id == id);

        public async Task<List<CustomerUnpaidSaleDto>> GetUnpaidSalesAsync(int customerId)
        {
            return await _db.Sales
                .Where(s => s.CustomerId == customerId && s.Status == Common.SaleStatus.Completed && s.DueAmount > 0)
                .OrderByDescending(s => s.SaleDate)
                .Select(s => new CustomerUnpaidSaleDto
                {
                    Id = s.Id,
                    InvoiceNo = s.InvoiceNo,
                    SaleDate = s.SaleDate,
                    GrandTotal = s.GrandTotal,
                    PaidAmount = s.PaidAmount,
                    DueAmount = s.DueAmount
                })
                .ToListAsync();
        }

        public async Task<decimal> GetCustomerBalanceAsync(int customerId)
        {
            var customer = await _db.Customers
                .Include(c => c.Credits)
                .FirstOrDefaultAsync(c => c.Id == customerId);

            if (customer == null) return 0;

            var totalCredit = customer.Credits.Where(c => c.Type == CustomerCreditType.Credit).Sum(c => c.Amount);
            var totalPaid = customer.Credits.Where(c => c.Type == CustomerCreditType.Payment).Sum(c => c.Amount);

            return customer.OpeningBalance + totalCredit - totalPaid;
        }

        public async Task<CustomerCreditDto> CreateAsync(CreateCustomerCreditDto dto)
        {
            var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == dto.CustomerId)
                ?? throw new KeyNotFoundException($"Customer {dto.CustomerId} not found.");

            if (dto.Amount <= 0)
                throw new InvalidOperationException("Amount must be greater than zero.");

            var shopId = _currentUser.ShopId
                ?? throw new InvalidOperationException("No shop selected for the current session.");

            using var transaction = await _db.Database.BeginTransactionAsync();
            try
            {
                var creditNo = await GenerateNextCreditNoAsync(shopId, dto.Type);

                var credit = new CustomerCredit
                {
                    CreditNo = creditNo,
                    CustomerId = dto.CustomerId,
                    SaleId = dto.SaleId,
                    TransactionDate = dto.TransactionDate,
                    Type = dto.Type,
                    Amount = dto.Amount,
                    PaymentMethodId = dto.PaymentMethodId,
                    ReferenceNo = dto.ReferenceNo,
                    Remarks = dto.Remarks
                };

                _db.CustomerCredits.Add(credit);

                // If this is a payment against a specific sale, update the sale's paid/due amounts
                if (dto.Type == CustomerCreditType.Payment && dto.SaleId.HasValue)
                {
                    var sale = await _db.Sales.FirstOrDefaultAsync(s => s.Id == dto.SaleId.Value);
                    if (sale != null)
                    {
                        sale.PaidAmount += dto.Amount;
                        sale.DueAmount = Math.Max(0, sale.GrandTotal - sale.PaidAmount);
                        if (sale.PaidAmount > sale.GrandTotal)
                        {
                            sale.ChangeAmount = sale.PaidAmount - sale.GrandTotal;
                        }
                    }
                }

                // If payment method is cash, optionally record CashTransaction
                if (dto.Type == CustomerCreditType.Payment && dto.PaymentMethodId.HasValue)
                {
                    var pm = await _db.PaymentMethods.FirstOrDefaultAsync(p => p.Id == dto.PaymentMethodId.Value);
                    if (pm != null && pm.Name.ToLower().Contains("cash"))
                    {
                        var txnNo = $"CT-{DateTime.Now:yyyyMMddHHmmssfff}";
                        _db.CashTransactions.Add(new CashTransaction
                        {
                            TransactionNo = txnNo,
                            TransactionDate = dto.TransactionDate,
                            TransactionType = POS.Entities.Common.CashTransactionType.CASH_IN,
                            ReferenceId = credit.Id,
                            ReferenceNo = creditNo,
                            PaymentMethodId = dto.PaymentMethodId.Value,
                            AmountIn = dto.Amount,
                            AmountOut = 0,
                            Remarks = $"Customer payment from {customer.Name} ({creditNo})"
                        });
                    }
                }

                await _db.SaveChangesAsync();
                await transaction.CommitAsync();

                return await GetByIdAsync(credit.Id)
                    ?? throw new InvalidOperationException("Credit record created but could not be reloaded.");
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task DeleteAsync(int id)
        {
            var credit = await _db.CustomerCredits.FirstOrDefaultAsync(c => c.Id == id)
                ?? throw new KeyNotFoundException($"Customer credit record {id} not found.");

            using var transaction = await _db.Database.BeginTransactionAsync();
            try
            {
                // If it was a payment on a specific sale, reverse it
                if (credit.Type == CustomerCreditType.Payment && credit.SaleId.HasValue)
                {
                    var sale = await _db.Sales.FirstOrDefaultAsync(s => s.Id == credit.SaleId.Value);
                    if (sale != null)
                    {
                        sale.PaidAmount = Math.Max(0, sale.PaidAmount - credit.Amount);
                        sale.DueAmount = Math.Max(0, sale.GrandTotal - sale.PaidAmount);
                    }
                }

                // Remove linked cash transactions if any
                var cashTxns = await _db.CashTransactions
                    .Where(ct => ct.ReferenceNo == credit.CreditNo)
                    .ToListAsync();
                _db.CashTransactions.RemoveRange(cashTxns);

                _db.CustomerCredits.Remove(credit);
                await _db.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        private async Task<string> GenerateNextCreditNoAsync(int shopId, CustomerCreditType type)
        {
            var prefix = type == CustomerCreditType.Payment ? "CPY" : "CCR";
            var latest = await _db.CustomerCredits
                .IgnoreQueryFilters()
                .Where(c => c.ShopId == shopId && c.CreditNo.StartsWith(prefix))
                .OrderByDescending(c => c.Id)
                .Select(c => c.CreditNo)
                .FirstOrDefaultAsync();

            var nextNum = 1;
            if (latest != null && latest.Length > 4)
            {
                var suffix = latest.Substring(4); // e.g. "00001"
                if (int.TryParse(suffix, out var num))
                    nextNum = num + 1;
            }

            return $"{prefix}-{nextNum:D5}";
        }
    }
}
