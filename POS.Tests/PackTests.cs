using System.Net;
using Microsoft.EntityFrameworkCore;
using POS.DTOs.Catalog;
using POS.DTOs.Purchasing;
using POS.DTOs.Reports;
using POS.DTOs.Sales;
using POS.Entities.Purchasing;
using static POS.Tests.TestShop;

namespace POS.Tests
{
    [Collection(ApiCollection.Name)]
    public class PackTests
    {
        private readonly PosApi _api;
        public PackTests(PosApi api) => _api = api;

        /// <summary>A product sold by the piece at 50, and in cartons of 24 at 1,150.</summary>
        private async Task<(TestShop Shop, int Product, int Carton, int Supplier)> SetUpAsync(string? cartonBarcode = null, decimal? cartonPrice = 1150)
        {
            var shop = await CreateAsync(_api);
            var product = await shop.AddProductAsync(price: 50, cost: 30, stock: 0, name: "Water 500ml");
            var dto = await shop.Admin.GetAsync<ProductDto>($"/api/Products/{product}");
            var saved = await shop.Admin.PutAsync<ProductDto>($"/api/Products/{product}", Update(dto,
                new ProductPackDto { Name = "Carton", PiecesPerPack = 24, Barcode = cartonBarcode, SalePrice = cartonPrice }));
            var supplier = new Supplier { TenantId = shop.TenantId, Name = "Supplier " + Guid.NewGuid().ToString("N")[..6] };
            await _api.UseDbAsync(async db => { db.Suppliers.Add(supplier); await db.SaveChangesAsync(); });
            return (shop, product, Assert.Single(saved.Packs).Id, supplier.Id);
        }

        private static UpdateProductDto Update(ProductDto p, params ProductPackDto[] packs) => new()
        {
            Id = p.Id, ProductCode = p.ProductCode, Name = p.Name, CategoryId = p.CategoryId, BrandId = p.BrandId, UnitId = p.UnitId,
            PurchasePrice = p.PurchasePrice, SalePrice = p.SalePrice, MinimumStock = p.MinimumStock,
            Barcodes = p.Barcodes, TrackBatch = p.TrackBatch, TrackExpiry = p.TrackExpiry, Packs = packs.ToList()
        };

        private static CreatePurchaseDto Purchase(int supplier, params CreatePurchaseDetailDto[] lines) =>
            new() { SupplierId = supplier, PurchaseDate = Today, Items = lines.ToList() };

        [Fact]
        public async Task Two_cartons_bought_one_carton_and_three_pieces_sold_three_pieces_returned()
        {
            var (shop, water, carton, supplier) = await SetUpAsync();

            var purchase = await shop.Admin.PostAsync<PurchaseDto>("/api/Purchases",
                Purchase(supplier, new CreatePurchaseDetailDto { ProductId = water, PackId = carton, Quantity = 2, PurchasePrice = 960 }));
            Assert.Equal(48m, await shop.StockOfAsync(water));
            var bought = Assert.Single(purchase.Items);
            Assert.Equal(("Carton", 24m, 1920m), (bought.PackName, bought.PiecesPerPack, bought.Total));

            var bill = Sale(shop.CashId, 1300, Line(water, 1, 1150), Line(water, 3, 50));
            bill.Items[0].PackId = carton;
            var sale = await shop.Cashier.PostAsync<SaleDto>("/api/Sales", bill); // the pack price is no price change
            Assert.Equal(21m, await shop.StockOfAsync(water));
            Assert.Equal(1300m, sale.GrandTotal);
            var cartonLine = sale.Items.Single(i => i.PackId == carton);
            Assert.Equal((1m, 24m, "Carton", 1150m), (cartonLine.Quantity, cartonLine.PiecesPerPack, cartonLine.PackName, cartonLine.Total));

            // Profit per piece: 27 pieces sold, each bought for 1,920 / 48 = 40.
            var url = $"/api/Reports/profit?fromDate={Today:yyyy-MM-dd}&toDate={Today:yyyy-MM-dd}";
            Assert.Equal(1300m - 27 * 40m, (await shop.Admin.GetAsync<ProfitSummaryReportDto>(url)).TotalGrossProfit);

            var lines = await shop.Admin.GetAsync<List<ReturnableLineDto>>($"/api/SaleReturns/returnable/{sale.Id}");
            var pieces = lines.Single(l => l.PackId == null);
            Assert.Equal("Carton", lines.Single(l => l.PackId == carton).PackName);
            var ret = shop.Return(sale.Id, water, 3);
            ret.Items[0].SaleDetailId = pieces.SaleDetailId;
            var returned = await shop.Admin.PostAsync<SaleReturnDto>("/api/SaleReturns", ret);
            Assert.Equal(150m, returned.RefundAmount);
            Assert.Equal(24m, await shop.StockOfAsync(water));

            // The carton comes back as 24 pieces, even after the carton was changed to 12.
            var product = await shop.Admin.GetAsync<ProductDto>($"/api/Products/{water}");
            await shop.Admin.PutAsync<ProductDto>($"/api/Products/{water}", Update(product,
                new ProductPackDto { Id = carton, Name = "Carton", PiecesPerPack = 12, SalePrice = 575 }));
            Assert.Equal(24m, (await shop.Admin.GetAsync<SaleDto>($"/api/Sales/{sale.Id}")).Items.Single(i => i.PackId == carton).PiecesPerPack);
            var back = shop.Return(sale.Id, water, 1);
            back.Items[0].SaleDetailId = cartonLine.Id;
            Assert.Equal(1150m, (await shop.Admin.PostAsync<SaleReturnDto>("/api/SaleReturns", back)).RefundAmount);
            Assert.Equal(48m, await shop.StockOfAsync(water));
        }

        [Fact]
        public async Task More_pieces_than_in_stock_cannot_be_sold_even_as_packs()
        {
            var (shop, water, carton, supplier) = await SetUpAsync();
            await shop.Admin.PostAsync<PurchaseDto>("/api/Purchases",
                Purchase(supplier, new CreatePurchaseDetailDto { ProductId = water, Quantity = 30, PurchasePrice = 40 }));

            var bill = Sale(shop.CashId, 1250, Line(water, 1, 1150), Line(water, 7, 50));
            bill.Items[0].PackId = carton;
            var (status, text) = await shop.Admin.TryAsync(HttpMethod.Post, "/api/Sales", bill);

            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Contains("Available: 30, Requested: 31", text);
            Assert.Equal(30m, await shop.StockOfAsync(water));
        }

        [Fact]
        public async Task A_cashier_cannot_change_the_pack_price_and_a_pack_belongs_to_its_product()
        {
            var (shop, water, carton, supplier) = await SetUpAsync(cartonPrice: null); // 24 x 50 = 1,200
            await shop.Admin.PostAsync<PurchaseDto>("/api/Purchases",
                Purchase(supplier, new CreatePurchaseDetailDto { ProductId = water, PackId = carton, Quantity = 3, PurchasePrice = 900 }));

            var atPiecePrice = Sale(shop.CashId, 1200, Line(water, 1, 1200));
            atPiecePrice.Items[0].PackId = carton;
            await shop.Cashier.PostAsync<SaleDto>("/api/Sales", atPiecePrice);

            var cheaper = Sale(shop.CashId, 1100, Line(water, 1, 1100));
            cheaper.Items[0].PackId = carton;
            var (status, text) = await shop.Cashier.TryAsync(HttpMethod.Post, "/api/Sales", cheaper);
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Contains("Water 500ml (Carton)' (1200.00)", text);

            var other = await shop.AddProductAsync(price: 10);
            var wrong = Sale(shop.CashId, 10, Line(other, 1, 10));
            wrong.Items[0].PackId = carton;
            (status, text) = await shop.Admin.TryAsync(HttpMethod.Post, "/api/Sales", wrong);
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Contains("belongs to another product", text);
            Assert.Equal(48m, await shop.StockOfAsync(water));
        }

        [Fact]
        public async Task A_held_bill_and_a_purchase_return_count_in_pieces()
        {
            var (shop, water, carton, supplier) = await SetUpAsync();
            var purchase = await shop.Admin.PostAsync<PurchaseDto>("/api/Purchases",
                Purchase(supplier, new CreatePurchaseDetailDto { ProductId = water, PackId = carton, Quantity = 2, PurchasePrice = 960 }));

            var held = Sale(shop.CashId, 0, Line(water, 1, 1150));
            held.Items[0].PackId = carton;
            held.IsHeld = true;
            var parked = await shop.Admin.PostAsync<SaleDto>("/api/Sales", held);
            Assert.Equal((carton, 24m), (parked.Items[0].PackId, parked.Items[0].PiecesPerPack));
            Assert.Equal(48m, await shop.StockOfAsync(water));

            CreatePurchaseReturnDto Back(params CreatePurchaseReturnDetailDto[] lines) =>
                new() { SupplierId = supplier, PurchaseId = purchase.Id, ReturnDate = Today, Items = lines.ToList() };
            var tooMany = Back(
                new CreatePurchaseReturnDetailDto { ProductId = water, PackId = carton, Quantity = 1, PurchasePrice = 960, Total = 960 },
                new CreatePurchaseReturnDetailDto { ProductId = water, Quantity = 25, PurchasePrice = 40, Total = 1000 });
            var (status, text) = await shop.Admin.TryAsync(HttpMethod.Post, "/api/PurchaseReturns", tooMany);
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Contains("Cannot return 49 pieces", text);

            tooMany.Items[1].Quantity = 5;
            tooMany.Items[1].Total = 200;
            await shop.Admin.PostAsync<PurchaseReturnDto>("/api/PurchaseReturns", tooMany);
            Assert.Equal(19m, await shop.StockOfAsync(water));
        }

        [Fact]
        public async Task A_carton_from_two_batches_is_split_in_pieces_and_adds_up()
        {
            var (shop, water, carton, supplier) = await SetUpAsync();
            var dto = await shop.Admin.GetAsync<ProductDto>($"/api/Products/{water}");
            var update = Update(dto, dto.Packs.ToArray());
            update.TrackBatch = true;
            await shop.Admin.PutAsync<ProductDto>($"/api/Products/{water}", update);
            await shop.Admin.PostAsync<PurchaseDto>("/api/Purchases", Purchase(supplier,
                new CreatePurchaseDetailDto { ProductId = water, Quantity = 10, PurchasePrice = 40, BatchNo = "A" },
                new CreatePurchaseDetailDto { ProductId = water, PackId = carton, Quantity = 1, PurchasePrice = 960, BatchNo = "B" }));

            var bill = Sale(shop.CashId, 1150, Line(water, 1, 1150));
            bill.Items[0].PackId = carton;
            bill.Items[0].DiscountValue = 10;
            var sale = await shop.Admin.PostAsync<SaleDto>("/api/Sales", bill);

            Assert.Equal(10m, await shop.StockOfAsync(water));
            Assert.Equal(new[] { 10m, 14m }, sale.Items.Select(i => i.Quantity * i.PiecesPerPack).Order());
            Assert.Equal(1140m, sale.Items.Sum(i => i.Total));
            Assert.Equal(1140m, sale.GrandTotal);
        }

        [Fact]
        public async Task Pack_barcodes_are_unique_among_all_barcodes()
        {
            var (shop, water, _, _) = await SetUpAsync(cartonBarcode: "CTN-777");
            var other = await shop.AddProductAsync(price: 10, barcode: "PC-1");
            var dto = await shop.Admin.GetAsync<ProductDto>($"/api/Products/{other}");

            var taken = Update(dto, new ProductPackDto { Name = "Box", PiecesPerPack = 6, Barcode = "CTN-777" });
            Assert.Contains("CTN-777", (await shop.Admin.TryAsync(HttpMethod.Put, $"/api/Products/{other}", taken)).Text);

            dto.Barcodes = ["CTN-777"];
            Assert.Contains("CTN-777", (await shop.Admin.TryAsync(HttpMethod.Put, $"/api/Products/{other}", Update(dto))).Text);

            var bad = Update(dto, new ProductPackDto { Name = "Box", PiecesPerPack = 1 });
            bad.Barcodes = ["PC-1"];
            Assert.Contains("whole number of 2 or more", (await shop.Admin.TryAsync(HttpMethod.Put, $"/api/Products/{other}", bad)).Text);
        }
    }
}
