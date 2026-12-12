namespace POS.DTOs.Settings
{
    // ---------- PaymentMethod ----------
    public class PaymentMethodDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = default!;
        public bool IsCash { get; set; }
    }

    public class CreatePaymentMethodDto
    {
        public string Name { get; set; } = default!;
        /// <summary>Left out: taken from the name on create, unchanged on update.</summary>
        public bool? IsCash { get; set; }
    }

    public class UpdatePaymentMethodDto : CreatePaymentMethodDto
    {
        public int Id { get; set; }
    }

    // ---------- CompanySettings (one row per Tenant — Get/Update only, no Create/Delete via API) ----------
    public class CompanySettingsDto
    {
        public int Id { get; set; }
        public string CompanyName { get; set; } = default!;
        public string? Address { get; set; }
        public string? ContactNo { get; set; }
        public string? Email { get; set; }
        public string? TaxNumber { get; set; }
        public string Currency { get; set; } = "PKR";
        public string? ReceiptHeader { get; set; }
        public string? ReceiptFooter { get; set; }
        public string? LogoPath { get; set; }
        public decimal? MaxDiscountPercent { get; set; }

        /// <summary>How long the activity log keeps its entries, in months.</summary>
        public int ActivityLogMonths { get; set; } = 12;
    }

    public class UpdateCompanySettingsDto
    {
        public string CompanyName { get; set; } = default!;
        public string? Address { get; set; }
        public string? ContactNo { get; set; }
        public string? Email { get; set; }
        public string? TaxNumber { get; set; }
        public string Currency { get; set; } = "PKR";
        public string? ReceiptHeader { get; set; }
        public string? ReceiptFooter { get; set; }
        public string? LogoPath { get; set; }
        public decimal? MaxDiscountPercent { get; set; }

        /// <summary>1 to 120 months; empty keeps the current setting.</summary>
        public int? ActivityLogMonths { get; set; }
    }
}
