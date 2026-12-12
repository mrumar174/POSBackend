using System.Globalization;
using Microsoft.EntityFrameworkCore;
using POS.DTOs.Catalog;
using POS.DTOs.Common;
using POS.Entities.Catalog;
using POS.Entities.Common;
using POS.Entities.Data;
using POS.Entities.Entities.Catalog;
using POS.Entities.Inventory;
using POS.Entities.IServices;
using POS.Entities.IServices.Catalog;

namespace POS.Entities.Services.Catalog.Import
{
    /// <summary>The file has wrong rows, so nothing was saved. The preview says which and why.</summary>
    public class ProductImportRejectedException(ProductImportPreviewDto preview)
        : Exception($"{preview.WrongCount} row(s) are wrong. Nothing was saved.")
    {
        public ProductImportPreviewDto Preview { get; } = preview;
    }

    /// <summary>
    /// Products from Excel. One row per product, or per batch of a product. A row is matched to a product by its
    /// code, otherwise by its name; a match is updated, anything else is added. "opening stock" is what is on the
    /// shelf of the current shop now: the stock is set to it with one stock adjustment.
    /// </summary>
    public class ProductImportService : IProductImportService
    {
        public const string StockReason = "Opening stock (Excel import)";
        private const int NameMax = 200, CodeMax = 50, BarcodeMax = 50, LookupMax = 100, BatchMax = 50;
        private const decimal NumberMax = 9_999_999_999m;

        private sealed record Column(string Key, string Needed, string Help, double Width, params string[] Aliases);

        private static readonly Column[] Columns =
        [
            new("name", "For a new product", "The product name.", 32, "productname", "product"),
            new("code", "No", "Leave empty for a new product: it gets the next code (PRO-00001...). Fill it to update that product.", 13, "productcode"),
            new("barcode", "No", "One barcode. It is added to the product's barcodes. Format the column as Text, so long barcodes keep their digits.", 18, "barcodes"),
            new("category", "For a new product", "The category name.", 16),
            new("brand", "No", "The brand name.", 14),
            new("unit", "For a new product", "The unit name or short name, for example Piece or pc.", 10, "uom"),
            new("purchase price", "No", "Cost of one unit. 0 when empty.", 14, "costprice", "cost"),
            new("sale price", "For a new product", "Price of one unit.", 12, "price", "salesprice", "retailprice"),
            new("minimum stock", "No", "Low stock warning level. 0 when empty.", 15, "minstock", "reorderlevel"),
            new("opening stock", "No", "The quantity on the shelf of this shop now. The stock is set to it. Leave empty to keep the stock as it is.", 15, "stock", "quantity", "qty"),
            new("batch", "Only with opening stock", "Batch number of the stock on this row.", 12, "batchno", "batchnumber"),
            new("expiry", "Only with opening stock", "Expiry date of the stock on this row, for example 2027-03-31.", 12, "expirydate", "exp")
        ];

        private readonly ApplicationDbContext _db;
        private readonly ICurrentUserService _currentUser;
        private readonly IShopLock _shopLock;

        public ProductImportService(ApplicationDbContext db, ICurrentUserService currentUser, IShopLock shopLock)
        {
            _db = db;
            _currentUser = currentUser;
            _shopLock = shopLock;
        }

        // =====================================================================
        // Template
        // =====================================================================

        public async Task<byte[]> TemplateAsync(bool withProducts)
        {
            var products = new XlsxSheet
            {
                Name = "Products",
                Headers = Columns.Select(c => c.Key).ToList(),
                Widths = Columns.Select(c => c.Width).ToList()
            };

            if (withProducts)
            {
                var rows = await _db.Products.AsNoTracking()
                    .OrderBy(p => p.ProductCode)
                    .Select(p => new
                    {
                        p.Name, p.ProductCode,
                        Barcode = p.Barcodes.Where(b => b.IsActive).OrderByDescending(b => b.IsPrimary).Select(b => b.Barcode).FirstOrDefault(),
                        Category = p.Category.Name, Brand = p.Brand != null ? p.Brand.Name : null, Unit = p.Unit.Name,
                        p.PurchasePrice, p.SalePrice, p.MinimumStock
                    })
                    .ToListAsync();
                foreach (var p in rows)
                    products.Rows.Add([p.Name, p.ProductCode, p.Barcode, p.Category, p.Brand, p.Unit, p.PurchasePrice, p.SalePrice, p.MinimumStock, null, null, null]);
            }

            var help = new XlsxSheet { Name = "Help", Headers = ["column", "needed", "what to write"], Widths = [16, 22, 90] };
            foreach (var c in Columns) help.Rows.Add([c.Key, c.Needed, c.Help]);
            help.Rows.Add([null, null, null]);
            foreach (var note in new[]
            {
                "Fill the Products sheet, one row per product. Keep the first row as it is.",
                "A product can be on more rows only for different batches or expiry dates of its stock.",
                "A row is matched to a product by its code, otherwise by its name. A match is updated, anything else is added.",
                "Empty cells of an existing product keep what the product has now.",
                "Nothing is saved until every row is correct. The preview lists each wrong row and why."
            })
                help.Rows.Add([null, null, note]);

            return XlsxWriter.Write(products, help);
        }

        // =====================================================================
        // Preview and import
        // =====================================================================

        public async Task<ProductImportPreviewDto> PreviewAsync(Stream file, bool createMissing)
        {
            var rows = XlsxReader.ReadFirstSheet(file);
            var shopId = _currentUser.ShopId ?? throw new InvalidOperationException("No shop selected.");
            return (await PlanAsync(rows, createMissing, shopId)).Preview;
        }

        public async Task<ProductImportResultDto> ImportAsync(Stream file, bool createMissing, string? fileName)
        {
            var rows = XlsxReader.ReadFirstSheet(file);
            var shopId = _currentUser.ShopId ?? throw new InvalidOperationException("No shop selected.");

            await using var transaction = await _db.Database.BeginTransactionAsync();
            await _shopLock.AcquireAsync(shopId);

            // Checked again inside the lock: a sale or another import may have changed things since the preview.
            var plan = await PlanAsync(rows, createMissing, shopId);
            if (!plan.Preview.CanImport)
            {
                if (plan.Preview.WrongCount > 0) throw new ProductImportRejectedException(plan.Preview);
                throw new InvalidOperationException(plan.Preview.Message ?? "There is nothing to import.");
            }

            var result = await SaveAsync(plan, shopId, fileName);
            await transaction.CommitAsync();
            return result;
        }

        // ---------------------------------------------------------------------

        private sealed class Line
        {
            public int RowNo;
            public string? Name, Code, Barcode, Category, Brand, Unit, Batch;
            public decimal? Purchase, Sale, MinStock, Stock;
            public DateTime? Expiry;
            public readonly List<string> Problems = new();
            public readonly List<string> Changes = new();
            public Group Group = default!;
            public decimal SystemStock;
            public ProductBatch? ExistingBatch;
        }

        private sealed class Group
        {
            public readonly List<Line> Lines = new();
            public Product? Existing;
            public bool TrackBatch, TrackExpiry;
            public Line First => Lines[0];
            public Category? Category; public string? NewCategory;
            public Brand? Brand; public string? NewBrand;
            public Unit? Unit; public string? NewUnit;
            public bool ChangesProduct;
        }

        private sealed class Plan
        {
            public required ProductImportPreviewDto Preview;
            public required List<Group> Groups;
            public required Lookups Data;
        }

        private sealed class Lookups
        {
            public required List<Product> Products;                    // active, tracked, with barcodes
            public required Dictionary<int, string> NameOf;            // every product of the tenant, also deleted
            public required HashSet<string> AllCodes;                  // also deleted: the unique index counts them
            public required Dictionary<string, int> BarcodeOwner;
            public required Dictionary<string, Category> Categories;
            public required Dictionary<string, Brand> Brands;
            public required Dictionary<string, Unit> Units;            // by name and by short name
            public required Dictionary<int, decimal> Stock;
            public required Dictionary<int, decimal> BatchStock;
            public required List<ProductBatch> Batches;
        }

        private async Task<Lookups> LoadAsync(int shopId)
        {
            var tenantId = _currentUser.TenantId;
            var products = await _db.Products.Include(p => p.Barcodes).ToListAsync();
            var all = await _db.Products.IgnoreQueryFilters().Where(p => p.TenantId == tenantId)
                .Select(p => new { p.Id, p.Name, p.ProductCode }).ToListAsync();
            var barcodes = await _db.ProductBarcodes.Select(b => new { b.Barcode, b.ProductId }).ToListAsync();
            barcodes.AddRange(await _db.ProductPacks.Where(k => k.Barcode != null).Select(k => new { Barcode = k.Barcode!, k.ProductId }).ToListAsync());
            var units = await _db.Units.ToListAsync();

            var unitLookup = new Dictionary<string, Unit>(StringComparer.OrdinalIgnoreCase);
            foreach (var u in units) unitLookup.TryAdd(u.ShortName.Trim(), u);
            foreach (var u in units) unitLookup[u.Name.Trim()] = u; // a name wins over another unit's short name

            return new Lookups
            {
                Products = products,
                NameOf = all.ToDictionary(p => p.Id, p => p.Name),
                AllCodes = all.Select(p => p.ProductCode.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase),
                BarcodeOwner = barcodes.GroupBy(b => b.Barcode.Trim(), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First().ProductId, StringComparer.OrdinalIgnoreCase),
                Categories = (await _db.Categories.ToListAsync()).GroupBy(c => c.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase),
                Brands = (await _db.Brands.ToListAsync()).GroupBy(b => b.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase),
                Units = unitLookup,
                Stock = await _db.StockTransactions.Where(t => t.ShopId == shopId)
                    .GroupBy(t => t.ProductId)
                    .Select(g => new { g.Key, Qty = g.Sum(t => t.QuantityIn - t.QuantityOut) })
                    .ToDictionaryAsync(x => x.Key, x => x.Qty),
                BatchStock = await _db.StockTransactions.Where(t => t.ShopId == shopId && t.BatchId != null)
                    .GroupBy(t => t.BatchId!.Value)
                    .Select(g => new { g.Key, Qty = g.Sum(t => t.QuantityIn - t.QuantityOut) })
                    .ToDictionaryAsync(x => x.Key, x => x.Qty),
                Batches = await _db.ProductBatches.Where(b => b.ShopId == shopId).ToListAsync()
            };
        }

        private async Task<Plan> PlanAsync(List<XlsxRow> rows, bool createMissing, int shopId)
        {
            var data = await LoadAsync(shopId);
            var preview = new ProductImportPreviewDto { CreateMissing = createMissing };
            var lines = Parse(rows);

            // ---- which product each row is about
            var groups = new List<Group>();
            var byKey = new Dictionary<string, Group>(StringComparer.OrdinalIgnoreCase);
            var activeByCode = data.Products.GroupBy(p => p.ProductCode.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var activeByName = data.Products.ToLookup(p => p.Name.Trim(), StringComparer.OrdinalIgnoreCase);

            foreach (var line in lines)
            {
                Product? existing = null;
                string? key = null;
                if (line.Code != null)
                {
                    if (activeByCode.TryGetValue(line.Code, out existing)) key = "#" + existing.Id;
                    else if (data.AllCodes.Contains(line.Code))
                        line.Problems.Add($"code {line.Code} belonged to a deleted product. Use another code, or leave it empty");
                    else key = "code:" + line.Code;
                }
                else if (line.Name != null)
                {
                    var same = activeByName[line.Name].ToList();
                    if (same.Count > 1)
                        line.Problems.Add($"{same.Count} products are called '{line.Name}'. Write the code to say which one");
                    else if (same.Count == 1) { existing = same[0]; key = "#" + existing.Id; }
                    else key = "name:" + line.Name;
                }
                else line.Problems.Add("name is missing");

                key ??= "row:" + line.RowNo; // a row that cannot be matched stays on its own
                if (!byKey.TryGetValue(key, out var group))
                {
                    group = new Group { Existing = existing };
                    byKey[key] = group;
                    groups.Add(group);
                }
                group.Lines.Add(line);
                line.Group = group;
            }

            var missingCategories = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            var missingBrands = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            var missingUnits = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            var barcodeRows = new Dictionary<string, (Group Group, int Row)>(StringComparer.OrdinalIgnoreCase);
            var batchesByKey = data.Batches.ToLookup(b => (b.ProductId, (b.BatchNo ?? "").Trim().ToUpperInvariant(), b.ExpiryDate?.Date));

            foreach (var group in groups)
            {
                var first = group.First;
                var p = group.Existing;
                var label = p?.Name ?? first.Name ?? "this product";

                // ---- more rows of one product: only for different batches, with the same details
                foreach (var other in group.Lines.Skip(1))
                {
                    var hint = $"{label} is also on row {first.RowNo}";
                    if (other.Batch == null && other.Expiry == null)
                        other.Problems.Add($"{hint}. A product can be on more rows only for different batches");
                    else if (group.Lines.TakeWhile(l => l != other).Any(l => SameText(l.Batch, other.Batch) && l.Expiry == other.Expiry))
                        other.Problems.Add($"{hint} with the same batch and expiry");
                    var differs = Differences(first, other);
                    if (differs.Count > 0)
                        other.Problems.Add($"{string.Join(", ", differs)} differ from row {first.RowNo}. Leave them empty or the same");
                }
                if (group.Lines.Count > 1 && first.Batch == null && first.Expiry == null)
                    first.Problems.Add($"{label} is on more rows. Each of them needs a batch or an expiry");

                // ---- what a new product must have
                if (p == null)
                {
                    if (first.Name == null && !first.Problems.Contains("name is missing")) first.Problems.Add("name is missing");
                    if (first.Category == null) first.Problems.Add("category is missing");
                    if (first.Unit == null) first.Problems.Add("unit is missing");
                    if (first.Sale == null && !first.Problems.Any(x => x.StartsWith("sale price"))) first.Problems.Add("sale price is missing");
                }

                // ---- category, brand, unit
                if (first.Category != null)
                {
                    if (data.Categories.TryGetValue(first.Category, out var c)) group.Category = c;
                    else Missing(first, "category", first.Category, missingCategories, createMissing, n => group.NewCategory = n);
                }
                if (first.Brand != null)
                {
                    if (data.Brands.TryGetValue(first.Brand, out var b)) group.Brand = b;
                    else Missing(first, "brand", first.Brand, missingBrands, createMissing, n => group.NewBrand = n);
                }
                if (first.Unit != null)
                {
                    if (data.Units.TryGetValue(first.Unit, out var u)) group.Unit = u;
                    else Missing(first, "unit", first.Unit, missingUnits, createMissing, n => group.NewUnit = n);
                }

                // ---- barcode: one product per barcode, in the shop and in the file
                foreach (var line in group.Lines.Where(l => l.Barcode != null).Take(1))
                {
                    if (data.BarcodeOwner.TryGetValue(line.Barcode!, out var owner) && owner != p?.Id)
                        line.Problems.Add($"barcode {line.Barcode} is already used by {data.NameOf.GetValueOrDefault(owner, "another product")}");
                    else if (barcodeRows.TryGetValue(line.Barcode!, out var earlier) && earlier.Group != group)
                        line.Problems.Add($"barcode {line.Barcode} is also on row {earlier.Row}");
                    else barcodeRows.TryAdd(line.Barcode!, (group, line.RowNo));
                }

                // ---- batches and expiry
                group.TrackBatch = p?.TrackBatch ?? group.Lines.Any(l => l.Batch != null);
                group.TrackExpiry = p?.TrackExpiry ?? group.Lines.Any(l => l.Expiry != null);
                foreach (var line in group.Lines)
                {
                    if ((line.Batch != null || line.Expiry != null) && line.Stock == null)
                        line.Problems.Add("batch and expiry are only used together with opening stock");
                    if (p != null && line.Batch != null && !p.TrackBatch)
                        line.Problems.Add($"{p.Name} does not track batches. Leave batch empty, or turn batch tracking on for it first");
                    if (p != null && line.Expiry != null && !p.TrackExpiry)
                        line.Problems.Add($"{p.Name} does not track expiry. Leave expiry empty, or turn expiry tracking on for it first");
                    if (line.Stock != null && group.TrackBatch && line.Batch == null)
                        line.Problems.Add($"{label} tracks batches: write the batch of this stock");
                    if (line.Stock != null && group.TrackExpiry && line.Expiry == null)
                        line.Problems.Add($"{label} tracks expiry: write the expiry date of this stock");
                }

                // ---- what changes
                if (p != null)
                {
                    var c = first.Changes;
                    if (first.Name != null && first.Code != null && first.Name != p.Name) c.Add($"name {p.Name} → {first.Name}");
                    if (group.Category != null && group.Category.Id != p.CategoryId) c.Add($"category → {group.Category.Name}");
                    if (group.NewCategory != null) c.Add($"category → {group.NewCategory} (new)");
                    if (group.Brand != null && group.Brand.Id != p.BrandId) c.Add($"brand → {group.Brand.Name}");
                    if (group.NewBrand != null) c.Add($"brand → {group.NewBrand} (new)");
                    if (group.Unit != null && group.Unit.Id != p.UnitId) c.Add($"unit → {group.Unit.Name}");
                    if (group.NewUnit != null) c.Add($"unit → {group.NewUnit} (new)");
                    if (first.Purchase != null && first.Purchase != p.PurchasePrice) c.Add($"purchase price {N(p.PurchasePrice)} → {N(first.Purchase.Value)}");
                    if (first.Sale != null && first.Sale != p.SalePrice) c.Add($"sale price {N(p.SalePrice)} → {N(first.Sale.Value)}");
                    if (first.MinStock != null && first.MinStock != p.MinimumStock) c.Add($"minimum stock {N(p.MinimumStock)} → {N(first.MinStock.Value)}");
                    if (first.Barcode != null && !p.Barcodes.Any(b => b.IsActive && SameText(b.Barcode, first.Barcode))) c.Add($"barcode {first.Barcode} added");
                    group.ChangesProduct = c.Count > 0;
                }

                foreach (var line in group.Lines.Where(l => l.Stock != null))
                {
                    var where = BatchText(line, group);
                    if (p == null)
                    {
                        line.SystemStock = 0;
                        if (line.Stock > 0) line.Changes.Add($"opening stock {N(line.Stock!.Value)}{where}");
                        continue;
                    }
                    if (group.TrackBatch || group.TrackExpiry)
                    {
                        line.ExistingBatch = batchesByKey[(p.Id, group.TrackBatch ? (line.Batch ?? "").ToUpperInvariant() : "", group.TrackExpiry ? line.Expiry : null)].FirstOrDefault();
                        line.SystemStock = line.ExistingBatch == null ? 0 : data.BatchStock.GetValueOrDefault(line.ExistingBatch.Id);
                    }
                    else line.SystemStock = data.Stock.GetValueOrDefault(p.Id);
                    if (line.Stock != line.SystemStock) line.Changes.Add($"stock {N(line.SystemStock)} → {N(line.Stock!.Value)}{where}");
                }
            }

            // ---- the preview
            foreach (var line in lines)
            {
                var g = line.Group;
                var status = line.Problems.Count > 0 ? ProductImportStatus.Wrong
                    : g.Existing == null ? ProductImportStatus.New
                    : line.Changes.Count > 0 ? ProductImportStatus.Changed
                    : ProductImportStatus.Unchanged;
                preview.Rows.Add(new ProductImportRowDto
                {
                    RowNo = line.RowNo,
                    Status = status,
                    Code = g.Existing?.ProductCode ?? line.Code,
                    Name = g.Existing?.Name ?? line.Name ?? g.First.Name,
                    Barcode = line.Barcode,
                    Category = g.Category?.Name ?? g.NewCategory ?? line.Category,
                    SalePrice = line.Sale ?? g.Existing?.SalePrice,
                    OpeningStock = line.Stock,
                    Batch = line.Batch,
                    Expiry = line.Expiry,
                    Problems = line.Problems.Select(Sentence).ToList(),
                    Changes = line.Changes
                });
            }

            preview.TotalRows = preview.Rows.Count;
            preview.NewCount = preview.Rows.Count(r => r.Status == ProductImportStatus.New);
            preview.ChangedCount = preview.Rows.Count(r => r.Status == ProductImportStatus.Changed);
            preview.UnchangedCount = preview.Rows.Count(r => r.Status == ProductImportStatus.Unchanged);
            preview.WrongCount = preview.Rows.Count(r => r.Status == ProductImportStatus.Wrong);
            preview.MissingCategories = missingCategories.ToList();
            preview.MissingBrands = missingBrands.ToList();
            preview.MissingUnits = missingUnits.ToList();
            preview.Message = preview.TotalRows == 0 ? "The file has no product rows under the column names."
                : preview.WrongCount == 0 && preview.NewCount + preview.ChangedCount == 0 ? "Nothing to import: every row is the same as the product."
                : null;
            preview.CanImport = preview.WrongCount == 0 && preview.NewCount + preview.ChangedCount > 0;

            return new Plan { Preview = preview, Groups = groups, Data = data };
        }

        private static void Missing(Line line, string what, string name, SortedSet<string> missing, bool create, Action<string> use)
        {
            var known = missing.FirstOrDefault(m => SameText(m, name));
            if (known == null) { missing.Add(name); known = name; }
            if (create) use(known);
            else line.Problems.Add($"{what} '{name}' does not exist. Tick 'Create missing categories, brands and units' to add it");
        }

        private static List<string> Differences(Line a, Line b)
        {
            var result = new List<string>();
            void Check(string label, object? x, object? y)
            {
                if (x != null && y != null && !(x is string sx && y is string sy ? SameText(sx, sy) : x.Equals(y))) result.Add(label);
            }
            Check("name", a.Name, b.Name);
            Check("barcode", a.Barcode, b.Barcode);
            Check("category", a.Category, b.Category);
            Check("brand", a.Brand, b.Brand);
            Check("unit", a.Unit, b.Unit);
            Check("purchase price", a.Purchase, b.Purchase);
            Check("sale price", a.Sale, b.Sale);
            Check("minimum stock", a.MinStock, b.MinStock);
            return result;
        }

        // =====================================================================
        // Saving
        // =====================================================================

        private async Task<ProductImportResultDto> SaveAsync(Plan plan, int shopId, string? fileName)
        {
            var data = plan.Data;
            var result = new ProductImportResultDto
            {
                Unchanged = plan.Groups.Count(g => g.Existing != null && !g.ChangesProduct && g.Lines.All(l => l.Stock == null || l.Stock == l.SystemStock))
            };

            // ---- missing categories, brands and units (a deleted one of the same name comes back)
            var categories = new Dictionary<string, Category>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in plan.Preview.MissingCategories)
            {
                var old = await _db.Categories.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.TenantId == _currentUser.TenantId && c.Name == name);
                categories[name] = old != null ? Restore(old) : _db.Categories.Add(new Category { Name = name }).Entity;
                result.CategoriesCreated++;
            }
            var brands = new Dictionary<string, Brand>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in plan.Preview.MissingBrands)
            {
                var old = await _db.Brands.IgnoreQueryFilters().FirstOrDefaultAsync(b => b.TenantId == _currentUser.TenantId && b.Name == name);
                brands[name] = old != null ? Restore(old) : _db.Brands.Add(new Brand { Name = name }).Entity;
                result.BrandsCreated++;
            }
            var units = new Dictionary<string, Unit>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in plan.Preview.MissingUnits)
            {
                var old = await _db.Units.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.TenantId == _currentUser.TenantId && (u.Name == name || u.ShortName == name));
                units[name] = old != null ? Restore(old) : _db.Units.Add(new Unit { Name = name, ShortName = name }).Entity;
                result.UnitsCreated++;
            }

            // ---- products
            var used = new HashSet<string>(data.AllCodes, StringComparer.OrdinalIgnoreCase);
            foreach (var g in plan.Groups.Where(g => g.Existing == null && g.First.Code != null)) used.Add(g.First.Code!);
            var nextNumber = used.Select(c => c.StartsWith("PRO-", StringComparison.OrdinalIgnoreCase) && int.TryParse(c[4..], out var n) ? n : 0)
                .DefaultIfEmpty(0).Max() + 1;

            var products = new Dictionary<Group, Product>();
            foreach (var g in plan.Groups)
            {
                var f = g.First;
                var category = g.Category ?? (g.NewCategory != null ? categories[g.NewCategory] : null);
                var brand = g.Brand ?? (g.NewBrand != null ? brands[g.NewBrand] : null);
                var unit = g.Unit ?? (g.NewUnit != null ? units[g.NewUnit] : null);

                if (g.Existing is { } p)
                {
                    products[g] = p;
                    if (!g.ChangesProduct) continue;
                    if (f.Name != null && f.Code != null) p.Name = f.Name;
                    if (category != null) p.Category = category;
                    if (brand != null) p.Brand = brand;
                    if (unit != null) p.Unit = unit;
                    if (f.Purchase != null) p.PurchasePrice = f.Purchase.Value;
                    if (f.Sale != null) p.SalePrice = f.Sale.Value;
                    if (f.MinStock != null) p.MinimumStock = f.MinStock.Value;
                    if (f.Barcode != null && !p.Barcodes.Any(b => b.IsActive && SameText(b.Barcode, f.Barcode)))
                        p.Barcodes.Add(new ProductBarcode { Barcode = f.Barcode, IsPrimary = !p.Barcodes.Any(b => b.IsActive) });
                    result.Updated++;
                    continue;
                }

                string code;
                if (f.Code != null) code = f.Code;
                else
                {
                    do code = $"PRO-{nextNumber++:D5}"; while (!used.Add(code));
                }
                var product = new Product
                {
                    ProductCode = code,
                    Name = f.Name!,
                    Category = category!,
                    Brand = brand,
                    Unit = unit!,
                    PurchasePrice = f.Purchase ?? 0,
                    SalePrice = f.Sale!.Value,
                    MinimumStock = f.MinStock ?? 0,
                    TrackBatch = g.TrackBatch,
                    TrackExpiry = g.TrackExpiry
                };
                var barcode = g.Lines.Select(l => l.Barcode).FirstOrDefault(b => b != null);
                if (barcode != null) product.Barcodes.Add(new ProductBarcode { Barcode = barcode, IsPrimary = true });
                _db.Products.Add(product);
                products[g] = product;
                result.Created++;
            }
            await _db.SaveChangesAsync();

            // ---- opening stock: one adjustment for all of it
            var stockLines = plan.Groups.SelectMany(g => g.Lines).Where(l => l.Stock != null && l.Stock != l.SystemStock).ToList();
            if (stockLines.Count > 0)
            {
                var adjustment = new StockAdjustment
                {
                    AdjustmentNo = await DocumentNumbers.NextAsync(_db, shopId, "StockAdjustment", "ADJ",
                        _db.StockAdjustments.IgnoreQueryFilters().Where(x => x.ShopId == shopId).Select(x => x.AdjustmentNo)),
                    AdjustmentDate = DateTime.Now,
                    Reason = StockReason,
                    Remarks = string.IsNullOrWhiteSpace(fileName) ? null : Path.GetFileName(fileName)
                };
                _db.StockAdjustments.Add(adjustment);
                await _db.SaveChangesAsync(); // the stock rows point to its id

                var newBatches = new Dictionary<(int, string, DateTime?), ProductBatch>();
                foreach (var line in stockLines)
                {
                    var g = line.Group;
                    var product = products[g];
                    var difference = line.Stock!.Value - line.SystemStock;

                    ProductBatch? batch = null;
                    if (g.TrackBatch || g.TrackExpiry)
                    {
                        var batchNo = g.TrackBatch ? line.Batch : null;
                        var expiry = g.TrackExpiry ? line.Expiry : null;
                        batch = line.ExistingBatch;
                        var key = (product.Id, (batchNo ?? "").ToUpperInvariant(), expiry);
                        if (batch == null && !newBatches.TryGetValue(key, out batch))
                        {
                            batch = new ProductBatch { ProductId = product.Id, BatchNo = batchNo, ExpiryDate = expiry };
                            _db.ProductBatches.Add(batch);
                            newBatches[key] = batch;
                        }
                    }

                    adjustment.StockAdjustmentDetails.Add(new StockAdjustmentDetail
                    {
                        ProductId = product.Id,
                        SystemQuantity = line.SystemStock,
                        PhysicalQuantity = line.Stock.Value,
                        DifferenceQuantity = difference,
                        UnitCost = product.PurchasePrice,
                        Remarks = BatchText(line, g).Trim(' ', '(', ')') is { Length: > 0 } b ? b : null
                    });
                    _db.StockTransactions.Add(new StockTransaction
                    {
                        ProductId = product.Id,
                        Batch = batch,
                        TransactionType = StockTransactionType.ADJUSTMENT,
                        QuantityIn = difference > 0 ? difference : 0,
                        QuantityOut = difference < 0 ? -difference : 0,
                        UnitCost = product.PurchasePrice,
                        ReferenceType = "StockAdjustment",
                        ReferenceId = adjustment.Id,
                        ReferenceNo = adjustment.AdjustmentNo,
                        TransactionDate = adjustment.AdjustmentDate,
                        Remarks = $"Adjustment {adjustment.AdjustmentNo}: {StockReason}"
                    });
                }
                await _db.SaveChangesAsync();
                result.AdjustmentNo = adjustment.AdjustmentNo;
                result.StockLines = stockLines.Count;
            }

            return result;
        }

        private static T Restore<T>(T entity) where T : AuditableEntity
        {
            entity.IsActive = true;
            entity.DeletedOn = null;
            entity.DeletedBy = null;
            return entity;
        }

        // =====================================================================
        // Reading the rows
        // =====================================================================

        private static List<Line> Parse(List<XlsxRow> rows)
        {
            if (rows.Count == 0) return new();

            var header = rows[0];
            var columnOf = new Dictionary<string, int>();
            foreach (var (index, text) in header.Cells)
            {
                var key = Normal(text);
                var column = Columns.FirstOrDefault(c => Normal(c.Key) == key || c.Aliases.Contains(key));
                if (column != null) columnOf.TryAdd(column.Key, index);
            }
            if (!columnOf.ContainsKey("name"))
                throw new InvalidDataException("The first row must hold the column names, as in the template. The column 'name' was not found.");

            var lines = new List<Line>();
            foreach (var row in rows.Skip(1))
            {
                string? Text(string key) => columnOf.TryGetValue(key, out var i) && row[i] is { } v && v.Trim().Length > 0 ? v.Trim() : null;
                var line = new Line { RowNo = row.Number };

                line.Name = Limit(line, "name", Text("name"), NameMax);
                line.Code = Limit(line, "code", Text("code"), CodeMax);
                line.Barcode = Limit(line, "barcode", BarcodeText(Text("barcode")), BarcodeMax);
                line.Category = Limit(line, "category", Text("category"), LookupMax);
                line.Brand = Limit(line, "brand", Text("brand"), LookupMax);
                line.Unit = Limit(line, "unit", Text("unit"), LookupMax);
                line.Purchase = Number(line, "purchase price", Text("purchase price"));
                line.Sale = Number(line, "sale price", Text("sale price"));
                line.MinStock = Number(line, "minimum stock", Text("minimum stock"));
                line.Stock = Number(line, "opening stock", Text("opening stock"));
                line.Batch = Limit(line, "batch", Text("batch"), BatchMax);
                line.Expiry = Date(line, "expiry", Text("expiry"));
                lines.Add(line);
            }
            return lines;
        }

        private static string Normal(string text) => new(text.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

        private static string? Limit(Line line, string label, string? text, int max)
        {
            if (text != null && text.Length > max) line.Problems.Add($"{label} is longer than {max} characters");
            return text;
        }

        /// <summary>Excel shows a long barcode typed as a number as 8.96E+12, but keeps its digits.</summary>
        private static string? BarcodeText(string? text)
        {
            if (text == null) return null;
            if (text.Contains('E', StringComparison.OrdinalIgnoreCase) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d >= 1 && d == Math.Floor(d))
                return ((decimal)d).ToString("0", CultureInfo.InvariantCulture);
            return text;
        }

        private static decimal? Number(Line line, string label, string? text)
        {
            if (text == null) return null;
            var clean = text.Replace(",", "").Replace("Rs.", "", StringComparison.OrdinalIgnoreCase).Replace("Rs", "", StringComparison.OrdinalIgnoreCase)
                .Replace("PKR", "", StringComparison.OrdinalIgnoreCase).Trim();
            if (!decimal.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                line.Problems.Add($"{label} '{text}' is not a number");
                return null;
            }
            value = Math.Round(value, 6); // Excel's 12.300000000000001
            if (value < 0) line.Problems.Add($"{label} cannot be below 0");
            else if (value > NumberMax) line.Problems.Add($"{label} is too big");
            else if (Math.Round(value, 2) != value) line.Problems.Add($"{label} can have at most 2 decimals");
            return value;
        }

        private static readonly string[] DateFormats =
            ["yyyy-M-d", "d/M/yyyy", "d-M-yyyy", "d.M.yyyy", "d MMM yyyy", "d-MMM-yyyy", "d-MMM-yy", "d MMMM yyyy", "yyyy/M/d"];

        private static DateTime? Date(Line line, string label, string? text)
        {
            if (text == null) return null;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial))
            {
                if (serial is >= 1 and < 2958466) return DateTime.FromOADate(Math.Floor(serial)).Date;
            }
            else if (DateTime.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var date))
                return date.Date;
            line.Problems.Add($"{label} '{text}' is not a date. Write it like 2027-03-31");
            return null;
        }

        private static string BatchText(Line line, Group group)
        {
            var parts = new List<string>();
            if (group.TrackBatch && line.Batch != null) parts.Add($"batch {line.Batch}");
            if (group.TrackExpiry && line.Expiry != null) parts.Add($"expiry {line.Expiry:yyyy-MM-dd}");
            return parts.Count == 0 ? "" : $" ({string.Join(", ", parts)})";
        }

        private static bool SameText(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

        private static string N(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        private static string Sentence(string text) => char.ToUpperInvariant(text[0]) + text[1..] + ".";
    }
}
