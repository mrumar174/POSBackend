using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using POS.DTOs.Common;
using POS.DTOs.Customers;
using POS.DTOs.Sales;
using POS.Entities.Catalog;
using POS.Entities.Sales;
using static POS.Tests.TestShop;

namespace POS.Tests
{
    /// <summary>
    /// Fills a shop with 10,000 products and 100,000 sales, which takes several minutes. It only runs when asked:
    /// set the environment variable POS_LOAD_TEST to 1 (README, "Tests").
    /// </summary>
    [Collection(ApiCollection.Name)]
    public class SpeedTests
    {
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(1);

        private readonly PosApi _api;
        public SpeedTests(PosApi api) => _api = api;

        [Fact]
        public async Task With_100000_sales_the_list_opens_and_a_sale_saves_within_a_second()
        {
            var setting = Environment.GetEnvironmentVariable("POS_LOAD_TEST");
            if (string.IsNullOrEmpty(setting)) return;
            var sales = int.TryParse(setting, out var number) && number > 1 ? number : 100_000;

            var shop = await CreateAsync(_api);
            var item = await shop.AddProductAsync(price: 100, cost: 70, stock: 1_000_000);
            var customer = await shop.AddCustomerAsync();
            await FillAsync(shop, item, customer, products: sales / 10, sales);

            async Task MeasureAsync(string what, Func<Task> action)
            {
                await action(); // the first call also loads code and query plans
                var best = TimeSpan.MaxValue;
                for (var i = 0; i < 3; i++)
                {
                    var watch = Stopwatch.StartNew();
                    await action();
                    if (watch.Elapsed < best) best = watch.Elapsed;
                }
                Assert.True(best < Limit, $"{what} took {best.TotalMilliseconds:0} ms.");
            }

            await MeasureAsync("Saving a sale", () => shop.Admin.PostAsync<SaleDto>("/api/Sales", Sale(shop.CashId, 100, Line(item, 1, 100))));
            await MeasureAsync("The sales list", () => shop.Admin.GetAsync<PagedResultDto<SaleDto>>("/api/Sales/search"));
            await MeasureAsync("Searching an invoice", () => shop.Admin.GetAsync<PagedResultDto<SaleDto>>("/api/Sales/search?search=00777"));
            await MeasureAsync("The customer list", () => shop.Admin.GetAsync<List<CustomerDto>>("/api/Customers"));
        }

        private async Task FillAsync(TestShop shop, int item, int customer, int products, int sales)
        {
            var (categoryId, unitId) = await _api.ReadDbAsync(db => db.Products.IgnoreQueryFilters()
                .Where(p => p.Id == item).Select(p => ValueTuple.Create(p.CategoryId, p.UnitId)).FirstAsync());

            await InBatchesAsync(products, (db, i) => db.Products.Add(new Product
            {
                TenantId = shop.TenantId, ProductCode = $"L-{i:D6}", Name = $"Load product {i}", CategoryId = categoryId, UnitId = unitId, SalePrice = 100
            }));

            await InBatchesAsync(sales, (db, i) =>
            {
                var sale = new Sale
                {
                    TenantId = shop.TenantId, ShopId = shop.ShopId, InvoiceNo = $"INV-{i + 1:D5}", SaleDate = DateTime.Today.AddDays(-(i % 700)),
                    CustomerId = i % 5 == 0 ? customer : null, SubTotal = 100, GrandTotal = 100, PaidAmount = 100, PaymentMethodId = shop.CashId,
                    Status = POS.Entities.Common.SaleStatus.Completed
                };
                sale.SaleDetails.Add(new SaleDetail { ProductId = item, Quantity = 1, SalePrice = 100, Total = 100, UnitCost = 70 });
                sale.SalePayments.Add(new SalePayment { PaymentMethodId = shop.CashId, Amount = 100 });
                db.Sales.Add(sale);
                db.StockTransactions.Add(new StockTransaction
                {
                    TenantId = shop.TenantId, ShopId = shop.ShopId, ProductId = item, QuantityOut = 1,
                    TransactionType = StockTransactionType.SALE, ReferenceType = "Sale", TransactionDate = sale.SaleDate
                });
            });
        }

        private async Task InBatchesAsync(int count, Action<POS.Entities.Data.ApplicationDbContext, int> add)
        {
            foreach (var numbers in Enumerable.Range(0, count).Chunk(2000))
                await _api.UseDbAsync(async db =>
                {
                    foreach (var i in numbers) add(db, i);
                    await db.SaveChangesAsync();
                });
        }
    }
}
