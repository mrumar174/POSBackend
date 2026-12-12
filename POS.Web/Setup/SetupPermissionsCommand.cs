using System.Reflection;
using Microsoft.EntityFrameworkCore;
using POS.Entities.Common;
using POS.Entities.Data;
using POS.Entities.Identity;
using POS.Web.Authorization;

namespace POS.Web.Setup
{
    /// <summary>
    /// dotnet run --project POS.Web -- setup-permissions --platform-tenant 1 --platform-role SuperAdmin
    ///
    /// Creates the permissions the API now checks and gives them to the existing roles, so people
    /// keep the access they need. Also removes platform permissions (tenants, permissions, backups)
    /// from every role except the platform role. On an empty database it creates all permissions.
    /// Shows the changes only; add --apply to save them.
    /// </summary>
    public static class SetupPermissionsCommand
    {
        private static readonly (string Name, string Description)[] Required =
        {
            (PlatformPermissions.ManageTenants, "Manage all tenants (platform owner only)"),
            ("Permissions.Create", "Create permissions (platform owner only)"),
            ("Backups.Manage", "Create and download full database backups (platform owner only)"),
            ("Reports.View", "View reports"),
            ("Reports.Profit", "View profit, cost and stock value"),
            ("Customers.Create", "Add customers"),
            ("Customers.Edit", "Edit customers"),
            ("Customers.Delete", "Delete customers"),
            ("CustomerCredits.Create", "Record customer credit and payments"),
            ("CustomerCredits.Delete", "Delete customer credit and payments"),
            ("Shops.Manage", "Create, edit and delete shops and assign users to them"),
            ("Register.Use", "Open and close your own shift"),
            ("Register.Manage", "View and close every cashier's shift"),
            ("Purchases.View", "View purchases and purchase returns"),
            ("Sales.ChangePrice", "Sell at another price than the product's price"),
            ("Sales.ExtraDiscount", "Give more discount than the limit in company settings"),
            ("SaleReturns.NoInvoice", "Take a return without the original invoice"),
            ("Products.Import", "Import products and opening stock from Excel"),
            ("ActivityLog.View", "See the activity log: who changed what, logins and deleted bills")
        };

        public static bool IsRequested(string[] args) => args.Length > 0 && args[0] == "setup-permissions";

        public static async Task<int> RunAsync(IServiceProvider services, string[] args)
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            // No user is logged in here, so the tenant filters have to be switched off.
            var roles = await db.Roles.IgnoreQueryFilters()
                .Include(r => r.RolePermissions).ThenInclude(rp => rp.Permission)
                .Where(r => r.IsActive)
                .OrderBy(r => r.TenantId).ThenBy(r => r.Name)
                .ToListAsync();
            var tenants = await db.Tenants.IgnoreQueryFilters().ToDictionaryAsync(t => t.Id, t => t.BusinessName);

            var roleName = GetOption(args, "--platform-role");
            var platformRole = int.TryParse(GetOption(args, "--platform-tenant"), out var tenantId)
                ? roles.FirstOrDefault(r => r.TenantId == tenantId &&
                    string.Equals(r.Name, roleName, StringComparison.OrdinalIgnoreCase))
                : null;

            if (platformRole is null)
            {
                Console.WriteLine("Say which role is yours, the platform owner's:");
                Console.WriteLine("  dotnet run --project POS.Web -- setup-permissions --platform-tenant <id> --platform-role <name>");
                Console.WriteLine();
                Console.WriteLine("Roles in this database:");
                foreach (var r in roles)
                    Console.WriteLine($"  tenant {r.TenantId} ({tenants.GetValueOrDefault(r.TenantId)}): {r.Name}");
                return 1;
            }

            var apply = args.Contains("--apply");
            var changes = 0;

            // 1. Create what is missing, and bring back what was soft-deleted (names are unique).
            var permissions = await db.Permissions.IgnoreQueryFilters().ToListAsync();
            var created = new List<string>();
            foreach (var (name, description) in Required.Concat(CheckedByTheApi()))
            {
                var existing = permissions.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
                if (existing is { IsActive: true }) continue;

                changes++;
                created.Add(name);
                Console.WriteLine($"+ create permission {name}");
                if (existing is not null)
                {
                    existing.IsActive = true;
                    existing.DeletedOn = null;
                    existing.DeletedBy = null;
                    continue;
                }

                var permission = new Permission { Name = name, Module = name.Split('.')[0], Description = description };
                db.Permissions.Add(permission);
                permissions.Add(permission);
            }

            // 2. Give each role what it needs, 3. take platform permissions away from the others.
            foreach (var role in roles)
            {
                var label = $"tenant {role.TenantId} ({tenants.GetValueOrDefault(role.TenantId)}), role {role.Name}";
                var held = role.RolePermissions.Select(rp => rp.Permission.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

                foreach (var name in NewPermissionsFor(role, held, platformRole, created).Where(n => !held.Contains(n)))
                {
                    changes++;
                    Console.WriteLine($"+ {label}: give {name}");
                    role.RolePermissions.Add(new RolePermission
                    {
                        Role = role,
                        Permission = permissions.First(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                    });
                }

                if (role == platformRole) continue;

                foreach (var rp in role.RolePermissions
                             .Where(rp => PlatformPermissions.IsPlatformOnly(rp.Permission.Name)).ToList())
                {
                    changes++;
                    Console.WriteLine($"- {label}: remove {rp.Permission.Name}");
                    db.RolePermissions.Remove(rp);
                }
            }

            // Only reported: which side is wrong needs a person to decide. Login ignores these links.
            var foreignRoles = await db.UserRoles.IgnoreQueryFilters()
                .Where(ur => ur.User.TenantId != ur.Role.TenantId)
                .Select(ur => new { ur.User.UserName, UserTenant = ur.User.TenantId, RoleTenant = ur.Role.TenantId, Role = ur.Role.Name })
                .ToListAsync();
            foreach (var f in foreignRoles)
                Console.WriteLine($"! user {f.UserName} (tenant {f.UserTenant}) has the role {f.Role} of tenant {f.RoleTenant}. Please check this user.");

            if (changes == 0)
            {
                Console.WriteLine("Nothing to change.");
                return 0;
            }

            if (!apply)
            {
                Console.WriteLine();
                Console.WriteLine($"{changes} change(s) found, nothing saved yet. Run the same command with --apply to save them.");
                return 0;
            }

            await db.SaveChangesAsync();
            Console.WriteLine();
            Console.WriteLine($"{changes} change(s) saved. Everyone must log in again to get their new permissions.");
            return 0;
        }

        /// <summary>Every other permission on a controller. A database that is in use already has them.</summary>
        private static IEnumerable<(string Name, string Description)> CheckedByTheApi() =>
            typeof(Program).Assembly.GetTypes()
                .SelectMany(t => t.GetMethods().Cast<MemberInfo>().Append(t))
                .SelectMany(m => m.GetCustomAttributes<RequirePermissionAttribute>())
                .SelectMany(a => a.AnyOf)
                .Distinct()
                .Except(Required.Select(r => r.Name))
                .Order()
                .Select(name => (name, name.Replace(".", ": ")));

        /// <param name="created">Permissions nobody could have until now, so administrators get them.</param>
        private static IEnumerable<string> NewPermissionsFor(Role role, HashSet<string> held, Role platformRole, List<string> created)
        {
            var all = Required.Select(r => r.Name).Union(created);
            if (role == platformRole) return all;

            // Whoever can edit roles is a tenant administrator.
            if (held.Contains("Roles.Edit")) return all.Where(n => !PlatformPermissions.IsPlatformOnly(n));

            var result = new List<string>();
            if (held.Contains("Sales.Create"))
                result.AddRange(new[] { "Register.Use", "Customers.Create", "CustomerCredits.Create" });
            if (held.Contains("Sales.Edit"))
                result.AddRange(new[] { "Sales.ChangePrice", "Sales.ExtraDiscount" });
            if (held.Contains("Products.Create"))
                result.Add("Products.Import");
            if (held.Contains("SaleReturns.Edit"))
                result.Add("SaleReturns.NoInvoice");
            if (held.Any(h => h.StartsWith("Purchases.") || h.StartsWith("PurchaseReturns.") || h.StartsWith("SupplierPayments.")))
                result.Add("Purchases.View");
            return result;
        }

        private static string? GetOption(string[] args, string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
    }
}
