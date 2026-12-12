using POS.Entities.Catalog;
using POS.Entities.Common;
using POS.Entities.Entities.Catalog;

namespace POS.Entities.Sales
{
    [NotLogged]
    public class SaleDetail : ShopAuditableEntity
    {
        public int SaleId { get; set; }
        public Sale Sale { get; set; } = default!;

        public int ProductId { get; set; }
        public Product Product { get; set; } = default!;

        public decimal Quantity { get; set; }

        /// <summary>The pack of this line, if any: Quantity and the price are then per pack.</summary>
        public int? PackId { get; set; }
        public ProductPack? Pack { get; set; }

        /// <summary>Pieces in one unit of this line (1 without a pack), saved with it. See Packs.Pieces.</summary>
        public decimal PiecesPerPack { get; set; } = 1;
        public decimal SalePrice { get; set; }
        public DiscountType DiscountType { get; set; } = DiscountType.Flat;
        public decimal DiscountValue { get; set; }
        public decimal Discount { get; set; }
        public decimal Tax { get; set; }
        public decimal Total { get; set; }
        /// <summary>What one unit cost the shop when it was sold. Later price changes don't touch it.</summary>
        public decimal UnitCost { get; set; }
        public int? BatchId { get; set; }
        public ProductBatch? Batch { get; set; }
    }
}
