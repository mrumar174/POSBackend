using POS.Entities.Common;
using POS.Entities.Customers;
using POS.Entities.Finance;
using POS.Entities.Settings;

namespace POS.Entities.Sales
{
    /// <summary>
    /// Shop-scoped: the POS invoice header, tied to the till/branch that made
    /// the sale. InvoiceNo uniqueness becomes UQ(ShopId, InvoiceNo) so every
    /// branch can run its own SAL-00001 sequence independently.
    /// </summary>
    public class Sale : ShopAuditableEntity
    {
        public string InvoiceNo { get; set; } = default!;
        public int? CustomerId { get; set; }
        public Customer? Customer { get; set; }
        public string? CustomerName { get; set; }
        public DateTime SaleDate { get; set; } = DateTime.Now;
        public decimal SubTotal { get; set; }
        public DiscountType DiscountType { get; set; } = DiscountType.Flat;
        public decimal DiscountValue { get; set; }
        public decimal Discount { get; set; }
        public decimal Tax { get; set; }
        public decimal GrandTotal { get; set; }
        public decimal PaidAmount { get; set; }
        public decimal DueAmount { get; set; }
        public decimal ChangeAmount { get; set; }

        public int? PaymentMethodId { get; set; }
        public PaymentMethod? PaymentMethod { get; set; }

        /// <summary>Sent by the till, one per bill, so a repeated request never saves the bill twice.</summary>
        public Guid? RequestId { get; set; }

        public int? RegisterSessionId { get; set; }
        public RegisterSession? RegisterSession { get; set; }

        public SaleStatus Status { get; set; } = SaleStatus.Completed;
        public string? HoldReference { get; set; }

        public string? Remarks { get; set; }

        public ICollection<SaleDetail> SaleDetails { get; set; } = new List<SaleDetail>();
        public ICollection<SalePayment> SalePayments { get; set; } = new List<SalePayment>();
        public ICollection<SaleReturn> SaleReturns { get; set; } = new List<SaleReturn>();
        public ICollection<CustomerCredit> CustomerCredits { get; set; } = new List<CustomerCredit>();
    }
}
