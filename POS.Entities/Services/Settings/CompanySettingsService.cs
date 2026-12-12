using Microsoft.EntityFrameworkCore;
using POS.DTOs.Settings;
using POS.Entities.Common;
using POS.Entities.Data;
using POS.Entities.IServices;
using POS.Entities.IServices.Settings;
using POS.Entities.Settings;

namespace POS.Entities.Services.Settings
{
    public class CompanySettingsService : ICompanySettingsService
    {
        private readonly ApplicationDbContext _db;
        private readonly ICurrentUserService _currentUser;

        public CompanySettingsService(ApplicationDbContext db, ICurrentUserService currentUser)
        {
            _db = db;
            _currentUser = currentUser;
        }

        public async Task<CompanySettingsDto> GetAsync()
        {
            // Global query filters automatically scope this to the current Tenant
            var settings = await _db.CompanySettings.FirstOrDefaultAsync();

            // Reading never writes: two pages loading at once used to add the settings twice. Saving them adds them.
            settings ??= new CompanySettings
            {
                CompanyName = "My Company",
                Currency = "PKR"
            };

            return new CompanySettingsDto
            {
                Id = settings.Id,
                CompanyName = settings.CompanyName,
                Address = settings.Address,
                ContactNo = settings.ContactNo,
                Email = settings.Email,
                TaxNumber = settings.TaxNumber,
                Currency = settings.Currency,
                ReceiptHeader = settings.ReceiptHeader,
                ReceiptFooter = settings.ReceiptFooter,
                LogoPath = settings.LogoPath,
                MaxDiscountPercent = settings.MaxDiscountPercent,
                ActivityLogMonths = settings.ActivityLogMonths
            };
        }

        public async Task<PrintHeaderDto> GetPrintHeaderAsync()
        {
            var company = await GetAsync();
            var shop = _currentUser.ShopId is int shopId
                ? await _db.Shops.Where(s => s.Id == shopId && s.IsActive)
                    .Select(s => new { s.Name, s.Address, s.City, s.ContactNo, s.Logo })
                    .FirstOrDefaultAsync()
                : null;

            var shopAddress = string.Join(", ", new[] { shop?.Address, shop?.City }.Where(p => !string.IsNullOrWhiteSpace(p)));
            return new PrintHeaderDto
            {
                BusinessName = company.CompanyName,
                ShopName = shop?.Name,
                Address = shopAddress != "" ? shopAddress : company.Address,
                ContactNo = string.IsNullOrWhiteSpace(shop?.ContactNo) ? company.ContactNo : shop.ContactNo,
                Email = company.Email,
                TaxNumber = company.TaxNumber,
                Currency = company.Currency,
                ReceiptHeader = company.ReceiptHeader,
                ReceiptFooter = company.ReceiptFooter,
                Logo = shop?.Logo ?? company.LogoPath
            };
        }

        public async Task<CompanySettingsDto> UpdateAsync(UpdateCompanySettingsDto dto)
        {
            var settings = await _db.CompanySettings.FirstOrDefaultAsync();

            if (settings == null)
            {
                settings = new CompanySettings();
                _db.CompanySettings.Add(settings);
            }

            settings.CompanyName = dto.CompanyName;
            settings.Address = dto.Address;
            settings.ContactNo = dto.ContactNo;
            settings.Email = dto.Email;
            settings.TaxNumber = dto.TaxNumber;
            settings.Currency = dto.Currency;
            settings.ReceiptHeader = dto.ReceiptHeader;
            settings.ReceiptFooter = dto.ReceiptFooter;
            settings.LogoPath = LogoImage.Clean(dto.LogoPath);
            settings.MaxDiscountPercent = dto.MaxDiscountPercent is >= 0 and < 100 ? dto.MaxDiscountPercent : null;
            if (dto.ActivityLogMonths.HasValue) settings.ActivityLogMonths = Math.Clamp(dto.ActivityLogMonths.Value, 1, 120);

            await _db.SaveChangesAsync();

            return new CompanySettingsDto
            {
                Id = settings.Id,
                CompanyName = settings.CompanyName,
                Address = settings.Address,
                ContactNo = settings.ContactNo,
                Email = settings.Email,
                TaxNumber = settings.TaxNumber,
                Currency = settings.Currency,
                ReceiptHeader = settings.ReceiptHeader,
                ReceiptFooter = settings.ReceiptFooter,
                LogoPath = settings.LogoPath,
                MaxDiscountPercent = settings.MaxDiscountPercent,
                ActivityLogMonths = settings.ActivityLogMonths
            };
        }
    }
}