using Microsoft.EntityFrameworkCore;
using POS.DTOs.Catalog;
using POS.DTOs.Common;
using POS.Entities.Catalog;
using POS.Entities.Common;
using POS.Entities.Data;
using POS.Entities.IServices;
using POS.Entities.IServices.Catalog;

namespace POS.Entities.Services
{
    public class ProductService : IProductService
    {
        private readonly ApplicationDbContext _db;
        private readonly ICurrentUserService _currentUser;

        public ProductService(
            ApplicationDbContext db,
            ICurrentUserService currentUser)
        {
            _db = db;
            _currentUser = currentUser;
        }

        // Manual projection: ProductDto flattens Category/Brand/Unit names,
        // so this stays explicit rather than relying on AutoMapper naming.
        private IQueryable<ProductDto> ProjectToDto()
        {
            var canSeeCost = CanSeeCost();

            return _db.Products
                .Include(p => p.Category)
                .Include(p => p.Brand)
                .Include(p => p.Unit)
                .Include(p => p.Barcodes)
                .Select(p => new ProductDto
                {
                    Id = p.Id,
                    ProductCode = p.ProductCode,
                    Name = p.Name,

                    CategoryId = p.CategoryId,
                    CategoryName = p.Category.Name,

                    BrandId = p.BrandId,
                    BrandName = p.Brand != null
                        ? p.Brand.Name
                        : null,

                    UnitId = p.UnitId,
                    UnitName = p.Unit.Name,

                    PurchasePrice = canSeeCost ? p.PurchasePrice : 0,
                    SalePrice = p.SalePrice,
                    MinimumStock = p.MinimumStock,
                    Description = p.Description,

                    Barcodes = p.Barcodes
                        .Select(b => b.Barcode)
                        .ToList(),
                    Packs = p.Packs
                        .OrderBy(k => k.PiecesPerPack)
                        .Select(k => new ProductPackDto
                        {
                            Id = k.Id,
                            Name = k.Name,
                            PiecesPerPack = k.PiecesPerPack,
                            Barcode = k.Barcode,
                            SalePrice = k.SalePrice
                        })
                        .ToList(),
                    TrackBatch = p.TrackBatch,
                    TrackExpiry = p.TrackExpiry,
                    ExpiryAlertDays = p.ExpiryAlertDays,
                });
        }

        // Cashiers get 0 instead of the purchase price. Everyone who edits products must see
        // the real value, otherwise saving the form would overwrite it with 0.
        private static readonly string[] CostPermissions =
        {
            "Products.Create", "Products.Edit",
            "Purchases.View", "Purchases.Create", "Purchases.Edit",
            "PurchaseReturns.Create", "PurchaseReturns.Edit",
            "Reports.Profit"
        };

        private bool CanSeeCost() => CostPermissions.Any(_currentUser.HasPermission);

        public async Task<List<ProductDto>> GetAllAsync()
            => await ProjectToDto()
                .OrderBy(p => p.Name)
                .ToListAsync();

        public async Task<ProductDto?> GetByIdAsync(int id)
            => await ProjectToDto()
                .FirstOrDefaultAsync(p => p.Id == id);

        public async Task<ProductDto> CreateAsync(CreateProductDto dto)
        {
            await ValidateReferencesAsync(
                dto.CategoryId,
                dto.BrandId,
                dto.UnitId);

            await ValidateBarcodesUniqueAsync(
                dto.Barcodes,
                excludingProductId: null);
            await ValidatePacksAsync(dto.Packs, dto.Barcodes, productId: null);

            // Generate product code automatically.
            var productCode = await GenerateNextProductCodeAsync();

            var product = new Product
            {
                ProductCode = productCode,
                Name = dto.Name,
                CategoryId = dto.CategoryId,
                BrandId = dto.BrandId,
                UnitId = dto.UnitId,
                PurchasePrice = dto.PurchasePrice,
                SalePrice = dto.SalePrice,
                MinimumStock = dto.MinimumStock,
                Description = dto.Description
            };

            product.Barcodes = BuildBarcodeEntities(dto.Barcodes);
            SyncPacks(product, dto.Packs);

            _db.Products.Add(product);

            await _db.SaveChangesAsync();

            return await GetByIdAsync(product.Id)
                ?? throw new InvalidOperationException(
                    "Product was created but could not be reloaded.");
        }

        public async Task<ProductDto> UpdateAsync(UpdateProductDto dto)
        {
            var product = await _db.Products
                .Include(p => p.Barcodes)
                .Include(p => p.Packs)
                .FirstOrDefaultAsync(p => p.Id == dto.Id)
                ?? throw new KeyNotFoundException(
                    $"Product {dto.Id} not found.");

            await ValidateReferencesAsync(
                dto.CategoryId,
                dto.BrandId,
                dto.UnitId);

            await ValidateBarcodesUniqueAsync(
                dto.Barcodes,
                excludingProductId: dto.Id);
            await ValidatePacksAsync(dto.Packs, dto.Barcodes, productId: dto.Id);
            await ValidateTrackingChangeAsync(product, dto.TrackBatch, dto.TrackExpiry);

            product.TrackBatch = dto.TrackBatch;
            product.TrackExpiry = dto.TrackExpiry;
            product.ExpiryAlertDays = dto.TrackExpiry ? dto.ExpiryAlertDays : null;
            // ProductCode is immutable after creation.
            // dto.ProductCode is intentionally ignored.
            product.Name = dto.Name;
            product.CategoryId = dto.CategoryId;
            product.BrandId = dto.BrandId;
            product.UnitId = dto.UnitId;
            product.PurchasePrice = dto.PurchasePrice;
            product.SalePrice = dto.SalePrice;
            product.MinimumStock = dto.MinimumStock;
            product.Description = dto.Description;

            SyncBarcodes(product, dto.Barcodes);
            SyncPacks(product, dto.Packs);

            await _db.SaveChangesAsync();

            return await GetByIdAsync(product.Id)
                ?? throw new InvalidOperationException(
                    "Product was updated but could not be reloaded.");
        }

        public async Task DeleteAsync(int id)
        {
            var product = await _db.Products
                .FirstOrDefaultAsync(p => p.Id == id)
                ?? throw new KeyNotFoundException(
                    $"Product {id} not found.");

            var hasPurchases = await _db.PurchaseDetails
                .AnyAsync(pd => pd.ProductId == id);

            var hasSales = await _db.SaleDetails
                .AnyAsync(sd => sd.ProductId == id);

            if (hasPurchases || hasSales)
            {
                throw new InvalidOperationException(
                    "Cannot delete a product that has purchase or sale history.");
            }

            _db.Products.Remove(product);

            // Soft delete via SaveChanges override.
            await _db.SaveChangesAsync();
        }

        private List<ProductBarcode> BuildBarcodeEntities(
            List<string> barcodes)
        {
            return barcodes
                .Where(b => !string.IsNullOrWhiteSpace(b))
                .Select((b, index) => new ProductBarcode
                {
                    Barcode = b.Trim(),
                    IsPrimary = index == 0
                })
                .ToList();
        }

        private async Task ValidateBarcodesUniqueAsync(
            List<string> barcodes,
            int? excludingProductId)
        {
            var cleaned = barcodes
                .Where(b => !string.IsNullOrWhiteSpace(b))
                .Select(b => b.Trim().ToLower())
                .ToList();

            if (cleaned.Count == 0)
                return;

            var conflicting = await _db.ProductBarcodes
                .Where(pb =>
                    cleaned.Contains(pb.Barcode.ToLower()) &&
                    (
                        excludingProductId == null ||
                        pb.ProductId != excludingProductId
                    ))
                .Select(pb => pb.Barcode)
                .ToListAsync();

            conflicting.AddRange(await _db.ProductPacks
                .Where(k =>
                    k.Barcode != null &&
                    cleaned.Contains(k.Barcode.ToLower()) &&
                    (excludingProductId == null || k.ProductId != excludingProductId))
                .Select(k => k.Barcode!)
                .ToListAsync());

            if (conflicting.Any())
            {
                throw new InvalidOperationException(
                    $"Barcode(s) already in use: {string.Join(", ", conflicting)}");
            }
        }

        private async Task ValidateReferencesAsync(
            int categoryId,
            int? brandId,
            int unitId)
        {
            if (!await _db.Categories.AnyAsync(c => c.Id == categoryId))
            {
                throw new InvalidOperationException(
                    $"Category {categoryId} not found.");
            }

            if (brandId.HasValue &&
                !await _db.Brands.AnyAsync(b => b.Id == brandId.Value))
            {
                throw new InvalidOperationException(
                    $"Brand {brandId} not found.");
            }

            if (!await _db.Units.AnyAsync(u => u.Id == unitId))
            {
                throw new InvalidOperationException(
                    $"Unit {unitId} not found.");
            }
        }

        public async Task<PagedResultDto<ProductDto>> SearchAsync(
            ProductQueryDto query)
        {
            var q = ProjectToDto();

            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                var s = query.Search.ToLower();

                q = q.Where(p =>
                    p.Name.ToLower().Contains(s) ||
                    p.ProductCode.ToLower().Contains(s));
            }

            if (!string.IsNullOrWhiteSpace(query.Name))
            {
                q = q.Where(p =>
                    p.Name.ToLower()
                        .Contains(query.Name.ToLower()));
            }

            if (!string.IsNullOrWhiteSpace(query.ProductCode))
            {
                q = q.Where(p =>
                    p.ProductCode.ToLower()
                        .Contains(query.ProductCode.ToLower()));
            }

            if (query.CategoryId.HasValue)
            {
                q = q.Where(p =>
                    p.CategoryId == query.CategoryId.Value);
            }

            if (query.BrandId.HasValue)
            {
                q = q.Where(p =>
                    p.BrandId == query.BrandId.Value);
            }

            if (query.UnitId.HasValue)
            {
                q = q.Where(p =>
                    p.UnitId == query.UnitId.Value);
            }

            q = q.OrderBy(p => p.Name);

            var totalCount = await q.CountAsync();

            var page = Math.Max(query.Page, 1);

            var pageSize = Math.Clamp(
                query.PageSize,
                1,
                100);

            var items = await q
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            return new PagedResultDto<ProductDto>
            {
                Items = items,
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize
            };
        }

        private async Task<string> GenerateNextProductCodeAsync()
        {
            var codes = await _db.Products
                .IgnoreQueryFilters()
                .Where(p => p.TenantId == _currentUser.TenantId)
                .Select(p => p.ProductCode)
                .ToListAsync();

            var maxNumber = 0;

            foreach (var code in codes)
            {
                if (string.IsNullOrWhiteSpace(code))
                    continue;

                if (code.StartsWith("PRO-") &&
                    int.TryParse(
                        code.Substring(4),
                        out var number))
                {
                    if (number > maxNumber)
                        maxNumber = number;
                }
            }

            return $"PRO-{(maxNumber + 1):D5}";
        }
        public async Task<List<ProductBarcodeLabelDto>> GetBarcodeLabelsAsync(List<int> productIds)
        {
            if (productIds == null || !productIds.Any())
                return new List<ProductBarcodeLabelDto>();

            var products = await _db.Products
                .Include(p => p.Unit)
                .Include(p => p.Barcodes)
                .Where(p => productIds.Contains(p.Id))
                .ToListAsync();

            return products.Select(p => new ProductBarcodeLabelDto
            {
                ProductId = p.Id,
                ProductName = p.Name,
                ProductCode = p.ProductCode,
                SalePrice = p.SalePrice,
                UnitShortName = p.Unit?.ShortName,
                Barcodes = p.Barcodes.Select(b => b.Barcode).ToList()
            }).ToList();
        }

        public async Task<ProductDto> GenerateBarcodeAsync(int productId)
        {
            var product = await _db.Products
                .Include(p => p.Barcodes)
                .FirstOrDefaultAsync(p => p.Id == productId)
                ?? throw new KeyNotFoundException($"Product {productId} not found.");

            if (product.Barcodes.Any())
                throw new InvalidOperationException("This product already has a barcode.");

            // Generate an alphanumeric barcode derived directly from the ProductCode
            var generatedValue = product.ProductCode.Replace("-", "");

            // Verify global uniqueness just in case (though ProductCode uniqueness usually guarantees this)
            if (await _db.ProductBarcodes.IgnoreQueryFilters().AnyAsync(b => b.Barcode == generatedValue))
            {
                // Fallback to appending a unique identifier if a collision happens
                generatedValue = $"{generatedValue}{DateTime.Now.Ticks % 1000}";
            }

            product.Barcodes.Add(new ProductBarcode
            {
                Barcode = generatedValue,
                IsPrimary = true
            });

            await _db.SaveChangesAsync();

            return await GetByIdAsync(product.Id) ?? throw new InvalidOperationException("Failed to reload product.");
        }
        // Turning tracking OFF while batches still hold stock would let batch balances drift.
        private async Task ValidateTrackingChangeAsync(Product product, bool trackBatch, bool trackExpiry)
        {
            var disabling = (product.TrackBatch && !trackBatch) || (product.TrackExpiry && !trackExpiry);
            if (!disabling) return;

            var hasBatchStock = await _db.StockTransactions
                .Where(t => t.ProductId == product.Id && t.BatchId != null)
                .GroupBy(t => t.BatchId)
                .AnyAsync(g => g.Sum(t => t.QuantityIn - t.QuantityOut) > 0);

            if (hasBatchStock)
                throw new InvalidOperationException(
                    "Cannot turn off batch/expiry tracking while batches still hold stock.");
        }
        // Keeps unchanged barcodes, removes dropped ones, adds new ones.
        /// <summary>Names, pieces and barcodes of the packs. A pack barcode is unique among all barcodes.</summary>
        private async Task ValidatePacksAsync(List<ProductPackDto>? packs, List<string>? productBarcodes, int? productId)
        {
            if (packs == null || packs.Count == 0) return;

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var codes = new HashSet<string>(
                (productBarcodes ?? []).Where(b => !string.IsNullOrWhiteSpace(b)).Select(b => b.Trim()),
                StringComparer.OrdinalIgnoreCase);

            foreach (var pack in packs)
            {
                var name = pack.Name?.Trim();
                if (string.IsNullOrEmpty(name))
                    throw new InvalidOperationException("Every pack needs a name, such as Carton or Dozen.");
                if (name.Length > 50)
                    throw new InvalidOperationException($"The pack name '{name}' is longer than 50 characters.");
                if (!names.Add(name))
                    throw new InvalidOperationException($"Two packs are called '{name}'.");
                if (pack.PiecesPerPack < 2 || pack.PiecesPerPack > 100_000 || pack.PiecesPerPack != Math.Floor(pack.PiecesPerPack))
                    throw new InvalidOperationException($"The pieces in '{name}' must be a whole number of 2 or more.");
                if (pack.SalePrice < 0)
                    throw new InvalidOperationException($"The price of '{name}' cannot be below 0.");

                var code = pack.Barcode?.Trim();
                if (string.IsNullOrEmpty(code)) continue;
                if (code.Length > 50)
                    throw new InvalidOperationException($"The barcode of '{name}' is longer than 50 characters.");
                if (!codes.Add(code))
                    throw new InvalidOperationException($"Barcode {code} is used twice on this product.");
            }

            var packCodes = packs.Select(p => p.Barcode?.Trim().ToLower()).Where(c => !string.IsNullOrEmpty(c)).Select(c => c!).ToList();
            if (packCodes.Count == 0) return;

            var used = await _db.ProductBarcodes
                .Where(b => packCodes.Contains(b.Barcode.ToLower()) && (productId == null || b.ProductId != productId))
                .Select(b => b.Barcode)
                .ToListAsync();
            used.AddRange(await _db.ProductPacks
                .Where(k => k.Barcode != null && packCodes.Contains(k.Barcode.ToLower()) && (productId == null || k.ProductId != productId))
                .Select(k => k.Barcode!)
                .ToListAsync());
            if (used.Count > 0)
                throw new InvalidOperationException($"Barcode(s) already in use: {string.Join(", ", used.Distinct())}");
        }

        /// <summary>Old bills keep their own pieces per pack, so a pack can be changed or removed at any time.</summary>
        private void SyncPacks(Product product, List<ProductPackDto>? packs)
        {
            if (packs == null) return;

            var keep = packs.Where(p => p.Id != 0).Select(p => p.Id).ToHashSet();
            foreach (var removed in product.Packs.Where(k => k.Id != 0 && !keep.Contains(k.Id)).ToList())
                _db.ProductPacks.Remove(removed); // soft delete: old bills still point to it

            foreach (var dto in packs)
            {
                var pack = dto.Id == 0 ? null
                    : product.Packs.FirstOrDefault(k => k.Id == dto.Id)
                      ?? throw new InvalidOperationException("One of the packs belongs to another product.");
                if (pack == null)
                {
                    pack = new ProductPack();
                    product.Packs.Add(pack);
                }
                pack.Name = dto.Name.Trim();
                pack.PiecesPerPack = dto.PiecesPerPack;
                pack.Barcode = string.IsNullOrWhiteSpace(dto.Barcode) ? null : dto.Barcode.Trim();
                pack.SalePrice = dto.SalePrice;
            }
        }

        private void SyncBarcodes(Product product, List<string>? input)
        {
            var wanted = (input ?? new List<string>())
                .Where(b => !string.IsNullOrWhiteSpace(b))
                .Select(b => b.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var removed = product.Barcodes
                .Where(b => !wanted.Contains(b.Barcode, StringComparer.OrdinalIgnoreCase))
                .ToList();
            _db.ProductBarcodes.RemoveRange(removed);

            var kept = product.Barcodes.Except(removed).ToList();

            for (var i = 0; i < wanted.Count; i++)
            {
                var existing = kept.FirstOrDefault(b =>
                    string.Equals(b.Barcode, wanted[i], StringComparison.OrdinalIgnoreCase));

                if (existing != null)
                    existing.IsPrimary = i == 0;
                else
                    product.Barcodes.Add(new ProductBarcode { Barcode = wanted[i], IsPrimary = i == 0 });
            }
        }
    }
}