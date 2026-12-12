namespace POS.DTOs.Settings
{
    /// <summary>What the top and bottom of every print show, for the shop the user is logged in to.</summary>
    public class PrintHeaderDto
    {
        public string BusinessName { get; set; } = default!;
        public string? ShopName { get; set; }
        public string? Address { get; set; }
        public string? ContactNo { get; set; }
        public string? Email { get; set; }
        public string? TaxNumber { get; set; }
        public string Currency { get; set; } = "PKR";
        public string? ReceiptHeader { get; set; }
        public string? ReceiptFooter { get; set; }

        /// <summary>The shop's logo, otherwise the business logo.</summary>
        public string? Logo { get; set; }
    }
}
