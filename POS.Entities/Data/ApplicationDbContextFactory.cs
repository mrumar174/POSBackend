using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using POS.Entities.Common;

namespace POS.Entities.Data
{
    public class ApplicationDbContextFactory : IDesignTimeDbContextFactory<ApplicationDbContext>
    {
        public ApplicationDbContext CreateDbContext(string[] args)
        {
            var basePath = Path.Combine(Directory.GetCurrentDirectory(), "..", "POS.Web");

            var configuration = new ConfigurationBuilder()
                .SetBasePath(basePath)
                .AddJsonFile("appsettings.json", optional: false)
                .AddJsonFile("appsettings.Development.json", optional: true)
                .AddJsonFile(GetUserSecretsPath(), optional: true)
                .Build();

            // An environment variable wins, so migrations can run with their own SQL login.
            var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
            if (string.IsNullOrWhiteSpace(connectionString))
                connectionString = configuration.GetConnectionString("DefaultConnection");

            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException(
                    "DefaultConnection was not found. Set it in the POS.Web user secrets or in the " +
                    "ConnectionStrings__DefaultConnection environment variable.");

            var optionsBuilder = new DbContextOptionsBuilder<ApplicationDbContext>();

            optionsBuilder.UseSqlServer(connectionString);

            return new ApplicationDbContext(
                optionsBuilder.Options,
                new DesignTimeCurrentUserService());
        }

        // Must match <UserSecretsId> in POS.Web.csproj.
        private const string UserSecretsId = "bravik-pos-web";

        private static string GetUserSecretsPath()
        {
            var appData = Environment.GetEnvironmentVariable("APPDATA");
            return !string.IsNullOrEmpty(appData)
                ? Path.Combine(appData, "Microsoft", "UserSecrets", UserSecretsId, "secrets.json")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".microsoft", "usersecrets", UserSecretsId, "secrets.json");
        }
    }

    internal class DesignTimeCurrentUserService : ICurrentUserService
    {
        public int TenantId => 1;

        public int? ShopId => 1;

        public int? UserId => 1;

        public bool IsAuthenticated => false;

        public bool IsPlatformAdmin => false;

        public bool HasPermission(string permission) => false;
    }
}