using Microsoft.EntityFrameworkCore;
using POS.DTOs.Settings;
using POS.Entities.Data;
using POS.Entities.IServices;
using POS.Entities.IServices.Settings;
using POS.Entities.Settings;

namespace POS.Entities.Services
{
    public class PaymentMethodService : IPaymentMethodService
    {
        private readonly ApplicationDbContext _db;

        public PaymentMethodService(ApplicationDbContext db)
        {
            _db = db;
        }

        private static PaymentMethodDto ToDto(PaymentMethod m) => new() { Id = m.Id, Name = m.Name, IsCash = m.IsCash };

        public async Task<List<PaymentMethodDto>> GetAllAsync()
        {
            var methods = await _db.PaymentMethods.OrderBy(m => m.Name).ToListAsync();
            return methods.Select(m => ToDto(m)).ToList();
        }

        public async Task<PaymentMethodDto?> GetByIdAsync(int id)
        {
            var m = await _db.PaymentMethods.FirstOrDefaultAsync(x => x.Id == id);
            return m is null ? null : ToDto(m);
        }

        public async Task<PaymentMethodDto> CreateAsync(CreatePaymentMethodDto dto)
        {
            var nameTaken = await _db.PaymentMethods.AnyAsync(m => m.Name.ToLower() == dto.Name.ToLower());
            if (nameTaken)
                throw new InvalidOperationException($"Payment method '{dto.Name}' already exists.");

            var method = new PaymentMethod
            {
                Name = dto.Name,
                IsCash = dto.IsCash ?? string.Equals(dto.Name.Trim(), "cash", StringComparison.OrdinalIgnoreCase)
            };
            _db.PaymentMethods.Add(method);
            await _db.SaveChangesAsync();

            return ToDto(method);
        }

        public async Task<PaymentMethodDto> UpdateAsync(UpdatePaymentMethodDto dto)
        {
            var method = await _db.PaymentMethods.FirstOrDefaultAsync(m => m.Id == dto.Id)
                ?? throw new KeyNotFoundException($"Payment method {dto.Id} not found.");

            var nameTaken = await _db.PaymentMethods.AnyAsync(m => m.Id != dto.Id && m.Name.ToLower() == dto.Name.ToLower());
            if (nameTaken)
                throw new InvalidOperationException($"Payment method '{dto.Name}' already exists.");

            method.Name = dto.Name;
            method.IsCash = dto.IsCash ?? method.IsCash;
            await _db.SaveChangesAsync();

            return ToDto(method);
        }

        public async Task DeleteAsync(int id)
        {
            var method = await _db.PaymentMethods.FirstOrDefaultAsync(m => m.Id == id)
                ?? throw new KeyNotFoundException($"Payment method {id} not found.");

            var inUse = await _db.Purchases.IgnoreQueryFilters().AnyAsync(p => p.PaymentMethodId == id)
                || await _db.Sales.IgnoreQueryFilters().AnyAsync(s => s.PaymentMethodId == id)
                || await _db.SalePayments.IgnoreQueryFilters().AnyAsync(p => p.PaymentMethodId == id)
                || await _db.SaleReturns.IgnoreQueryFilters().AnyAsync(r => r.RefundMethodId == id)
                || await _db.CustomerCredits.IgnoreQueryFilters().AnyAsync(c => c.PaymentMethodId == id)
                || await _db.Expenses.IgnoreQueryFilters().AnyAsync(e => e.PaymentMethodId == id)
                || await _db.SupplierPayments.IgnoreQueryFilters().AnyAsync(p => p.PaymentMethodId == id);
            if (inUse)
                throw new InvalidOperationException("Cannot delete a payment method that is in use.");

            _db.PaymentMethods.Remove(method);
            await _db.SaveChangesAsync();
        }
    }
}