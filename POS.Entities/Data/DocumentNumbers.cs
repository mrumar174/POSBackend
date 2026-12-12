using Microsoft.EntityFrameworkCore;
using POS.Entities.Common;

namespace POS.Entities.Data
{
    public static class DocumentNumbers
    {
        /// <summary>
        /// The next number, such as INV-00042. Call it inside the transaction that saves the document and
        /// after taking the shop lock. It is saved together with the document, so a failed save leaves no gap.
        /// </summary>
        /// <param name="used">All numbers of this kind in the shop, deleted documents included.</param>
        public static async Task<string> NextAsync(
            ApplicationDbContext db, int shopId, string documentType, string prefix, IQueryable<string> used)
        {
            var start = prefix + "-";
            string Format(int number) => $"{start}{number:D5}";

            var counter = await db.DocumentNumbers.FindAsync(shopId, documentType, prefix);
            if (counter is null)
            {
                // First time for this prefix: continue after the highest number that already exists.
                var existing = await used.Where(no => no.StartsWith(start)).ToListAsync();
                counter = new DocumentNumber
                {
                    ShopId = shopId,
                    DocumentType = documentType,
                    Prefix = prefix,
                    LastNumber = existing
                        .Select(no => int.TryParse(no.AsSpan(start.Length), out var number) ? number : 0)
                        .DefaultIfEmpty(0)
                        .Max()
                };
                db.DocumentNumbers.Add(counter);
            }

            // Normally true at once. It only counts on if somebody added documents outside this app.
            string next;
            do { next = Format(++counter.LastNumber); }
            while (await used.AnyAsync(no => no == next));

            return next;
        }
    }
}
