using Microsoft.EntityFrameworkCore;
using POS.Entities.Catalog;
using POS.Entities.Data;

namespace POS.Entities.Services.Catalog
{
    /// <summary>
    /// The one place that turns a line into pieces: every sale, purchase and return calls Pieces before stock is
    /// checked or booked. In database queries the same is written as Quantity * PiecesPerPack.
    /// </summary>
    public static class Packs
    {
        public static decimal Pieces(decimal quantity, decimal piecesPerPack) => quantity * piecesPerPack;

        /// <summary>The pieces a line moves.</summary>
        public static decimal Pieces(this POS.Entities.Sales.SaleDetail line) => Pieces(line.Quantity, line.PiecesPerPack);
        public static decimal Pieces(this POS.Entities.Sales.SaleReturnDetail line) => Pieces(line.Quantity, line.PiecesPerPack);
        public static decimal Pieces(this POS.Entities.Purchasing.PurchaseDetail line) => Pieces(line.Quantity, line.PiecesPerPack);
        public static decimal Pieces(this POS.Entities.Purchasing.PurchaseReturnDetail line) => Pieces(line.Quantity, line.PiecesPerPack);
    }

    /// <summary>The packs that the lines of one document use, checked against their products.</summary>
    public sealed class PackSizes
    {
        private readonly Dictionary<int, ProductPack> _packs;
        private readonly Dictionary<(int ProductId, int PackId), decimal> _saved;

        private PackSizes(Dictionary<int, ProductPack> packs, Dictionary<(int, int), decimal> saved)
        {
            _packs = packs;
            _saved = saved;
        }

        /// <param name="saved">Lines of the bill as it was: an edited bill keeps the pieces it was saved with,
        /// also for a pack that was changed or deleted since.</param>
        public static async Task<PackSizes> LoadAsync(ApplicationDbContext db, IEnumerable<(int ProductId, int? PackId)> lines,
            IEnumerable<(int ProductId, int? PackId, decimal PiecesPerPack)>? saved = null)
        {
            var list = lines.ToList();
            var savedSizes = (saved ?? []).Where(s => s.PackId != null)
                .GroupBy(s => (s.ProductId, s.PackId!.Value))
                .ToDictionary(g => g.Key, g => g.First().PiecesPerPack);

            var ids = list.Where(l => l.PackId != null).Select(l => l.PackId!.Value).Distinct().ToList();
            var packs = ids.Count == 0 ? new Dictionary<int, ProductPack>()
                : await db.ProductPacks.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);

            foreach (var (productId, packId) in list)
            {
                if (packId is not int id || savedSizes.ContainsKey((productId, id))) continue;
                if (!packs.TryGetValue(id, out var pack))
                    throw new InvalidOperationException("One of the packs does not exist any more. Choose the pack again.");
                if (pack.ProductId != productId)
                    throw new InvalidOperationException($"The pack '{pack.Name}' belongs to another product.");
            }
            return new PackSizes(packs, savedSizes);
        }

        public decimal PiecesPer(int productId, int? packId) =>
            packId is not int id ? 1
            : _saved.TryGetValue((productId, id), out var saved) ? saved
            : _packs[id].PiecesPerPack;

        public ProductPack? Pack(int? packId) => packId is int id ? _packs.GetValueOrDefault(id) : null;
    }
}
