using System.Net;
using POS.DTOs.Settings;
using POS.DTOs.Tenancy;

namespace POS.Tests
{
    [Collection(ApiCollection.Name)]
    public class PrintHeaderTests
    {
        private const string BusinessLogo = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";
        private const string ShopLogo = "data:image/jpeg;base64,/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAP8=";

        private readonly PosApi _api;
        public PrintHeaderTests(PosApi api) => _api = api;

        [Fact]
        public async Task Receipts_show_the_shop_logo_otherwise_the_business_logo()
        {
            var name = "Print " + Guid.NewGuid().ToString("N")[..8];
            var tenant = await _api.Owner.PostAsync<TenantDto>("/api/Tenants", new CreateTenantDto
            {
                BusinessName = name, OwnerName = "Owner", ContactNo = "0300-1111111", Address = "Mall Road", MainShopName = "Gulberg",
                AdminUserName = "admin", AdminFullName = "Admin", AdminPassword = "Test-Pass-123!", IsTrial = true, Logo = BusinessLogo
            });
            Assert.Equal(BusinessLogo, (await _api.Owner.GetAsync<TenantDto>($"/api/Tenants/{tenant.Id}")).Logo);

            var admin = await ApiUser.LoginAsync(_api, tenant.Id, "admin", "Test-Pass-123!");
            var header = await admin.GetAsync<PrintHeaderDto>("/api/CompanySettings/print-header");
            Assert.Equal(name, header.BusinessName);
            Assert.Equal("Gulberg", header.ShopName);
            Assert.Equal("Mall Road", header.Address);
            Assert.Equal(BusinessLogo, header.Logo);

            var shop = Assert.Single(await admin.GetAsync<List<ShopDto>>("/api/Shops"));
            await admin.PutAsync<ShopDto>($"/api/Shops/{shop.Id}", new UpdateShopDto { Id = shop.Id, Name = shop.Name, Logo = ShopLogo });
            Assert.Equal(ShopLogo, (await admin.GetAsync<PrintHeaderDto>("/api/CompanySettings/print-header")).Logo);

            var svg = new UpdateShopDto { Id = shop.Id, Name = shop.Name, Logo = "data:image/svg+xml;base64,PHN2Zz48L3N2Zz4=" };
            Assert.Equal(HttpStatusCode.Conflict, (await admin.TryAsync(HttpMethod.Put, $"/api/Shops/{shop.Id}", svg)).Status);

            await _api.Owner.PutAsync<TenantDto>($"/api/Tenants/{tenant.Id}", new UpdateTenantDto
            {
                Id = tenant.Id, BusinessName = name, OwnerName = "Owner", ContactNo = "0300", MaxShops = 1, MaxUsers = 5, Logo = null
            });
            Assert.Null((await _api.Owner.GetAsync<TenantDto>($"/api/Tenants/{tenant.Id}")).Logo);
            Assert.Equal(ShopLogo, (await admin.GetAsync<PrintHeaderDto>("/api/CompanySettings/print-header")).Logo);
        }
    }
}
