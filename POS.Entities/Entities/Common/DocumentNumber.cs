namespace POS.Entities.Common
{
    /// <summary>The last number given out per shop, kind of document and prefix.</summary>
    public class DocumentNumber
    {
        public int ShopId { get; set; }
        public string DocumentType { get; set; } = default!;
        public string Prefix { get; set; } = default!;
        public int LastNumber { get; set; }
    }
}
