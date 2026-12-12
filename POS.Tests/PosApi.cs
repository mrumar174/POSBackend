using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using POS.DTOs.Auth
;
using POS.Entities.Data;
using POS.Web.BackgroundServices;
using POS.Web.Setup;

namespace POS.Tests
{
    /// <summary>The real API with a test database. All test classes share one, because starting it takes a while.</summary>
    public sealed class PosApi : WebApplicationFactory<Program>, IAsyncLifetime
    {
        private const string Password = "Test-Pass-123!";

        private readonly TestDatabase _database = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("Jwt:Key", Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)));
            builder.UseSetting("Jwt:Issuer", "tests");
            builder.UseSetting("Jwt:Audience", "tests");
            builder.UseSetting("Jwt:ExpiryMinutes", "60");
            builder.UseSetting("FileLog:Folder", Path.Combine(Path.GetTempPath(), "pos-tests-logs"));
            _database.Use(builder);

            builder.ConfigureServices(services =>
            {
                services.Remove(services.Single(s => s.ImplementationType == typeof(AutoBackupHostedService)));
                services.AddSingleton<IStartupFilter, NewAddressPerRequest>();
            });
        }

        /// <summary>The first business on this installation. It belongs to the platform owner.</summary>
        public ApiUser Owner { get; private set; } = default!;

        /// <summary>The same steps as a new installation, see "Set up" in the README.</summary>
        public async Task InitializeAsync()
        {
            await UseDbAsync(_database.CreateAsync);

            using var client = CreateClient();
            var signup = await client.PostAsJsonAsync("/api/Auth/signup", new TenantSignupDto
            {
                BusinessName = "Owner", OwnerName = "Owner", ContactNo = "0300", AdminUserName = "owner", AdminFullName = "Owner", AdminPassword = Password
            });
            Assert.True(signup.IsSuccessStatusCode, await signup.Content.ReadAsStringAsync());

            var tenantId = await ReadDbAsync(db => db.Tenants.IgnoreQueryFilters().Select(t => t.Id).SingleAsync());
            Assert.Equal(0, await SetupPermissionsCommand.RunAsync(Services,
                ["setup-permissions", "--platform-tenant", tenantId.ToString(), "--platform-role", "Admin", "--apply"]));
            Owner = await ApiUser.LoginAsync(this, tenantId, "owner", Password);
        }

        async Task IAsyncLifetime.DisposeAsync()
        {
            await UseDbAsync(_database.DropAsync);
            await base.DisposeAsync();
        }

        /// <summary>Direct access to the database, without a logged-in user. Use IgnoreQueryFilters to read shop data.</summary>
        public async Task UseDbAsync(Func<ApplicationDbContext, Task> action)
        {
            using var scope = Services.CreateScope();
            await action(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
        }

        public async Task<T> ReadDbAsync<T>(Func<ApplicationDbContext, Task<T>> read)
        {
            using var scope = Services.CreateScope();
            return await read(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
        }

        /// <summary>Logins are limited per IP address. Every test request comes from another one.</summary>
        private sealed class NewAddressPerRequest : IStartupFilter
        {
            private int _last;

            public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
            {
                app.Use((context, rest) =>
                {
                    context.Connection.RemoteIpAddress = new IPAddress(BitConverter.GetBytes(0x0A000000 + Interlocked.Increment(ref _last)));
                    return rest(context);
                });
                next(app);
            };
        }
    }

    [CollectionDefinition(Name)]
    public sealed class ApiCollection : ICollectionFixture<PosApi>
    {
        public const string Name = "POS API";
    }
}
