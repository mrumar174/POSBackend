using AutoMapper;
using Microsoft.EntityFrameworkCore;
using POS.DTOs.Customers;
using POS.Entities.Common;
using POS.Entities.Customers;
using POS.Entities.Data;
using POS.Entities.IServices.Customers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace POS.Entities.Services.Customers
{
    public class CustomerService : ICustomerService
    {
        private readonly ApplicationDbContext _db;
        private readonly IMapper _mapper;

        public CustomerService(ApplicationDbContext db, IMapper mapper)
        {
            _db = db;
            _mapper = mapper;
        }

        public async Task<List<CustomerDto>> GetAllAsync()
        {
            var customers = await _db.Customers
                .Include(c => c.Credits)
                .Include(c => c.Sales)
                .OrderBy(c => c.Name)
                .ToListAsync();

            return customers.Select(c => MapToDto(c)).ToList();
        }

        public async Task<CustomerDto?> GetByIdAsync(int id)
        {
            var customer = await _db.Customers
                .Include(c => c.Credits)
                .Include(c => c.Sales)
                .FirstOrDefaultAsync(c => c.Id == id);

            return customer is null ? null : MapToDto(customer);
        }

        public async Task<CustomerDto> CreateAsync(CreateCustomerDto dto)
        {
            var nameTaken = await _db.Customers.AnyAsync(c => c.Name.ToLower() == dto.Name.ToLower());
            if (nameTaken)
                throw new InvalidOperationException($"Customer '{dto.Name}' already exists.");

            var customer = new Customer
            {
                Name = dto.Name,
                ContactPerson = dto.ContactPerson,
                Phone = dto.Phone,
                Email = dto.Email,
                Address = dto.Address,
                CreditLimit = dto.CreditLimit,
                OpeningBalance = dto.OpeningBalance
            };

            _db.Customers.Add(customer);
            await _db.SaveChangesAsync();

            return MapToDto(customer);
        }

        public async Task<CustomerDto> UpdateAsync(UpdateCustomerDto dto)
        {
            var customer = await _db.Customers
                .Include(c => c.Credits)
                .Include(c => c.Sales)
                .FirstOrDefaultAsync(c => c.Id == dto.Id)
                ?? throw new KeyNotFoundException($"Customer {dto.Id} not found.");

            var nameTaken = await _db.Customers.AnyAsync(c => c.Id != dto.Id && c.Name.ToLower() == dto.Name.ToLower());
            if (nameTaken)
                throw new InvalidOperationException($"Customer '{dto.Name}' already exists.");

            customer.Name = dto.Name;
            customer.ContactPerson = dto.ContactPerson;
            customer.Phone = dto.Phone;
            customer.Email = dto.Email;
            customer.Address = dto.Address;
            customer.CreditLimit = dto.CreditLimit;
            customer.OpeningBalance = dto.OpeningBalance;

            await _db.SaveChangesAsync();

            return MapToDto(customer);
        }

        public async Task DeleteAsync(int id)
        {
            var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == id)
                ?? throw new KeyNotFoundException($"Customer {id} not found.");

            var hasSales = await _db.Sales.AnyAsync(s => s.CustomerId == id);
            var hasCredits = await _db.CustomerCredits.AnyAsync(c => c.CustomerId == id);

            if (hasSales || hasCredits)
                throw new InvalidOperationException("Cannot delete a customer who has sale or credit transaction history.");

            _db.Customers.Remove(customer);
            await _db.SaveChangesAsync();
        }

        public async Task<CustomerHistoryDto> GetHistoryAsync(int customerId)
        {
            var customer = await _db.Customers
                .Include(c => c.Credits)
                .Include(c => c.Sales)
                .FirstOrDefaultAsync(c => c.Id == customerId)
                ?? throw new KeyNotFoundException($"Customer {customerId} not found.");

            var items = new List<CustomerHistoryItemDto>();

            // 1. Opening balance
            if (customer.OpeningBalance > 0)
            {
                items.Add(new CustomerHistoryItemDto
                {
                    Id = 0,
                    Date = customer.AddedOn,
                    Type = "Opening Balance",
                    ReferenceNo = "OPENING",
                    TotalAmount = customer.OpeningBalance,
                    Debit = customer.OpeningBalance,
                    Credit = 0,
                    Remarks = "Initial opening balance"
                });
            }

            // 2. Sales
            var sales = await _db.Sales
                .Include(s => s.PaymentMethod)
                .Where(s => s.CustomerId == customerId && s.Status == Common.SaleStatus.Completed)
                .ToListAsync();

            foreach (var sale in sales)
            {
                items.Add(new CustomerHistoryItemDto
                {
                    Id = sale.Id,
                    Date = sale.SaleDate,
                    Type = "Sale",
                    ReferenceNo = sale.InvoiceNo,
                    SaleId = sale.Id,
                    TotalAmount = sale.GrandTotal,
                    Debit = sale.DueAmount,   // The credit balance added from this sale
                    Credit = 0,
                    PaymentMethod = sale.PaymentMethod?.Name,
                    Remarks = sale.DueAmount > 0 
                        ? $"Sale invoice total: {sale.GrandTotal:N2}, Paid: {sale.PaidAmount:N2}, Due on credit: {sale.DueAmount:N2}"
                        : $"Fully paid sale invoice"
                });
            }

            // 3. CustomerCredits (payments and manual credits)
            var credits = await _db.CustomerCredits
                .Include(c => c.PaymentMethod)
                .Include(c => c.Sale)
                .Where(c => c.CustomerId == customerId)
                .ToListAsync();

            foreach (var credit in credits)
            {
                if (credit.Type == CustomerCreditType.Payment)
                {
                    items.Add(new CustomerHistoryItemDto
                    {
                        Id = credit.Id,
                        Date = credit.TransactionDate,
                        Type = "Payment",
                        ReferenceNo = credit.CreditNo,
                        SaleId = credit.SaleId,
                        TotalAmount = credit.Amount,
                        Debit = 0,
                        Credit = credit.Amount, // Reduces customer debt
                        PaymentMethod = credit.PaymentMethod?.Name,
                        Remarks = credit.Sale != null 
                            ? $"Payment for invoice {credit.Sale.InvoiceNo}. {credit.Remarks}" 
                            : credit.Remarks
                    });
                }
                else if (credit.Type == CustomerCreditType.Credit && credit.SaleId == null)
                {
                    // Manual credit adjustment
                    items.Add(new CustomerHistoryItemDto
                    {
                        Id = credit.Id,
                        Date = credit.TransactionDate,
                        Type = "Credit Adjustment",
                        ReferenceNo = credit.CreditNo,
                        SaleId = null,
                        TotalAmount = credit.Amount,
                        Debit = credit.Amount, // Increases customer debt
                        Credit = 0,
                        PaymentMethod = null,
                        Remarks = credit.Remarks
                    });
                }
            }

            // Sort chronological
            items = items.OrderBy(x => x.Date).ThenBy(x => x.Id).ToList();

            // Calculate running balance
            decimal runningBalance = 0;
            foreach (var item in items)
            {
                runningBalance += item.Debit - item.Credit;
                item.RunningBalance = runningBalance;
            }

            return new CustomerHistoryDto
            {
                Customer = MapToDto(customer),
                Items = items
            };
        }

        private static CustomerDto MapToDto(Customer c)
        {
            var totalSales = c.Sales?.Sum(s => s.GrandTotal) ?? 0;
            var totalCredit = (c.Credits?.Where(cr => cr.Type == CustomerCreditType.Credit).Sum(cr => cr.Amount) ?? 0);
            var totalPaid = (c.Credits?.Where(cr => cr.Type == CustomerCreditType.Payment).Sum(cr => cr.Amount) ?? 0);
            
            // Current balance is opening balance + credit taken - payments made
            var currentBalance = c.OpeningBalance + totalCredit - totalPaid;

            return new CustomerDto
            {
                Id = c.Id,
                Name = c.Name,
                ContactPerson = c.ContactPerson,
                Phone = c.Phone,
                Email = c.Email,
                Address = c.Address,
                CreditLimit = c.CreditLimit,
                OpeningBalance = c.OpeningBalance,
                TotalSales = totalSales,
                TotalCredit = totalCredit,
                TotalPaid = totalPaid,
                CurrentBalance = currentBalance
            };
        }
    }
}
