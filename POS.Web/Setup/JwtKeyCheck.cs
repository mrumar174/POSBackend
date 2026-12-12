using System.Text;

namespace POS.Web.Setup
{
    /// <summary>Stops the API from starting with a missing, short or placeholder signing key.</summary>
    public static class JwtKeyCheck
    {
        private const string HowToFix =
            "Run 'dotnet run --project POS.Web -- setup-secrets' in development, " +
            "or set the Jwt__Key environment variable on the server.";

        public static string GetValidKey(IConfiguration configuration, IHostEnvironment environment)
        {
            var key = configuration["Jwt:Key"];

            if (string.IsNullOrWhiteSpace(key))
                throw new InvalidOperationException($"Jwt:Key is missing. {HowToFix}");

            if (Encoding.UTF8.GetByteCount(key) < 32)
                throw new InvalidOperationException($"Jwt:Key must be at least 32 bytes long. {HowToFix}");

            if (IsPlaceholder(key))
            {
                if (!environment.IsDevelopment())
                    throw new InvalidOperationException($"Jwt:Key is still the placeholder value. {HowToFix}");

                Console.WriteLine($"WARNING: Jwt:Key is still the placeholder value. {HowToFix}");
            }

            return key;
        }

        public static bool IsPlaceholder(string key) =>
            key.Contains("replace", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("secret", StringComparison.OrdinalIgnoreCase);
    }
}
