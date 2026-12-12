using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using POS.DTOs.Customers;
using POS.DTOs.Finance;
using POS.DTOs.Reports;
using POS.DTOs.Sales;
using static POS.Tests.TestShop;

namespace POS.Tests
{
    [Collection(ApiCollection.Name)]
    public class MoneyTests
    {
        private readonly PosApi _api;
        public MoneyTests(PosApi api) => _api = api;

        [Fact]
        public async Task Shift_and_daily_closing_count_only_real_cash()
        {
            var shop = await CreateAsync(_api);
            var item = await shop.AddProductAsync(price: 1000);
            var customer = await shop.AddCustomerAsync();
            var shift = await shop.Admin.PostAsync<RegisterSessionDto>("/api/RegisterSessions/open", new OpenRegisterSessionDto { OpeningFloat = 5000 });

            async Task ExpectAsync(decimal inDrawer)
            {
                var report = await shop.Admin.GetAsync<ZReportDto>($"/api/RegisterSessions/{shift.Id}/z-report");
                Assert.Equal(inDrawer, report.ExpectedCash);
                var day = await shop.Admin.PostAsync<DailyCashClosingPreviewDto>($"/api/DailyCashClosing/calculate?date={Today:yyyy-MM-dd}");
                Assert.Equal(inDrawer - 5000, day.ClosingBalance); // the day starts at 0, the shift with 5,000
            }

            await shop.Admin.PostAsync<SaleDto>("/api/Sales", Sale(shop.CashId, 5000, Line(item, 2, 1000))); // 3,000 change
            await shop.Admin.PostAsync<SaleDto>("/api/Sales", Sale(shop.CardId, 3000, Line(item, 3, 1000)));
            var onCredit = Sale(shop.CreditId, 0, Line(item, 1, 1000));
            onCredit.CustomerId = customer;
            var creditSale = await shop.Admin.PostAsync<SaleDto>("/api/Sales", onCredit);
            await shop.Admin.PostAsync<JsonElement>("/api/Expenses", new CreateExpenseDto
            {
                ExpenseCategoryId = shop.ExpenseCategoryId, ExpenseDate = Today, Amount = 500, PaymentMethodId = shop.CashId
            });
            await ExpectAsync(6500);

            await shop.Admin.PostAsync<JsonElement>("/api/CustomerCredits", new CreateCustomerCreditDto
            {
                CustomerId = customer, SaleId = creditSale.Id, TransactionDate = Today, Amount = 1000, PaymentMethodId = shop.CashId
            });
            await ExpectAsync(7500);
        }

        [Fact]
        public async Task Changing_the_purchase_price_does_not_change_old_profit()
        {
            var shop = await CreateAsync(_api);
            var item = await shop.AddProductAsync(price: 100, cost: 70);
            await shop.Admin.PostAsync<SaleDto>("/api/Sales", Sale(shop.CashId, 1000, Line(item, 10, 100)));
            var url = $"/api/Reports/profit?fromDate={Today:yyyy-MM-dd}&toDate={Today:yyyy-MM-dd}";
            Assert.Equal(300m, (await shop.Admin.GetAsync<ProfitSummaryReportDto>(url)).TotalGrossProfit);

            await _api.UseDbAsync(async db =>
            {
                (await db.Products.IgnoreQueryFilters().FirstAsync(p => p.Id == item)).PurchasePrice = 95;
                await db.SaveChangesAsync();
            });

            Assert.Equal(300m, (await shop.Admin.GetAsync<ProfitSummaryReportDto>(url)).TotalGrossProfit);
        }

        [Fact]
        public async Task The_server_refuses_sales_that_break_the_rules()
        {
            var shop = await CreateAsync(_api);
            var item = await shop.AddProductAsync(price: 100);
            var customer = await shop.AddCustomerAsync(creditLimit: 500);

            async Task RefusedAsync(ApiUser user, CreateSaleDto sale)
            {
                var (status, text) = await user.TryAsync(HttpMethod.Post, "/api/Sales", sale);
                Assert.True(status == HttpStatusCode.BadRequest, $"{(int)status} {text}");
            }

            var overLimit = Sale(shop.CreditId, 0, Line(item, 6, 100));
            overLimit.CustomerId = customer;
            await RefusedAsync(shop.Admin, overLimit);

            var negativeDiscount = Sale(shop.CashId, 110, Line(item, 1, 100));
            negativeDiscount.DiscountValue = -10;
            await RefusedAsync(shop.Admin, negativeDiscount);

            var discountAboveTheBill = Sale(shop.CashId, 0, Line(item, 1, 100));
            discountAboveTheBill.DiscountValue = 101;
            await RefusedAsync(shop.Admin, discountAboveTheBill);

            await RefusedAsync(shop.Cashier, Sale(shop.CashId, 90, Line(item, 1, 90))); // a cashier can't change the price
            Assert.Equal(1000m, await shop.StockOfAsync(item));
        }
    }
}
