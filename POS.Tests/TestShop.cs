using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using POS.DTOs.Customers;
using POS.DTOs.Sales;
using POS.Entities.Catalog;
using POS.Entities.Common;
using POS.Entities.Customers;
using POS.Entities.Data;
using POS.Entities.Finance;
using POS.Entities.Identity;
using POS.Entities.Settings;
using POS.Entities.Tenancy;

namespace POS.Tests
{
    /// <summary>A new business with one shop, an admin and a cashier. Every test makes its own, so tests can't disturb each other.</summary>
    public sealed class TestShop
    {
        private const string Password = "Test-Pass-123!";

        private readonly PosApi _api;
        private int _categoryId, _unitId;

        private TestShop(PosApi api) => _api = api;

        public int TenantId { get; private set; }
        public int ShopId { get; private set; }
        public int CashId { get; private set; }
        public int CardId { get; private set; }
        public int CreditId { get; private set; }
        public int ExpenseCategoryId { get; private set; }
        public ApiUser Admin { get; private set; } = default!;
        public ApiUser Cashier { get; private set; } = default!;

        public static DateTime Today => DateTime.SpecifyKind(DateTime.Today, DateTimeKind.Utc); // what the browser sends

        public static async Task<TestShop> CreateAsync(PosApi api)
        {
            var result = new TestShop(api);
            await api.UseDbAsync(result.SaveAsync);
            result.Admin = await ApiUser.LoginAsync(api, result.TenantId, "admin", Password);
            result.Cashier = await ApiUser.LoginAsync(api, result.TenantId, "cashier", Password);
            return result;
        }

        private async Task SaveAsync(ApplicationDbContext db)
        {
            var code = Guid.NewGuid().ToString("N")[..12];
            var tenant = new Tenant
            {
                Code = code, Slug = code, BusinessName = code, OwnerName = "Owner", ContactNo = "0300",
                SubscriptionStatus = SubscriptionStatus.Active, SubscriptionEndDate = DateTime.Today.AddYears(1), MaxShops = 5
            };
            db.Tenants.Add(tenant);
            await db.SaveChangesAsync();
            TenantId = tenant.Id;

            var shop = new Shop { TenantId = TenantId, Code = "S1", Name = "Main", IsMainBranch = true, InvoicePrefix = "INV" };
            db.Shops.Add(shop);
            var cash = new PaymentMethod { TenantId = TenantId, Name = "Cash", IsCash = true };
            var card = new PaymentMethod { TenantId = TenantId, Name = "Card" };
            var credit = new PaymentMethod { TenantId = TenantId, Name = "Credit" };
            db.PaymentMethods.AddRange(cash, card, credit);
            var category = new Category { TenantId = TenantId, Name = "General" };
            db.Categories.Add(category);
            var unit = new Unit { TenantId = TenantId, Name = "Piece", ShortName = "pc" };
            db.Units.Add(unit);
            var expenseCategory = new ExpenseCategory { TenantId = TenantId, Name = "Misc" };
            db.ExpenseCategories.Add(expenseCategory);

            var permissions = await db.Permissions.ToListAsync();
            var admin = AddUser(db, "admin", permissions.Where(p => !PlatformPermissions.IsPlatformOnly(p.Name)));
            var cashier = AddUser(db, "cashier", permissions.Where(p => p.Name is "Sales.Create" or "Register.Use" or "Customers.Create" or "CustomerCredits.Create"));
            await db.SaveChangesAsync();

            (ShopId, CashId, CardId, CreditId) = (shop.Id, cash.Id, card.Id, credit.Id);
            (_categoryId, _unitId, ExpenseCategoryId) = (category.Id, unit.Id, expenseCategory.Id);
            foreach (var user in new[] { admin, cashier })
                db.UserShops.Add(new UserShop { UserId = user.Id, ShopId = ShopId, IsDefault = true });
            await db.SaveChangesAsync();
        }

        private User AddUser(ApplicationDbContext db, string name, IEnumerable<Permission> permissions)
        {
            var role = new Role { TenantId = TenantId, Name = name };
            var user = new User
            {
                TenantId = TenantId, UserName = name, FullName = name, PasswordHash = BCrypt.Net.BCrypt.HashPassword(Password, workFactor: 4)
            };
            db.Roles.Add(role);
            db.Users.Add(user);
            foreach (var permission in permissions)
                db.RolePermissions.Add(new RolePermission { Role = role, PermissionId = permission.Id });
            db.UserRoles.Add(new UserRole { User = user, Role = role });
            return user;
        }

        public async Task<int> AddProductAsync(decimal price, decimal cost = 0, decimal stock = 1000, string? name = null, string? barcode = null)
        {
            var product = new Product
            {
                TenantId = TenantId, ProductCode = "P-" + Guid.NewGuid().ToString("N")[..10], Name = name ?? "Product " + Guid.NewGuid().ToString("N")[..6],
                CategoryId = _categoryId, UnitId = _unitId, PurchasePrice = cost, SalePrice = price
            };
            if (barcode != null) product.Barcodes.Add(new ProductBarcode { TenantId = TenantId, Barcode = barcode, IsPrimary = true });
            await _api.UseDbAsync(async db =>
            {
                db.Products.Add(product);
                await db.SaveChangesAsync();
                db.StockTransactions.Add(new StockTransaction
                {
                    TenantId = TenantId, ShopId = ShopId, ProductId = product.Id, QuantityIn = stock,
                    TransactionType = POS.DTOs.Common.StockTransactionType.PURCHASE, ReferenceType = "Purchase", TransactionDate = DateTime.Today
                });
                await db.SaveChangesAsync();
            });
            return product.Id;
        }

        public async Task<int> AddCustomerAsync(decimal creditLimit = 0)
        {
            var customer = new Customer { TenantId = TenantId, Name = "Customer " + Guid.NewGuid().ToString("N")[..6], CreditLimit = creditLimit };
            await _api.UseDbAsync(async db =>
            {
                db.Customers.Add(customer);
                await db.SaveChangesAsync();
            });
            return customer.Id;
        }

        public Task<decimal> StockOfAsync(int productId) => _api.ReadDbAsync(db => db.StockTransactions.IgnoreQueryFilters()
            .Where(t => t.ProductId == productId && t.IsActive)
            .SumAsync(t => t.QuantityIn - t.QuantityOut));

        public async Task<decimal> BalanceOfAsync(int customerId) =>
            (await Admin.GetAsync<CustomerDto>($"/api/Customers/{customerId}")).CurrentBalance;

        public static CreateSaleDetailDto Line(int productId, decimal quantity, decimal price) =>
            new() { ProductId = productId, Quantity = quantity, SalePrice = price };

        public static CreateSaleDto Sale(int paymentMethodId, decimal paid, params CreateSaleDetailDto[] lines) => new()
        {
            SaleDate = Today, PaymentMethodId = paymentMethodId, PaidAmount = paid, Items = lines.ToList()
        };

        public CreateSaleReturnDto Return(int saleId, int productId, decimal quantity) => new()
        {
            SaleId = saleId, ReturnDate = Today, RefundMethodId = CashId,
            Items = [new CreateSaleReturnDetailDto { ProductId = productId, Quantity = quantity }]
        };
    }

    public sealed class ApiUser
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
        private readonly HttpClient _client;

        private ApiUser(HttpClient client) => _client = client;

        public static async Task<ApiUser> LoginAsync(PosApi api, int tenantId, string userName, string password)
        {
            var client = api.CreateClient();
            var response = await client.PostAsJsonAsync("/api/Auth/login", new { tenantId, userName, password });
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

            var answer = await response.Content.ReadFromJsonAsync<JsonElement>();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", answer.GetProperty("token").GetString());
            return new ApiUser(client);
        }

        public Task<T> GetAsync<T>(string url) => SendAsync<T>(HttpMethod.Get, url, null);
        public Task<T> PostAsync<T>(string url, object? body = null) => SendAsync<T>(HttpMethod.Post, url, body);
        public Task<T> PutAsync<T>(string url, object body) => SendAsync<T>(HttpMethod.Put, url, body);

        public static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Json)!;

        public async Task<byte[]> GetBytesAsync(string url)
        {
            using var response = await _client.GetAsync(url);
            Assert.True(response.IsSuccessStatusCode, $"GET {url} answered {(int)response.StatusCode}");
            return await response.Content.ReadAsByteArrayAsync();
        }

        /// <summary>Sends a file as a form, as the browser does.</summary>
        public async Task<(HttpStatusCode Status, string Text)> UploadAsync(string url, byte[] file, bool createMissing = false, string fileName = "products.xlsx")
        {
            using var form = new MultipartFormDataContent();
            var content = new ByteArrayContent(file);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
            form.Add(content, "file", fileName);
            form.Add(new StringContent(createMissing ? "true" : "false"), "createMissing");
            using var response = await _client.PostAsync(url, form);
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        /// <summary>Only the status and the text, for calls that are expected to fail.</summary>
        public async Task<(HttpStatusCode Status, string Text)> TryAsync(HttpMethod method, string url, object? body = null)
        {
            using var request = new HttpRequestMessage(method, url);
            if (body != null) request.Content = JsonContent.Create(body, body.GetType(), options: Json);
            using var response = await _client.SendAsync(request);
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        private async Task<T> SendAsync<T>(HttpMethod method, string url, object? body)
        {
            var (status, text) = await TryAsync(method, url, body);
            Assert.True((int)status is >= 200 and < 300, $"{method} {url} answered {(int)status}: {text}");
            return JsonSerializer.Deserialize<T>(text, Json)!;
        }
    }
}
