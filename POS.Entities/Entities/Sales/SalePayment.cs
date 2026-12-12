using POS.Entities.Common;
using POS.Entities.Settings;

namespace POS.Entities.Sales
{
    /// <summary>
    /// Shop-scoped: individual tender/payment line for a sale, enabling split payments
    /// (e.g. part Cash, part Card) against a single invoice.
    /// </summary>
    [NotLogged]
    public class SalePayment : ShopAuditableEntity
    {
        public int SaleId { get; set; }
        public Sale Sale { get; set; } = default!;

        public int PaymentMethodId { get; set; }
        public PaymentMethod PaymentMethod { get; set; } = default!;

        public decimal Amount { get; set; }
        public string? ReferenceNo { get; set; }
    }
}
