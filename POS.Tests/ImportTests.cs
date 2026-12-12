using System.Diagnostics;
using System.Net;
using Microsoft.EntityFrameworkCore;
using POS.DTOs.Catalog;
using POS.Entities.Services.Catalog.Import;
using static POS.Tests.TestShop;

namespace POS.Tests
{
    [Collection(ApiCollection.Name)]
    public class ImportTests
    {
        private const string Url = "/api/Products/import";
        private static readonly string[] Headers =
            ["name", "code", "barcode", "category", "brand", "unit", "purchase price", "sale price", "minimum stock", "opening stock", "batch", "expiry"];

        private readonly PosApi _api;
        public ImportTests(PosApi api) => _api = api;

        private static byte[] File(IEnumerable<object?[]> rows)
        {
            var sheet = new XlsxSheet { Name = "Products", Headers = Headers };
            sheet.Rows.AddRange(rows);
            return XlsxWriter.Write(sheet);
        }

        private static ProductImportPreviewDto Preview(string json) => ApiUser.Read<ProductImportPreviewDto>(json);

        [Fact]
        public async Task Two_thousand_products_with_three_wrong_rows_save_nothing_until_they_are_fixed()
        {
            var shop = await CreateAsync(_api);
            await shop.AddProductAsync(price: 900, name: "Rice 5kg", barcode: "8960000000001");
            var expiry = new DateTime(2027, 6, 30);

            object?[] Row(int i) =>
            [
                $"Item {i:D4}", null, $"8970{i:D9}", "General", null, "Piece", 10 + i % 7, 25.5m, 5,
                i % 10 == 0 ? 0 : i % 50 + 1, i < 100 ? $"B{i}" : null, i < 100 ? expiry : null
            ];
            var rows = Enumerable.Range(0, 2000).Select(Row).ToList();
            rows[10] = [.. rows[10]]; rows[10][2] = "8960000000001";          // barcode of Rice 5kg
            rows[500] = [.. rows[500]]; rows[500][7] = "abc";                // not a price
            rows[1999] = [.. rows[1999]]; rows[1999][3] = "Toys";            // no such category

            var watch = Stopwatch.StartNew();
            var (status, text) = await shop.Admin.UploadAsync(Url + "/preview", File(rows));
            Assert.True(status == HttpStatusCode.OK, text);
            var preview = Preview(text);
            Console.WriteLine($"      preview of 2,000 rows: {watch.ElapsedMilliseconds} ms");

            Assert.Equal(2000, preview.TotalRows);
            Assert.Equal(3, preview.WrongCount);
            Assert.Equal(1997, preview.NewCount);
            Assert.False(preview.CanImport);
            var wrong = preview.Rows.Where(r => r.Status == ProductImportStatus.Wrong).ToList();
            Assert.Equal(new[] { 12, 502, 2001 }, wrong.Select(r => r.RowNo));
            Assert.Equal("Barcode 8960000000001 is already used by Rice 5kg.", Assert.Single(wrong[0].Problems));
            Assert.Equal("Sale price 'abc' is not a number.", Assert.Single(wrong[1].Problems));
            Assert.Contains("Category 'Toys' does not exist", Assert.Single(wrong[2].Problems));
            Assert.Equal(new[] { "Toys" }, preview.MissingCategories);

            (status, text) = await shop.Admin.UploadAsync(Url, File(rows));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
            Assert.Equal(3, Preview(text).WrongCount);
            Assert.Equal(1, await _api.ReadDbAsync(db => db.Products.IgnoreQueryFilters().CountAsync(p => p.TenantId == shop.TenantId)));
            Assert.False(await _api.ReadDbAsync(db => db.StockAdjustments.IgnoreQueryFilters().AnyAsync(a => a.ShopId == shop.ShopId)));

            rows[10][2] = "8970999999999";
            rows[500][7] = 30;
            rows[1999][3] = "General";
            watch.Restart();
            (status, text) = await shop.Admin.UploadAsync(Url, File(rows));
            Assert.True(status == HttpStatusCode.OK, text);
            var result = ApiUser.Read<ProductImportResultDto>(text);
            Console.WriteLine($"      import of 2,000 rows: {watch.ElapsedMilliseconds} ms");

            Assert.Equal(2000, result.Created);
            Assert.Equal(1800, result.StockLines); // every tenth row has 0 on the shelf
            var saved = await _api.ReadDbAsync(db => db.Products.IgnoreQueryFilters()
                .Where(p => p.TenantId == shop.TenantId && p.Name.StartsWith("Item "))
                .Select(p => new { p.Id, p.Name, p.ProductCode, p.SalePrice, p.TrackBatch, Barcode = p.Barcodes.Select(b => b.Barcode).Single() })
                .ToListAsync());
            Assert.Equal(2000, saved.Count);
            Assert.Equal(2000, saved.Select(p => p.ProductCode).Distinct().Count());
            Assert.Equal(100, saved.Count(p => p.TrackBatch));

            var stock = await _api.ReadDbAsync(db => db.StockTransactions.IgnoreQueryFilters()
                .Where(t => t.ShopId == shop.ShopId && t.IsActive).GroupBy(t => t.ProductId)
                .Select(g => new { g.Key, Qty = g.Sum(t => t.QuantityIn - t.QuantityOut), Batches = g.Count(t => t.BatchId != null) })
                .ToDictionaryAsync(x => x.Key));
            foreach (var p in saved)
            {
                var i = int.Parse(p.Name[5..]);
                var expected = i % 10 == 0 ? 0 : i % 50 + 1;
                Assert.Equal(expected, stock.TryGetValue(p.Id, out var s) ? s.Qty : 0);
                if (i < 100 && expected > 0) Assert.Equal(1, s!.Batches);
            }

            var adjustment = await _api.ReadDbAsync(db => db.StockAdjustments.IgnoreQueryFilters()
                .Where(a => a.ShopId == shop.ShopId).Select(a => new { a.Reason, Lines = a.StockAdjustmentDetails.Count }).SingleAsync());
            Assert.Equal(ProductImportService.StockReason, adjustment.Reason);
            Assert.Equal(1800, adjustment.Lines);

            // The same file again changes nothing.
            (status, text) = await shop.Admin.UploadAsync(Url + "/preview", File(rows));
            Assert.Equal(2000, Preview(text).UnchangedCount);
        }

        [Fact]
        public async Task The_template_with_my_products_comes_back_as_changes()
        {
            var shop = await CreateAsync(_api);
            var rice = await shop.AddProductAsync(price: 100, cost: 80, stock: 1000, name: "Rice", barcode: "1111");
            await shop.AddProductAsync(price: 50, stock: 7, name: "Tea");

            var template = await shop.Admin.GetBytesAsync(Url + "/template?withProducts=true");
            var rows = XlsxReader.ReadFirstSheet(new MemoryStream(template));
            Assert.Equal(Headers, Enumerable.Range(0, 12).Select(i => rows[0][i]));
            Assert.Equal(3, rows.Count);
            var riceRow = rows.Single(r => r[0] == "Rice");
            Assert.Equal("1111", riceRow[2]);

            var edited = rows.Skip(1).Select(r => Enumerable.Range(0, 12).Select(i => (object?)r[i]).ToArray()).ToList();
            var riceLine = edited.Single(r => (string?)r[0] == "Rice");
            riceLine[7] = 120m;  // sale price
            riceLine[9] = 40m;   // opening stock: 960 less than now
            riceLine[2] = "2222"; // a second barcode

            var (status, text) = await shop.Admin.UploadAsync(Url + "/preview", File(edited));
            var preview = Preview(text);
            Assert.True(status == HttpStatusCode.OK, text);
            Assert.Equal(1, preview.ChangedCount);
            Assert.Equal(1, preview.UnchangedCount);
            Assert.Equal(new[] { "sale price 100 → 120", "barcode 2222 added", "stock 1000 → 40" },
                preview.Rows.Single(r => r.Name == "Rice").Changes);

            (status, text) = await shop.Admin.UploadAsync(Url, File(edited));
            Assert.True(status == HttpStatusCode.OK, text);
            var result = ApiUser.Read<ProductImportResultDto>(text);
            Assert.Equal(1, result.Updated);
            Assert.Equal(1, result.Unchanged);
            Assert.Equal(40m, await shop.StockOfAsync(rice));
            var product = await _api.ReadDbAsync(db => db.Products.IgnoreQueryFilters().Include(p => p.Barcodes).SingleAsync(p => p.Id == rice));
            Assert.Equal(120m, product.SalePrice);
            Assert.Equal(new[] { "1111", "2222" }, product.Barcodes.Select(b => b.Barcode).Order());
        }

        [Fact]
        public async Task Missing_categories_are_made_only_when_ticked_and_a_product_can_have_more_batches()
        {
            var shop = await CreateAsync(_api);
            var rows = new List<object?[]>
            {
                new object?[] { "Cough syrup", null, null, "Medicine", "Acme", "bottle", 80, 120, 2, 10, "A1", new DateTime(2027, 1, 31) },
                new object?[] { "Cough syrup", null, null, null, null, null, null, null, null, 5, "A2", "31/03/2027" },
                new object?[] { "Plain tea", null, null, "General", null, "Piece", 10, 15, null, 3, null, null }
            };

            var (status, text) = await shop.Admin.UploadAsync(Url + "/preview", File(rows));
            var preview = Preview(text);
            Assert.Equal(1, preview.WrongCount);
            Assert.Equal(new[] { "Medicine" }, preview.MissingCategories);
            Assert.Equal(new[] { "Acme" }, preview.MissingBrands);
            Assert.Equal(new[] { "bottle" }, preview.MissingUnits);
            Assert.Equal(3, preview.Rows[0].Problems.Count);

            (status, text) = await shop.Admin.UploadAsync(Url + "/preview", File(rows), createMissing: true);
            preview = Preview(text);
            Assert.True(preview.CanImport, text);
            Assert.Equal(3, preview.NewCount);

            (status, text) = await shop.Admin.UploadAsync(Url, File(rows), createMissing: true);
            Assert.True(status == HttpStatusCode.OK, text);
            var result = ApiUser.Read<ProductImportResultDto>(text);
            Assert.Equal((2, 1, 1, 1, 1), (result.Created, result.CategoriesCreated, result.BrandsCreated, result.UnitsCreated, result.Created - 1));

            var batches = await _api.ReadDbAsync(db => db.StockTransactions.IgnoreQueryFilters()
                .Where(t => t.ShopId == shop.ShopId && t.Batch != null)
                .Select(t => new { t.Batch!.BatchNo, t.Batch.ExpiryDate, t.QuantityIn }).OrderBy(t => t.BatchNo).ToListAsync());
            Assert.Equal(2, batches.Count);
            Assert.Equal(("A2", new DateTime(2027, 3, 31), 5m), (batches[1].BatchNo, batches[1].ExpiryDate, batches[1].QuantityIn));

            // Wrong batches: the same product twice without a batch, and a batch without stock.
            rows.Add(new object?[] { "Plain tea", null, null, null, null, null, null, null, null, 4, null, null });
            rows.Add(new object?[] { "Biscuit", null, null, "General", null, "Piece", 10, 15, null, null, "X", null });
            preview = Preview((await shop.Admin.UploadAsync(Url + "/preview", File(rows))).Text);
            Assert.Contains("A product can be on more rows only for different batches", preview.Rows[3].Problems[0]);
            Assert.Equal("Batch and expiry are only used together with opening stock.", preview.Rows[4].Problems.Single());
        }

        [Fact]
        public async Task Only_who_may_import_can_and_other_files_are_refused()
        {
            var shop = await CreateAsync(_api);
            Assert.Equal(HttpStatusCode.Forbidden, (await shop.Cashier.TryAsync(HttpMethod.Get, Url + "/template")).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await shop.Cashier.UploadAsync(Url + "/preview", File([]))).Status);

            var (status, text) = await shop.Admin.UploadAsync(Url + "/preview", "name,price\nRice,10"u8.ToArray(), fileName: "products.csv");
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Contains("not an Excel .xlsx file", text);

            var noName = new XlsxSheet { Name = "x", Headers = ["product title", "price"] };
            noName.Rows.Add(["Rice", 10]);
            (status, text) = await shop.Admin.UploadAsync(Url + "/preview", XlsxWriter.Write(noName));
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Contains("'name' was not found", text);
        }
    }
}
