namespace POS.DTOs.Catalog
{
    public static class ProductImportStatus
    {
        public const string New = "New";
        public const string Changed = "Changed";
        public const string Unchanged = "Unchanged";
        public const string Wrong = "Wrong";
    }

    public class ProductImportRowDto
    {
        /// <summary>The row number in Excel.</summary>
        public int RowNo { get; set; }
        public string Status { get; set; } = default!;
        public string? Code { get; set; }
        public string? Name { get; set; }
        public string? Barcode { get; set; }
        public string? Category { get; set; }
        public decimal? SalePrice { get; set; }
        public decimal? OpeningStock { get; set; }
        public string? Batch { get; set; }
        public DateTime? Expiry { get; set; }
        /// <summary>Why the row is wrong.</summary>
        public List<string> Problems { get; set; } = new();
        /// <summary>What saving it will change.</summary>
        public List<string> Changes { get; set; } = new();
    }

    public class ProductImportPreviewDto
    {
        public int TotalRows { get; set; }
        public int NewCount { get; set; }
        public int ChangedCount { get; set; }
        public int UnchangedCount { get; set; }
        public int WrongCount { get; set; }
        public bool CreateMissing { get; set; }
        public List<string> MissingCategories { get; set; } = new();
        public List<string> MissingBrands { get; set; } = new();
        public List<string> MissingUnits { get; set; } = new();
        public bool CanImport { get; set; }
        /// <summary>Set when the file as a whole cannot be imported, for example when it has no rows.</summary>
        public string? Message { get; set; }
        public List<ProductImportRowDto> Rows { get; set; } = new();
    }

    public class ProductImportResultDto
    {
        public int Created { get; set; }
        public int Updated { get; set; }
        public int Unchanged { get; set; }
        public int CategoriesCreated { get; set; }
        public int BrandsCreated { get; set; }
        public int UnitsCreated { get; set; }
        /// <summary>The stock adjustment that booked the opening stock, if any stock changed.</summary>
        public string? AdjustmentNo { get; set; }
        public int StockLines { get; set; }
    }
}
