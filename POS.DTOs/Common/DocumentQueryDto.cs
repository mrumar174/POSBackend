namespace POS.DTOs.Common
{
    /// <summary>What every document list (sales, purchases, stock adjustments) can be filtered by.</summary>
    public class DocumentQueryDto
    {
        /// <summary>Part of the number or of the customer, supplier or reason.</summary>
        public string? Search { get; set; }
        public DateTime? FromDate { get; set; }
        public DateTime? ToDate { get; set; }
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 20;
    }
}
