using POS.Entities.Entities.Catalog;
using POS.Entities.Catalog;
using POS.Entities.Common;

namespace POS.Entities.Sales
{
    [NotLogged]
    public class SaleReturnDetail : ShopAuditableEntity
    {
        public int SaleReturnId { get; set; }
        public SaleReturn SaleReturn { get; set; } = default!;

        public int ProductId { get; set; }
        public Product Product { get; set; } = default!;

        public decimal Quantity { get; set; }

        /// <summary>The pack of this line, if any: Quantity and the price are then per pack.</summary>
        public int? PackId { get; set; }
        public ProductPack? Pack { get; set; }

        /// <summary>Pieces in one unit of this line (1 without a pack), saved with it. See Packs.Pieces.</summary>
        public decimal PiecesPerPack { get; set; } = 1;
        public decimal SalePrice { get; set; }
        public decimal Discount { get; set; }
        public decimal Tax { get; set; }
        public decimal Total { get; set; }
        public int? SaleDetailId { get; set; }
        public SaleDetail? SaleDetail { get; set; }
        public int? BatchId { get; set; }
        public ProductBatch? Batch { get; set; }
        /// <summary>Copied from the sold line, see SaleDetail.UnitCost.</summary>
        public decimal UnitCost { get; set; }
        /// <summary>Damaged or expired goods are refunded but not put back into stock.</summary>
        public bool IsDamaged { get; set; }
    }
}
