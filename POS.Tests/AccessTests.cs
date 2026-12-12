using System.Net;
using POS.DTOs.Catalog;
using POS.DTOs.Common;
using POS.DTOs.Customers;
using POS.DTOs.Sales;
using static POS.Tests.TestShop;

namespace POS.Tests
{
    [Collection(ApiCollection.Name)]
    public class AccessTests
    {
        private readonly PosApi _api;
        public AccessTests(PosApi api) => _api = api;

        [Fact]
        public async Task One_business_cannot_see_or_change_the_data_of_another()
        {
            var owner = await CreateAsync(_api);
            var stranger = await CreateAsync(_api);
            var item = await owner.AddProductAsync(price: 100);
            var ownItem = await stranger.AddProductAsync(price: 100);
            var customer = await owner.AddCustomerAsync();
            var sale = await owner.Admin.PostAsync<SaleDto>("/api/Sales", Sale(owner.CashId, 100, Line(item, 1, 100)));

            foreach (var url in new[] { $"/api/Sales/{sale.Id}", $"/api/Products/{item}", $"/api/Customers/{customer}" })
                Assert.Equal(HttpStatusCode.NotFound, (await stranger.Admin.TryAsync(HttpMethod.Get, url)).Status);

            Assert.Empty((await stranger.Admin.GetAsync<PagedResultDto<SaleDto>>("/api/Sales/search")).Items);
            Assert.DoesNotContain(await stranger.Admin.GetAsync<List<ProductDto>>("/api/Products"), p => p.Id == item);
            Assert.DoesNotContain(await stranger.Admin.GetAsync<List<CustomerDto>>("/api/Customers"), c => c.Id == customer);

            async Task RefusedAsync(HttpMethod method, string url, object? body = null)
            {
                var (status, text) = await stranger.Admin.TryAsync(method, url, body);
                Assert.True(status is HttpStatusCode.NotFound or HttpStatusCode.BadRequest, $"{method} {url}: {(int)status} {text}");
            }
            await RefusedAsync(HttpMethod.Put, $"/api/Sales/{sale.Id}", Sale(stranger.CashId, 100, Line(ownItem, 1, 100)));
            await RefusedAsync(HttpMethod.Delete, $"/api/Sales/{sale.Id}");
            await RefusedAsync(HttpMethod.Delete, $"/api/Products/{item}");
            await RefusedAsync(HttpMethod.Post, "/api/Sales", Sale(stranger.CashId, 100, Line(item, 1, 100)));
            await RefusedAsync(HttpMethod.Post, "/api/Sales", Sale(owner.CashId, 100, Line(ownItem, 1, 100)));
            await RefusedAsync(HttpMethod.Post, "/api/SaleReturns", stranger.Return(sale.Id, item, 1));

            Assert.Equal(999m, await owner.StockOfAsync(item));
            Assert.Equal(sale.GrandTotal, (await owner.Admin.GetAsync<SaleDto>($"/api/Sales/{sale.Id}")).GrandTotal);
        }

        [Fact]
        public async Task A_cashier_can_sell_but_not_open_profit_or_backups()
        {
            var shop = await CreateAsync(_api);
            var item = await shop.AddProductAsync(price: 100);
            await shop.Cashier.PostAsync<SaleDto>("/api/Sales", Sale(shop.CashId, 100, Line(item, 1, 100)));

            foreach (var url in new[] { "/api/Reports/profit", "/api/Backups", "/api/Tenants", "/api/Purchases/search" })
                Assert.Equal(HttpStatusCode.Forbidden, (await shop.Cashier.TryAsync(HttpMethod.Get, url)).Status);
        }

        [Fact]
        public async Task The_first_admin_of_a_new_installation_can_do_everything()
        {
            foreach (var url in new[] { "/api/Tenants", "/api/Reports/profit", "/api/Purchases/search", "/api/Sales/search", "/api/Users" })
                Assert.Equal(HttpStatusCode.OK, (await _api.Owner.TryAsync(HttpMethod.Get, url)).Status);

            var (status, text) = await _api.Owner.TryAsync(HttpMethod.Post, "/api/Brands", new { name = "Test brand" });
            Assert.True(status == HttpStatusCode.Created, text);
        }

        [Fact]
        public async Task A_shop_admin_cannot_open_backups_or_other_businesses()
        {
            var shop = await CreateAsync(_api);

            foreach (var url in new[] { "/api/Backups", "/api/Tenants" })
                Assert.Equal(HttpStatusCode.Forbidden, (await shop.Admin.TryAsync(HttpMethod.Get, url)).Status);
        }

        [Fact]
        public async Task Without_a_login_only_the_health_page_answers()
        {
            var anonymous = _api.CreateClient();

            foreach (var url in new[] { "/api/Tenants", "/api/Sales/search", "/api/Products", "/api/Backups" })
                Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url)).StatusCode);
            Assert.Equal("Healthy", await anonymous.GetStringAsync("/health"));
            Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("/swagger/v1/swagger.json")).StatusCode); // development only
        }
    }
}
