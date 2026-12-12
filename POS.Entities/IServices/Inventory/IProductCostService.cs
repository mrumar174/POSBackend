namespace POS.Entities.IServices.Inventory
{
    public interface IProductCostService
    {
        /// <summary>
        /// Cost of one unit without tax: the purchase cost of its batch, otherwise the shop's average
        /// purchase cost of the product, otherwise the purchase price on the product.
        /// </summary>
        Task<Dictionary<(int ProductId, int? BatchId), decimal>> GetUnitCostsAsync(IEnumerable<(int ProductId, int? BatchId)> items);
    }
}
