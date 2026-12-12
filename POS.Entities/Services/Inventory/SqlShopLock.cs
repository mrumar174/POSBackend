using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using POS.Entities.Data;
using POS.Entities.IServices;

namespace POS.Entities.Services
{
    public class SqlShopLock : IShopLock
    {
        private const int TimeoutMs = 10_000;
        private readonly ApplicationDbContext _db;

        public SqlShopLock(ApplicationDbContext db) => _db = db;

        public async Task AcquireAsync(int shopId)
        {
            if (_db.Database.CurrentTransaction is null)
                throw new InvalidOperationException("The shop lock needs an open transaction.");

            var result = new SqlParameter("@result", SqlDbType.Int) { Direction = ParameterDirection.Output };
            await _db.Database.ExecuteSqlRawAsync(
                "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = @timeout;",
                result,
                new SqlParameter("@resource", $"stock-{shopId}"),
                new SqlParameter("@timeout", TimeoutMs));

            if ((int)result.Value < 0)
                throw new InvalidOperationException("The till is busy. Please try again.");
        }
    }
}
