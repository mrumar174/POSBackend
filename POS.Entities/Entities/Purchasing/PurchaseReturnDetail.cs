using POS.Entities.Catalog;
using POS.Entities.Common;

namespace POS.Entities.Purchasing
{
    [NotLogged]
    public class PurchaseReturnDetail : ShopAuditableEntity
    {
        public int PurchaseReturnId { get; set; }
        public PurchaseReturn PurchaseReturn { get; set; } = default!;

        public int ProductId { get; set; }
        public Product Product { get; set; } = default!;

        public decimal Quantity { get; set; }

        /// <summary>The pack of this line, if any: Quantity and the price are then per pack.</summary>
        public int? PackId { get; set; }
        public ProductPack? Pack { get; set; }

        /// <summary>Pieces in one unit of this line (1 without a pack), saved with it. See Packs.Pieces.</summary>
        public decimal PiecesPerPack { get; set; } = 1;
        public decimal PurchasePrice { get; set; }
        public decimal Discount { get; set; }
        public decimal Tax { get; set; }
        public decimal Total { get; set; }
    }
}
