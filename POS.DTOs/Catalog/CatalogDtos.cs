using System.ComponentModel.DataAnnotations;

namespace POS.DTOs.Catalog
{
    // ---------- Category ----------
    public class CategoryDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = default!;
        public string? Description { get; set; }
    }

    public class CreateCategoryDto
    {
        public string Name { get; set; } = default!;
        public string? Description { get; set; }
    }

    public class UpdateCategoryDto : CreateCategoryDto
    {
        public int Id { get; set; }
    }

    // ---------- Brand ----------
    public class BrandDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = default!;
        public string? Description { get; set; }
    }

    public class CreateBrandDto
    {
        public string Name { get; set; } = default!;
        public string? Description { get; set; }
    }

    public class UpdateBrandDto : CreateBrandDto
    {
        public int Id { get; set; }
    }

    // ---------- Unit ----------
    public class UnitDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = default!;
        public string ShortName { get; set; } = default!;
    }

    public class CreateUnitDto
    {
        public string Name { get; set; } = default!;
        public string ShortName { get; set; } = default!;
    }

    public class UpdateUnitDto : CreateUnitDto
    {
        public int Id { get; set; }
    }

    // ---------- Product ----------
    // Read DTO flattens Category/Brand/Unit names — AutoMapper maps these
    // automatically by convention (CategoryName <- Category.Name) as long as
    // the entity is queried with .Include(x => x.Category)/.Include(x => x.Brand)/.Include(x => x.Unit).
    public class ProductDto
    {
        public int Id { get; set; }
        public string ProductCode { get; set; } = default!;
        public string Name { get; set; } = default!;
        public List<ProductPackDto> Packs { get; set; } = new();
        public int CategoryId { get; set; }
        public string? CategoryName { get; set; }
        public int? BrandId { get; set; }
        public string? BrandName { get; set; }
        public int UnitId { get; set; }
        public string? UnitName { get; set; }
        public decimal PurchasePrice { get; set; }
        public decimal SalePrice { get; set; }
        public decimal MinimumStock { get; set; }
        public string? Description { get; set; }
        public bool TrackBatch { get; set; }
        public bool TrackExpiry { get; set; }
        [Range(1, 3650)]
        public int? ExpiryAlertDays { get; set; }
        public List<string> Barcodes { get; set; } = new();
    }

    public class CreateProductDto
    {
        public string ProductCode { get; set; } = default!;
        public string Name { get; set; } = default!;
        /// <summary>All packs of the product; on an update missing ones are removed. Null leaves them as they are.</summary>
        public List<ProductPackDto>? Packs { get; set; }
        public int CategoryId { get; set; }
        public int? BrandId { get; set; }
        public int UnitId { get; set; }
        public decimal PurchasePrice { get; set; }
        public decimal SalePrice { get; set; }
        public decimal MinimumStock { get; set; }
        public string? Description { get; set; }
        public bool TrackBatch { get; set; }
        public bool TrackExpiry { get; set; }
        [Range(1, 3650)]
        public int? ExpiryAlertDays { get; set; }
        public List<string> Barcodes { get; set; } = new();
    }

    public class UpdateProductDto : CreateProductDto
    {
        public int Id { get; set; }

    }

    // ---------- ProductBarcode ----------
    public class ProductBarcodeDto
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public string Barcode { get; set; } = default!;
        public bool IsPrimary { get; set; }
    }

    public class CreateProductBarcodeDto
    {
        public int ProductId { get; set; }
        public string Barcode { get; set; } = default!;
        public bool IsPrimary { get; set; }
    }
    public class ProductQueryDto
    {
        public string? Search { get; set; }       // matches Name or ProductCode
        public string? Name { get; set; }
        public string? ProductCode { get; set; }
        public int? CategoryId { get; set; }
        public int? BrandId { get; set; }
        public int? UnitId { get; set; }
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 20;
    }
    public class ProductBarcodeLabelDto
    {
        public int ProductId { get; set; }
        public string ProductName { get; set; } = default!;
        public string ProductCode { get; set; } = default!;
        public decimal SalePrice { get; set; }
        public string? UnitShortName { get; set; }
        public List<string> Barcodes { get; set; } = new();
    }
    
    public class ProductBatchDto
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = default!;
        public string ProductName { get; set; } = default!;
        public string UnitName { get; set; } = default!;
        public string? BatchNo { get; set; }
        public DateTime? ManufactureDate { get; set; }
        public DateTime? ExpiryDate { get; set; }
        public decimal QuantityOnHand { get; set; }
        public int? DaysToExpiry { get; set; }
        public BatchExpiryStatus Status { get; set; }
    }

    /// <summary>Batch data entered on a purchase line.</summary>
    public class BatchInputDto
    {
        [MaxLength(50)] public string? BatchNo { get; set; }
        public DateTime? ManufactureDate { get; set; }
        public DateTime? ExpiryDate { get; set; }
    }
    public enum BatchExpiryStatus 
    { 
        Ok = 0, 
        NearExpiry = 1, 
        Expired = 2, 
        NoExpiry = 3 
    }

    /// <summary>A pack of a product, such as a carton of 24. Id 0 for a new one.</summary>
    public class ProductPackDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = default!;
        public decimal PiecesPerPack { get; set; }
        public string? Barcode { get; set; }
        public decimal? SalePrice { get; set; }
    }
}
