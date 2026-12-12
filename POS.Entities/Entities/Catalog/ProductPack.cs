using POS.Entities.Common;

namespace POS.Entities.Catalog
{
    /// <summary>
    /// A way to sell or buy a product in more than one piece, such as a carton of 24. Stock is always counted in
    /// the product's own unit; a line in a pack saves PiecesPerPack, so changing the pack later leaves old bills alone.
    /// </summary>
    public class ProductPack : TenantAuditableEntity
    {
        public int ProductId { get; set; }
        public Product Product { get; set; } = default!;

        public string Name { get; set; } = default!;
        public decimal PiecesPerPack { get; set; }
        public string? Barcode { get; set; }

        /// <summary>Price of one pack. When empty, the product's price times the pieces.</summary>
        public decimal? SalePrice { get; set; }
    }
}
