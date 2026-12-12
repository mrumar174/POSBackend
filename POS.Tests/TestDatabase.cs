using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using POS.Entities.Data;

namespace POS.Tests
{
    /// <summary>
    /// A new, empty SQL Server database for one test run. It always has its own name, so the tests
    /// can never touch the real one. Another server: set the environment variable POS_TEST_SQL.
    /// </summary>
    public sealed class TestDatabase
    {
        private const string DefaultServer = @"Server=.\SQLEXPRESS;Integrated Security=True;TrustServerCertificate=True";

        private readonly string _connectionString;

        public TestDatabase()
        {
            var server = Environment.GetEnvironmentVariable("POS_TEST_SQL");
            _connectionString = new SqlConnectionStringBuilder(string.IsNullOrWhiteSpace(server) ? DefaultServer : server)
            {
                InitialCatalog = $"POS_Tests_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}"
            }.ConnectionString;
        }

        public void Use(IWebHostBuilder builder) => builder.UseSetting("ConnectionStrings:DefaultConnection", _connectionString);

        /// <summary>Runs every migration, so this also tests that they work on an empty database.</summary>
        public Task CreateAsync(ApplicationDbContext db) => db.Database.MigrateAsync();

        public Task DropAsync(ApplicationDbContext db) => db.Database.EnsureDeletedAsync();
    }
}
