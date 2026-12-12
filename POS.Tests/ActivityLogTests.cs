using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using POS.DTOs.Catalog;
using POS.DTOs.Common;
using POS.DTOs.Identity;
using POS.DTOs.Sales;
using POS.DTOs.Settings;
using POS.Entities.Common;
using POS.Entities.IServices.Settings;
using static POS.Tests.TestShop;

namespace POS.Tests
{
    [Collection(ApiCollection.Name)]
    public class ActivityLogTests
    {
        private readonly PosApi _api;
        public ActivityLogTests(PosApi api) => _api = api;

        private static async Task<List<ActivityLogDto>> LogAsync(TestShop shop, string? action = null, string? search = null)
        {
            var url = "/api/ActivityLog?pageSize=100" + (action != null ? "&action=" + action : "") + (search != null ? "&search=" + Uri.EscapeDataString(search) : "");
            return (await shop.Admin.GetAsync<PagedResultDto<ActivityLogDto>>(url)).Items;
        }

        private static Dictionary<string, JsonElement> Values(string? json) =>
            json == null ? new() : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

        private static async Task<int> CashierIdAsync(PosApi api, TestShop shop) =>
            await api.ReadDbAsync(db => db.Users.IgnoreQueryFilters().Where(u => u.TenantId == shop.TenantId && u.UserName == "cashier").Select(u => u.Id).FirstAsync());

        [Fact]
        public async Task A_cashier_deletes_a_held_bill_and_an_admin_changes_a_price_both_are_logged()
        {
            var shop = await CreateAsync(_api);
            var rice = await shop.AddProductAsync(price: 50, name: "Rice 1kg");
            var started = DateTime.Now.AddSeconds(-2);

            // The cashier parks a bill, then throws it away.
            var held = Sale(shop.CashId, 0, Line(rice, 3, 50));
            held.IsHeld = true;
            held.HoldReference = "Table 4";
            var bill = await shop.Cashier.PostAsync<SaleDto>("/api/Sales", held);
            var (status, text) = await shop.Cashier.TryAsync(HttpMethod.Delete, $"/api/Sales/{bill.Id}");
            Assert.True(status == HttpStatusCode.NoContent, text);

            // The admin changes the price from 50 to 60.
            var product = await shop.Admin.GetAsync<ProductDto>($"/api/Products/{rice}");
            await shop.Admin.PutAsync<ProductDto>($"/api/Products/{rice}", new UpdateProductDto
            {
                Id = product.Id, ProductCode = product.ProductCode, Name = product.Name, CategoryId = product.CategoryId, BrandId = product.BrandId,
                UnitId = product.UnitId, PurchasePrice = product.PurchasePrice, SalePrice = 60, MinimumStock = product.MinimumStock,
                Barcodes = product.Barcodes, TrackBatch = product.TrackBatch, TrackExpiry = product.TrackExpiry
            });

            var deleted = Assert.Single(await LogAsync(shop, ActivityActions.BillDeleted));
            Assert.Equal(await CashierIdAsync(_api, shop), deleted.UserId);
            Assert.Equal("cashier", deleted.UserName);
            Assert.Equal(bill.InvoiceNo, deleted.Record);
            Assert.Equal(bill.Id.ToString(), deleted.RecordId);
            Assert.Equal($"Deleted held bill '{bill.InvoiceNo}' (150.00)", deleted.Summary);
            Assert.InRange(deleted.Time, started, DateTime.Now.AddSeconds(2));
            var before = Values(deleted.Before);
            Assert.Equal(150m, before["GrandTotal"].GetDecimal());
            Assert.Equal("Held", before["Status"].GetString());
            Assert.Equal("Table 4", before["HoldReference"].GetString());
            Assert.Null(deleted.After);

            var price = Assert.Single(await LogAsync(shop, ActivityActions.PriceChanged));
            Assert.Equal("admin", price.UserName);
            Assert.Equal("Product", price.Entity);
            Assert.Equal(rice.ToString(), price.RecordId);
            Assert.Equal("Rice 1kg", price.Record);
            Assert.Equal(50m, Values(price.Before)["SalePrice"].GetDecimal());
            Assert.Equal(60m, Values(price.After)["SalePrice"].GetDecimal());
            Assert.Equal(["SalePrice"], Values(price.After).Keys); // only what changed
            Assert.Equal("Changed product 'Rice 1kg': Sale price 50 → 60", price.Summary);
            Assert.InRange(price.Time, started, DateTime.Now.AddSeconds(2));
            Assert.Equal(shop.ShopId, price.ShopId);

            // Filters: by user and by day.
            var cashierId = await CashierIdAsync(_api, shop);
            var byCashier = (await shop.Admin.GetAsync<PagedResultDto<ActivityLogDto>>($"/api/ActivityLog?userId={cashierId}&pageSize=100")).Items;
            Assert.All(byCashier, l => Assert.Equal(cashierId, l.UserId));
            Assert.Contains(byCashier, l => l.Action == ActivityActions.BillDeleted);
            var yesterday = DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd");
            Assert.Empty((await shop.Admin.GetAsync<PagedResultDto<ActivityLogDto>>($"/api/ActivityLog?fromDate={yesterday}&toDate={yesterday}")).Items);
            var filters = await shop.Admin.GetAsync<ActivityLogFiltersDto>("/api/ActivityLog/filters");
            Assert.Contains(filters.Users, u => u.Id == cashierId && u.Name == "cashier (cashier)");
            Assert.Equal(12, filters.KeepMonths);
        }

        [Fact]
        public async Task Logins_and_failed_logins_are_logged_without_the_password()
        {
            var shop = await CreateAsync(_api);
            var client = _api.CreateClient();
            var wrong = await client.PostAsJsonAsync("/api/Auth/login", new { tenantId = shop.TenantId, userName = "cashier", password = "Guess-Secret-987" });
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
            await client.PostAsJsonAsync("/api/Auth/login", new { tenantId = shop.TenantId, userName = "nobody", password = "Guess-Secret-987" });

            var failed = await LogAsync(shop, ActivityActions.LoginFailed);
            Assert.Equal(2, failed.Count);
            var cashier = failed.Single(l => l.Record == "cashier");
            Assert.Equal(await CashierIdAsync(_api, shop), cashier.UserId);
            Assert.Equal("Login failed for 'cashier': Invalid username or password.", cashier.Summary);
            Assert.Equal("nobody", failed.Single(l => l.UserId == null).UserName);

            // TestShop logged both users in.
            var logins = await LogAsync(shop, ActivityActions.Login);
            Assert.Contains(logins, l => l.UserName == "cashier" && l.ShopId == shop.ShopId);
            Assert.Contains(logins, l => l.UserName == "admin");

            // No password or hash anywhere in the log.
            var all = await _api.ReadDbAsync(db => db.ActivityLogs.IgnoreQueryFilters().Where(l => l.TenantId == shop.TenantId).ToListAsync());
            Assert.DoesNotContain(all, l => (l.Summary + l.Before + l.After + l.Record).Contains("Guess-Secret") || (l.Before + l.After).Contains("$2"));
            var userAdded = all.First(l => l.Entity == "User" && l.Action == ActivityActions.Created);
            Assert.Equal("(hidden)", Values(userAdded.After)["PasswordHash"].GetString());

            // A tenant that does not exist writes nothing.
            var before = await _api.ReadDbAsync(db => db.ActivityLogs.IgnoreQueryFilters().CountAsync());
            await client.PostAsJsonAsync("/api/Auth/login", new { tenantId = 987654, userName = "x", password = "y" });
            Assert.Equal(before, await _api.ReadDbAsync(db => db.ActivityLogs.IgnoreQueryFilters().CountAsync()));
        }

        [Fact]
        public async Task Price_given_at_the_till_discount_above_the_limit_returns_and_permission_changes_are_logged()
        {
            var shop = await CreateAsync(_api);
            var tea = await shop.AddProductAsync(price: 100, name: "Tea 250g");
            await _api.UseDbAsync(async db =>
            {
                db.CompanySettings.Add(new POS.Entities.Settings.CompanySettings { TenantId = shop.TenantId, CompanyName = "Test", MaxDiscountPercent = 10 });
                await db.SaveChangesAsync();
            });

            // The admin may sell at another price and give more discount: both are written down.
            var bill = Sale(shop.CashId, 160, Line(tea, 2, 90));
            bill.Items[0].DiscountType = global::DiscountType.Percentage;
            bill.Items[0].DiscountValue = 20;
            var sale = await shop.Admin.PostAsync<SaleDto>("/api/Sales", bill);

            var price = Assert.Single(await LogAsync(shop, ActivityActions.SoldAtOtherPrice));
            Assert.Equal("Sold 'Tea 250g' at 90.00 instead of 100.00", price.Summary);
            Assert.Equal((sale.Id.ToString(), sale.InvoiceNo, "Sale"), (price.RecordId, price.Record, price.Entity));
            Assert.Equal(100m, Values(price.Before)["Price"].GetDecimal());
            Assert.Equal(90m, Values(price.After)["Price"].GetDecimal());

            var discounts = await LogAsync(shop, ActivityActions.DiscountOverLimit);
            Assert.Equal(2, discounts.Count); // the line and the whole bill
            Assert.Contains(discounts, d => d.Summary == "Discount of 36.00 (20%) on 'Tea 250g' is above the 10% limit" && d.RecordId == sale.Id.ToString());

            // The cashier may not: refused, and nothing is written.
            var (status, _) = await shop.Cashier.TryAsync(HttpMethod.Post, "/api/Sales", Sale(shop.CashId, 180, Line(tea, 2, 90)));
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Single(await LogAsync(shop, ActivityActions.SoldAtOtherPrice));

            // A return.
            var ret = await shop.Admin.PostAsync<SaleReturnDto>("/api/SaleReturns", shop.Return(sale.Id, tea, 1));
            var returned = Assert.Single(await LogAsync(shop, ActivityActions.Return));
            Assert.Equal(ret.ReturnNo, returned.Record);
            Assert.StartsWith($"Added sale return '{ret.ReturnNo}'", returned.Summary);

            // A permission given to and taken from the cashier role.
            var (roleId, deleteId, createId) = await _api.ReadDbAsync(async db =>
            {
                var role = await db.Roles.IgnoreQueryFilters().FirstAsync(r => r.TenantId == shop.TenantId && r.Name == "cashier");
                var ids = await db.Permissions.Where(p => p.Name == "Sales.Delete" || p.Name == "Sales.Create").ToDictionaryAsync(p => p.Name, p => p.Id);
                return (role.Id, ids["Sales.Delete"], ids["Sales.Create"]);
            });
            var keep = await _api.ReadDbAsync(db => db.RolePermissions.Where(rp => rp.RoleId == roleId).Select(rp => rp.PermissionId).ToListAsync());
            await shop.Admin.PutAsync<RoleDto>($"/api/Roles/{roleId}", new UpdateRoleDto
            {
                Id = roleId, Name = "cashier", PermissionIds = keep.Where(id => id != createId).Append(deleteId).ToList()
            });
            var changes = await LogAsync(shop, ActivityActions.PermissionChanged);
            var given = Assert.Single(changes, c => c.Summary == "Gave 'Sales.Delete' to role 'cashier'");
            Assert.Equal(("Role", roleId.ToString(), "admin"), (given.Entity, given.RecordId, given.UserName));
            Assert.Equal("Sales.Delete", Values(given.After)["Permission"].GetString());
            var taken = Assert.Single(changes, c => c.Summary == "Took 'Sales.Create' from role 'cashier'");
            Assert.Equal("Sales.Create", Values(taken.Before)["Permission"].GetString());
        }

        [Fact]
        public async Task Nobody_can_change_the_log_and_only_ActivityLog_View_can_read_it()
        {
            var shop = await CreateAsync(_api);
            var other = await CreateAsync(_api);
            Assert.Equal(HttpStatusCode.Forbidden, (await shop.Cashier.TryAsync(HttpMethod.Get, "/api/ActivityLog")).Status);

            // Each business sees its own entries only, and only its own users in the filter.
            var mine = await _api.ReadDbAsync(db => db.ActivityLogs.IgnoreQueryFilters().Where(l => l.TenantId == shop.TenantId).Select(l => l.Id).ToListAsync());
            var seen = (await shop.Admin.GetAsync<PagedResultDto<ActivityLogDto>>("/api/ActivityLog?pageSize=100")).Items.Select(l => l.Id).ToList();
            Assert.Equal(mine.OrderByDescending(i => i).ToList(), seen);
            var otherIds = await _api.ReadDbAsync(db => db.Users.IgnoreQueryFilters().Where(u => u.TenantId == other.TenantId).Select(u => u.Id).ToListAsync());
            Assert.DoesNotContain((await shop.Admin.GetAsync<ActivityLogFiltersDto>("/api/ActivityLog/filters")).Users, u => otherIds.Contains(u.Id));
            var any = (await LogAsync(shop)).First();
            foreach (var method in new[] { HttpMethod.Delete, HttpMethod.Put, HttpMethod.Post })
            {
                var status = (await shop.Admin.TryAsync(method, $"/api/ActivityLog/{any.Id}", new { })).Status;
                Assert.True(status is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed, $"{method}: {status}");
            }

            // Not even through the database context.
            await _api.UseDbAsync(async db =>
            {
                var row = await db.ActivityLogs.IgnoreQueryFilters().FirstAsync(l => l.Id == any.Id);
                row.Summary = "changed";
                await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            });
            await _api.UseDbAsync(async db =>
            {
                db.ActivityLogs.Remove(await db.ActivityLogs.IgnoreQueryFilters().FirstAsync(l => l.Id == any.Id));
                await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            });
            Assert.Equal(any.Summary, await _api.ReadDbAsync(db => db.ActivityLogs.IgnoreQueryFilters().Where(l => l.Id == any.Id).Select(l => l.Summary).FirstAsync()));

            // A cashier may throw away a held bill, not delete a completed one.
            var rice = await shop.AddProductAsync(price: 10);
            var sale = await shop.Cashier.PostAsync<SaleDto>("/api/Sales", Sale(shop.CashId, 10, Line(rice, 1, 10)));
            Assert.Equal(HttpStatusCode.Forbidden, (await shop.Cashier.TryAsync(HttpMethod.Delete, $"/api/Sales/{sale.Id}")).Status);
            Assert.Empty(await LogAsync(shop, ActivityActions.BillDeleted));
        }

        [Fact]
        public async Task Entries_older_than_the_setting_are_deleted()
        {
            var shop = await CreateAsync(_api);
            await _api.UseDbAsync(async db =>
            {
                foreach (var months in new[] { 13, 11, 5 })
                    db.ActivityLogs.Add(new ActivityLog { TenantId = shop.TenantId, Time = DateTime.Now.AddMonths(-months), Action = ActivityActions.Updated, Summary = $"old {months}" });
                await db.SaveChangesAsync();
            });

            using (var scope = _api.Services.CreateScope())
                await scope.ServiceProvider.GetRequiredService<IActivityLogService>().DeleteOldAsync();
            var left = (await LogAsync(shop, search: "old ")).Select(l => l.Summary).ToList();
            Assert.Equal(["old 5", "old 11"], left);

            // Reading the settings writes nothing; saving them adds them, with 12 months.
            var settings = await shop.Admin.GetAsync<CompanySettingsDto>("/api/CompanySettings");
            Assert.Equal(12, settings.ActivityLogMonths);
            Assert.Equal(0, await _api.ReadDbAsync(db => db.CompanySettings.IgnoreQueryFilters().CountAsync(c => c.TenantId == shop.TenantId)));
            await shop.Admin.PutAsync<CompanySettingsDto>("/api/CompanySettings", new UpdateCompanySettingsDto { CompanyName = "Shop", Currency = "PKR" });

            // The owner keeps 6 months.
            await shop.Admin.PutAsync<CompanySettingsDto>("/api/CompanySettings", new UpdateCompanySettingsDto
            {
                CompanyName = "Shop", Currency = "PKR", ActivityLogMonths = 6
            });
            using (var scope = _api.Services.CreateScope())
                await scope.ServiceProvider.GetRequiredService<IActivityLogService>().DeleteOldAsync();
            Assert.Equal(["old 5"], (await LogAsync(shop, search: "old ")).Select(l => l.Summary).ToList());

            // The change of the setting itself is in the log.
            Assert.Contains(await LogAsync(shop, ActivityActions.Updated), l => l.Summary!.Contains("Activity log months 12 → 6"));
        }
    }
}
