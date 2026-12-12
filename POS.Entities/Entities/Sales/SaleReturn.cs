using POS.Entities.Finance;
using POS.Entities.Settings;
using POS.Entities.Common;

namespace POS.Entities.Sales
{
    public class SaleReturn : ShopAuditableEntity
    {
        public string ReturnNo { get; set; } = default!;

        public int? SaleId { get; set; }
        public Sale? Sale { get; set; }

        public DateTime ReturnDate { get; set; } = DateTime.Now;

        public decimal SubTotal { get; set; }
        public decimal Discount { get; set; }
        public decimal Tax { get; set; }
        public decimal GrandTotal { get; set; }

        /// <summary>Taken off what was still unpaid on the invoice.</summary>
        public decimal DueReduced { get; set; }
        /// <summary>Taken off the customer's balance (its CustomerCredit row has type Return).</summary>
        public decimal BalanceReduced { get; set; }
        /// <summary>Given back to the customer through RefundMethod.</summary>
        public decimal RefundAmount { get; set; }
        public int? RefundMethodId { get; set; }
        public PaymentMethod? RefundMethod { get; set; }
        public int? RegisterSessionId { get; set; }
        public RegisterSession? RegisterSession { get; set; }
        public string? Remarks { get; set; }

        public ICollection<SaleReturnDetail> SaleReturnDetails { get; set; } = new List<SaleReturnDetail>();
    }
}
