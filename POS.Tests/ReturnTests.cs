using System.Net;
using POS.DTOs.Sales;
using static POS.Tests.TestShop;

namespace POS.Tests
{
    [Collection(ApiCollection.Name)]
    public class ReturnTests
    {
        private readonly PosApi _api;
        public ReturnTests(PosApi api) => _api = api;

        [Fact]
        public async Task Returning_3_of_10_gives_back_exactly_30_percent_of_what_was_paid()
        {
            var shop = await CreateAsync(_api);
            var rice = await shop.AddProductAsync(price: 100, stock: 50);
            var sale = Sale(shop.CashId, 900, Line(rice, 10, 100));
            sale.DiscountType = DiscountType.Percentage;
            sale.DiscountValue = 10;
            var saved = await shop.Admin.PostAsync<SaleDto>("/api/Sales", sale);

            var returned = await shop.Admin.PostAsync<SaleReturnDto>("/api/SaleReturns", shop.Return(saved.Id, rice, 3));

            Assert.Equal(270m, returned.RefundAmount);
            Assert.Equal(43m, await shop.StockOfAsync(rice));
        }

        [Fact]
        public async Task Returning_everything_in_parts_gives_back_the_whole_bill_to_the_paisa()
        {
            var shop = await CreateAsync(_api);
            var item = await shop.AddProductAsync(price: 3.33m);
            var sale = Sale(shop.CashId, 100, Line(item, 7, 3.33m));
            sale.DiscountType = DiscountType.Percentage;
            sale.DiscountValue = 2.5m;
            sale.Tax = 1.11m;
            var saved = await shop.Admin.PostAsync<SaleDto>("/api/Sales", sale);

            var total = 0m;
            foreach (var quantity in new[] { 1m, 2m, 3m, 1m })
                total += (await shop.Admin.PostAsync<SaleReturnDto>("/api/SaleReturns", shop.Return(saved.Id, item, quantity))).GrandTotal;

            Assert.Equal(saved.GrandTotal, total);
        }

        [Fact]
        public async Task A_return_lowers_what_the_customer_owes_before_money_is_given_back()
        {
            var shop = await CreateAsync(_api);
            var oil = await shop.AddProductAsync(price: 1500);
            var customer = await shop.AddCustomerAsync();
            var sale = Sale(shop.CashId, 2000, Line(oil, 2, 1500));
            sale.CustomerId = customer;
            var saved = await shop.Admin.PostAsync<SaleDto>("/api/Sales", sale);
            Assert.Equal(1000m, await shop.BalanceOfAsync(customer));

            var returned = await shop.Admin.PostAsync<SaleReturnDto>("/api/SaleReturns", shop.Return(saved.Id, oil, 1));

            Assert.Equal(1000m, returned.BalanceReduced);
            Assert.Equal(500m, returned.RefundAmount);
            Assert.Equal(0m, await shop.BalanceOfAsync(customer));

            var (status, _) = await shop.Admin.TryAsync(HttpMethod.Delete, $"/api/SaleReturns/{returned.Id}");
            Assert.Equal(HttpStatusCode.NoContent, status);
            Assert.Equal(1000m, await shop.BalanceOfAsync(customer));
        }

        [Fact]
        public async Task More_than_was_sold_cannot_be_returned_even_on_two_rows()
        {
            var shop = await CreateAsync(_api);
            var item = await shop.AddProductAsync(price: 10, stock: 5);
            var saved = await shop.Admin.PostAsync<SaleDto>("/api/Sales", Sale(shop.CashId, 50, Line(item, 5, 10)));
            var tooMany = shop.Return(saved.Id, item, 3);
            tooMany.Items.Add(new CreateSaleReturnDetailDto { ProductId = item, Quantity = 3 });

            var (status, _) = await shop.Admin.TryAsync(HttpMethod.Post, "/api/SaleReturns", tooMany);

            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Equal(0m, await shop.StockOfAsync(item));
        }

        [Fact]
        public async Task A_return_whose_goods_were_sold_again_cannot_be_deleted_and_nothing_changes()
        {
            var shop = await CreateAsync(_api);
            var item = await shop.AddProductAsync(price: 10, stock: 2);
            var first = await shop.Admin.PostAsync<SaleDto>("/api/Sales", Sale(shop.CashId, 20, Line(item, 2, 10)));
            var returned = await shop.Admin.PostAsync<SaleReturnDto>("/api/SaleReturns", shop.Return(first.Id, item, 2));
            await shop.Admin.PostAsync<SaleDto>("/api/Sales", Sale(shop.CashId, 20, Line(item, 2, 10)));

            var (status, _) = await shop.Admin.TryAsync(HttpMethod.Delete, $"/api/SaleReturns/{returned.Id}");

            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Equal(0m, await shop.StockOfAsync(item)); // the half-done delete was rolled back
        }
    }
}
