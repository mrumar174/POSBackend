namespace POS.Entities.IServices
{
    /// <summary>
    /// One writer at a time per shop for everything that reads stock or balances and then changes them.
    /// Call it as the first step inside the database transaction; it is released when that ends.
    /// </summary>
    public interface IShopLock
    {
        Task AcquireAsync(int shopId);
    }
}
