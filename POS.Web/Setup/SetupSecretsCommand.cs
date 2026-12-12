using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration.UserSecrets;

namespace POS.Web.Setup
{
    /// <summary>
    /// dotnet run --project POS.Web -- setup-secrets
    ///
    /// Moves the connection string out of appsettings.json into this computer's .NET user
    /// secrets, creates a new random JWT key there, and blanks both values in appsettings.json.
    /// Secret values are never printed. Safe to run again: existing secrets are kept.
    /// </summary>
    public static class SetupSecretsCommand
    {
        private const string UserSecretsId = "bravik-pos-web"; // must match POS.Web.csproj
        private const string ConnectionKey = "ConnectionStrings:DefaultConnection";
        private const string JwtKey = "Jwt:Key";

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public static bool IsRequested(string[] args) => args.Length > 0 && args[0] == "setup-secrets";

        public static int Run(string projectFolder)
        {
            var settingsPath = Path.Combine(projectFolder, "appsettings.json");
            if (!File.Exists(settingsPath) || !File.Exists(Path.Combine(projectFolder, "POS.Web.csproj")))
            {
                Console.WriteLine("appsettings.json was not found. Run this command with 'dotnet run --project POS.Web'.");
                return 1;
            }

            var settings = JsonNode.Parse(File.ReadAllText(settingsPath))!.AsObject();
            var secretsPath = PathHelper.GetSecretsPathFromSecretsId(UserSecretsId);
            var secrets = File.Exists(secretsPath)
                ? JsonNode.Parse(File.ReadAllText(secretsPath))!.AsObject()
                : new JsonObject();

            var connection = settings["ConnectionStrings"]?["DefaultConnection"]?.GetValue<string>();
            if (HasValue(secrets, ConnectionKey))
            {
                Console.WriteLine("Connection string: already in user secrets, kept.");
            }
            else if (!string.IsNullOrWhiteSpace(connection))
            {
                secrets[ConnectionKey] = connection;
                Console.WriteLine("Connection string: moved to user secrets.");
            }
            else
            {
                Console.WriteLine("Connection string: none found. Set ConnectionStrings:DefaultConnection in user secrets yourself.");
            }

            if (HasValue(secrets, JwtKey))
            {
                Console.WriteLine("JWT key: already in user secrets, kept.");
            }
            else
            {
                secrets[JwtKey] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
                Console.WriteLine("JWT key: new random key created. Everyone has to log in again.");
            }

            // Write the secrets first, so nothing is lost if the second write fails.
            Directory.CreateDirectory(Path.GetDirectoryName(secretsPath)!);
            File.WriteAllText(secretsPath, secrets.ToJsonString(JsonOptions));

            if (settings["ConnectionStrings"] is JsonObject connections && HasValue(secrets, ConnectionKey))
                connections["DefaultConnection"] = "";
            if (settings["Jwt"] is JsonObject jwt)
                jwt["Key"] = "";
            File.WriteAllText(settingsPath, settings.ToJsonString(JsonOptions) + Environment.NewLine);

            Console.WriteLine("appsettings.json: both values are now empty.");
            Console.WriteLine($"Secrets file: {secretsPath}");
            Console.WriteLine("Next: change the SQL password in SQL Server, then update it in that file.");
            return 0;
        }

        private static bool HasValue(JsonObject json, string key) =>
            !string.IsNullOrWhiteSpace(json[key]?.GetValue<string>());
    }
}
