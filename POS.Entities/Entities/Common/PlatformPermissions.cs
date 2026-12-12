namespace POS.Entities.Common
{
    /// <summary>
    /// Permissions that reach beyond a single tenant (all tenants, the global permission
    /// list, whole-database backups). Only the platform owner may hold or grant them.
    /// </summary>
    public static class PlatformPermissions
    {
        /// <summary>Holding this permission is what makes a user a platform administrator.</summary>
        public const string ManageTenants = "Tenants.Manage";

        private static readonly string[] Prefixes = { "Tenants.", "Permissions.", "Backups." };

        public static bool IsPlatformOnly(string? permissionName) =>
            permissionName != null &&
            Prefixes.Any(p => permissionName.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }
}
