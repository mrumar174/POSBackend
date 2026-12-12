using POS.Entities.Finance;
using POS.Entities.Common;
using POS.Entities.Sales;
using POS.Entities.Settings;

namespace POS.Entities.Customers
{
    /// <summary>
    /// Shop-scoped: credit transaction occurred at a specific branch till.
    /// </summary>
    public class CustomerCredit : ShopAuditableEntity
    {
        public string CreditNo { get; set; } = default!;

        public int CustomerId { get; set; }
        public Customer Customer { get; set; } = default!;

        public int? SaleId { get; set; }
        public Sale? Sale { get; set; }

        public int? SaleReturnId { get; set; }
        public SaleReturn? SaleReturn { get; set; }
        public DateTime TransactionDate { get; set; } = DateTime.Now;
        public CustomerCreditType Type { get; set; } = CustomerCreditType.Credit;
        public decimal Amount { get; set; }

        public int? PaymentMethodId { get; set; }
        public PaymentMethod? PaymentMethod { get; set; }

        public int? RegisterSessionId { get; set; }
        public RegisterSession? RegisterSession { get; set; }
        public string? ReferenceNo { get; set; }
        public string? Remarks { get; set; }
    }
}
