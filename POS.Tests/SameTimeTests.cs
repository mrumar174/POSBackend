using System.Net;
using Microsoft.EntityFrameworkCore;
using POS.DTOs.Common;
using POS.DTOs.Sales;
using POS.Entities.Sales;
using static POS.Tests.TestShop;

namespace POS.Tests
{
    [Collection(ApiCollection.Name)]
    public class SameTimeTests
    {
        private readonly PosApi _api;
        public SameTimeTests(PosApi api) => _api = api;

        [Fact]
        public async Task Two_tills_cannot_sell_the_same_last_item()
        {
            var shop = await CreateAsync(_api);
            var last = await shop.AddProductAsync(price: 50, stock: 1);

            var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(i =>
                (i % 2 == 0 ? shop.Admin : shop.Cashier).TryAsync(HttpMethod.Post, "/api/Sales", Sale(shop.CashId, 50, Line(last, 1, 50)))));

            Assert.Single(answers, a => a.Status == HttpStatusCode.Created);
            Assert.All(answers.Where(a => a.Status != HttpStatusCode.Created), a => Assert.Contains("Insufficient stock", a.Text));
            Assert.Equal(0m, await shop.StockOfAsync(last));
        }

        [Fact]
        public async Task The_same_bill_sent_several_times_is_saved_once()
        {
            var shop = await CreateAsync(_api);
            var item = await shop.AddProductAsync(price: 50, stock: 100);
            var bill = Sale(shop.CashId, 100, Line(item, 2, 50));
            bill.RequestId = Guid.NewGuid();

            var saved = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => shop.Cashier.PostAsync<SaleDto>("/api/Sales", bill)));

            Assert.Single(saved.Select(s => s.Id).Distinct());
            Assert.Equal(98m, await shop.StockOfAsync(item));
        }

        [Fact]
        public async Task Invoice_numbers_continue_after_existing_ones_without_doubles_or_gaps()
        {
            var shop = await CreateAsync(_api);
            var item = await shop.AddProductAsync(price: 50);
            await _api.UseDbAsync(async db => // a sale from before the number table existed
            {
                db.Sales.Add(new Sale { TenantId = shop.TenantId, ShopId = shop.ShopId, InvoiceNo = "INV-00041", SaleDate = Today.AddDays(-1) });
                await db.SaveChangesAsync();
            });

            await shop.Admin.PostAsync<SaleDto>("/api/Sales", Sale(shop.CashId, 50, Line(item, 1, 50)));
            await shop.Admin.TryAsync(HttpMethod.Post, "/api/Sales", Sale(shop.CashId, 50, Line(item, 99999, 50))); // fails, uses no number
            var sales = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ =>
                shop.Cashier.PostAsync<SaleDto>("/api/Sales", Sale(shop.CashId, 50, Line(item, 1, 50)))));

            Assert.Equal(
                Enumerable.Range(43, 10).Select(n => $"INV-{n:D5}"),
                sales.Select(s => s.InvoiceNo).Order());
        }

        [Fact]
        public async Task The_sales_list_comes_in_pages_and_can_be_searched()
        {
            var shop = await CreateAsync(_api);
            var item = await shop.AddProductAsync(price: 50);
            for (var i = 0; i < 5; i++)
                await shop.Admin.PostAsync<SaleDto>("/api/Sales", Sale(shop.CashId, 50, Line(item, 1, 50)));

            var page = await shop.Admin.GetAsync<PagedResultDto<SaleDto>>("/api/Sales/search?page=2&pageSize=2");
            Assert.Equal(5, page.TotalCount);
            Assert.Equal(new[] { "INV-00003", "INV-00002" }, page.Items.Select(s => s.InvoiceNo));

            var found = await shop.Admin.GetAsync<PagedResultDto<SaleDto>>("/api/Sales/search?search=00004");
            Assert.Equal("INV-00004", Assert.Single(found.Items).InvoiceNo);

            var older = await shop.Admin.GetAsync<PagedResultDto<SaleDto>>($"/api/Sales/search?toDate={Today.AddDays(-1):yyyy-MM-dd}");
            Assert.Empty(older.Items);
        }
    }
}
