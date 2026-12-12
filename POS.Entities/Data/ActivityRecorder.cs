using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using POS.Entities.Common;
using POS.Entities.Identity;
using POS.Entities.Tenancy;

namespace POS.Entities.Data
{
    /// <summary>
    /// Turns the changes of one SaveChanges into activity log entries, so every feature is logged without extra code.
    /// <see cref="Collect"/> runs before the audit stamps are set (a delete is still a delete then); <see cref="Finish"/>
    /// after the save when new rows need their ids.
    /// </summary>
    internal sealed class ActivityRecorder
    {
        /// <summary>More changes of one kind in one save (an import, a new tenant) become one entry.</summary>
        private const int GroupAbove = 50;
        private const int MaxValueLength = 200;
        private const int MaxSummaryLength = 500;

        private static readonly HashSet<string> NotShown = new(StringComparer.Ordinal)
        {
            "Id", "TenantId", "ShopId", nameof(AuditableEntity.AddedBy), nameof(AuditableEntity.AddedOn),
            nameof(AuditableEntity.UpdatedBy), nameof(AuditableEntity.UpdatedOn), nameof(AuditableEntity.DeletedBy),
            nameof(AuditableEntity.DeletedOn), nameof(AuditableEntity.IsActive), "RequestId", "RowVersion"
        };

        /// <summary>Never written to the log, whatever the table: only "(hidden)" shows that it changed.</summary>
        private static readonly string[] Secret = { "password", "hash", "token", "secret", "salt", "apikey", "otp" };

        /// <summary>The field that names a record, in order of preference.</summary>
        private static readonly string[] NameFields =
        {
            "InvoiceNo", "ReturnNo", "CreditNo", "PaymentNo", "AdjustmentNo", "SessionNo", "ExpenseNo", "TransactionNo",
            "ReferenceNo", "Name", "FullName", "UserName", "CompanyName", "ShortName", "Title", "ProductCode", "Barcode"
        };

        private static readonly string[] AmountFields = { "GrandTotal", "RefundAmount", "TotalAmount", "Amount" };

        private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

        private readonly ApplicationDbContext _db;
        private readonly ICurrentUserService _user;
        private readonly List<Pending> _pending = new();
        private readonly List<ActivityLog> _deferred = new();

        private ActivityRecorder(ApplicationDbContext db, ICurrentUserService user)
        {
            _db = db;
            _user = user;
        }

        public bool HasWork => _pending.Count > 0 || _deferred.Count > 0;

        /// <summary>True when an entry waits for an id that the database gives out on insert.</summary>
        public bool NeedsKeys { get; private set; }

        private sealed class Pending
        {
            public EntityEntry? Entry;
            public string Action = default!;
            public string Entity = default!;
            public string? Record;
            public string? Summary;
            public Dictionary<string, object?>? Before;
            public Dictionary<string, object?>? After;
            public int? ShopId;
            public int TenantId;
            public Func<string?>? RecordId;
        }

        public static ActivityRecorder Collect(ApplicationDbContext db, ICurrentUserService user)
        {
            var recorder = new ActivityRecorder(db, user);
            recorder.CollectChanges();
            return recorder;
        }

        private void CollectChanges()
        {
            var entries = _db.ChangeTracker.Entries()
                .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                .ToList();

            // How many rows of each kind change, so a big batch is counted instead of listed.
            var counts = new Dictionary<(Type, EntityState), int>();
            foreach (var e in entries)
            {
                var key = (e.Metadata.ClrType, e.State);
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }

            var grouped = new HashSet<(Type, EntityState)>();
            foreach (var entry in entries)
            {
                if (entry.Entity is ActivityLog log)
                {
                    if (entry.State != EntityState.Added)
                        throw new InvalidOperationException("The activity log cannot be changed or deleted.");
                    if (log.Source != null)
                    {
                        // Saved after its record, which then has an id and number.
                        entry.State = EntityState.Detached;
                        _deferred.Add(log);
                        NeedsKeys = true;
                    }
                    continue;
                }

                var type = entry.Metadata.ClrType;
                if (entry.Metadata.IsOwned() || type == typeof(DocumentNumber) || type.GetCustomAttribute<NotLoggedAttribute>() != null)
                    continue;

                var kindKey = (type, entry.State);
                if (counts[kindKey] > GroupAbove)
                {
                    if (grouped.Add(kindKey)) AddGroup(entry, counts[kindKey]);
                    continue;
                }

                var pending = entry.Entity switch
                {
                    RolePermission or UserRole or UserShop => Access(entry),
                    _ => Change(entry)
                };
                if (pending != null) _pending.Add(pending);
            }
        }

        // ── Ordinary records ──────────────────────────────────────────────────────────

        private Pending? Change(EntityEntry entry)
        {
            var type = entry.Metadata.ClrType;
            var kind = Words(type.Name);
            var softDelete = entry.State == EntityState.Modified && entry.Entity is AuditableEntity
                && entry.Property(nameof(AuditableEntity.IsActive)) is { } active
                && Equals(active.OriginalValue, true) && Equals(active.CurrentValue, false);

            var pending = new Pending { Entry = entry, Entity = type.Name };
            if (entry.State == EntityState.Added)
            {
                pending.After = Values(entry, original: false, onlyChanged: false);
                pending.Action = type.Name is "SaleReturn" or "PurchaseReturn" ? ActivityActions.Return : ActivityActions.Created;
                pending.Record = NameOf(entry, original: false);
                pending.Summary = $"Added {kind} {Quote(pending.Record)}{Amount(entry, original: false)}";
                NeedsKeys |= !entry.IsKeySet || entry.Properties.Any(p => p.Metadata.IsPrimaryKey() && p.IsTemporary);
            }
            else if (entry.State == EntityState.Deleted || softDelete)
            {
                pending.Before = Values(entry, original: true, onlyChanged: false);
                pending.Record = NameOf(entry, original: true);
                var held = entry.Entity is Sales.Sale && Equals(entry.Property("Status").OriginalValue, SaleStatus.Held);
                if (type.Name is "Sale" or "Purchase")
                {
                    pending.Action = ActivityActions.BillDeleted;
                    pending.Summary = $"Deleted {(held ? "held bill" : type.Name == "Sale" ? "bill" : "purchase")} {Quote(pending.Record)}{Amount(entry, original: true)}";
                }
                else
                {
                    pending.Action = ActivityActions.Deleted;
                    pending.Summary = $"Deleted {kind} {Quote(pending.Record)}{Amount(entry, original: true)}";
                }
            }
            else
            {
                pending.Before = Values(entry, original: true, onlyChanged: true);
                if (pending.Before.Count == 0) return null; // only the audit stamps changed
                pending.After = Values(entry, original: false, onlyChanged: true);
                pending.Record = NameOf(entry, original: false);
                var priced = type.Name is "Product" or "ProductPack"
                    && (pending.Before.ContainsKey("SalePrice") || pending.Before.ContainsKey("PurchasePrice"));
                pending.Action = priced ? ActivityActions.PriceChanged : ActivityActions.Updated;
                var changes = string.Join("; ", pending.Before.Keys.Select(k => $"{Words(k, capital: true)} {Show(pending.Before[k])} → {Show(pending.After[k])}"));
                pending.Summary = $"Changed {kind} {Quote(pending.Record)}: {changes}";
            }

            pending.TenantId = TenantOf(entry);
            pending.ShopId = ShopOf(entry);
            pending.RecordId = () => KeyOf(entry);
            return pending;
        }

        private void AddGroup(EntityEntry entry, int count)
        {
            var type = entry.Metadata.ClrType;
            var (action, verb) = entry.State switch
            {
                EntityState.Added => (ActivityActions.Created, "Added"),
                EntityState.Deleted => (ActivityActions.Deleted, "Deleted"),
                _ => (ActivityActions.Updated, "Changed")
            };
            if (type == typeof(RolePermission) || type == typeof(UserRole) || type == typeof(UserShop)) action = ActivityActions.PermissionChanged;
            _pending.Add(new Pending
            {
                Entry = entry,
                Action = action,
                Entity = type.Name,
                Summary = $"{verb} {count.ToString("N0", CultureInfo.InvariantCulture)} {Words(type.Name)} rows",
                TenantId = TenantOf(entry),
                ShopId = ShopOf(entry)
            });
        }

        // ── Who may do what: roles, permissions and shops ─────────────────────────────

        private Pending? Access(EntityEntry entry)
        {
            if (entry.State == EntityState.Modified) return null; // only IsDefault of a shop can change
            var given = entry.State == EntityState.Added;
            var pending = new Pending { Entry = entry, Action = ActivityActions.PermissionChanged };
            var original = !given;

            switch (entry.Entity)
            {
                case RolePermission rp:
                {
                    var role = rp.Role ?? Find<Role>(Int(entry, nameof(RolePermission.RoleId), original));
                    var permission = rp.Permission?.Name ?? Find<Permission>(Int(entry, nameof(RolePermission.PermissionId), original))?.Name;
                    pending.Entity = nameof(Role);
                    pending.Record = role?.Name;
                    pending.Summary = given ? $"Gave '{permission}' to role {Quote(role?.Name)}" : $"Took '{permission}' from role {Quote(role?.Name)}";
                    SetSide(pending, given, "Permission", permission);
                    pending.TenantId = role?.TenantId ?? _user.TenantId;
                    pending.RecordId = () => (rp.Role?.Id ?? Int(entry, nameof(RolePermission.RoleId), original))?.ToString(CultureInfo.InvariantCulture);
                    break;
                }
                case UserRole ur:
                {
                    var user = ur.User ?? Find<User>(Int(entry, nameof(UserRole.UserId), original));
                    var role = ur.Role ?? Find<Role>(Int(entry, nameof(UserRole.RoleId), original));
                    pending.Entity = nameof(User);
                    pending.Record = user?.UserName;
                    pending.Summary = given ? $"Gave role {Quote(role?.Name)} to user {Quote(user?.UserName)}" : $"Took role {Quote(role?.Name)} from user {Quote(user?.UserName)}";
                    SetSide(pending, given, "Role", role?.Name);
                    pending.TenantId = user?.TenantId ?? role?.TenantId ?? _user.TenantId;
                    pending.RecordId = () => (ur.User?.Id ?? Int(entry, nameof(UserRole.UserId), original))?.ToString(CultureInfo.InvariantCulture);
                    break;
                }
                case UserShop us:
                {
                    var user = us.User ?? Find<User>(Int(entry, nameof(UserShop.UserId), original));
                    var shop = us.Shop ?? Find<Shop>(Int(entry, nameof(UserShop.ShopId), original));
                    pending.Entity = nameof(User);
                    pending.Record = user?.UserName;
                    pending.Summary = given ? $"Gave shop {Quote(shop?.Name)} to user {Quote(user?.UserName)}" : $"Took shop {Quote(shop?.Name)} from user {Quote(user?.UserName)}";
                    SetSide(pending, given, "Shop", shop?.Name);
                    pending.TenantId = user?.TenantId ?? shop?.TenantId ?? _user.TenantId;
                    pending.ShopId = shop?.Id;
                    pending.RecordId = () => (us.User?.Id ?? Int(entry, nameof(UserShop.UserId), original))?.ToString(CultureInfo.InvariantCulture);
                    break;
                }
                default:
                    return null;
            }
            pending.ShopId ??= _user.ShopId;
            NeedsKeys |= given;
            return pending;
        }

        private static void SetSide(Pending pending, bool given, string field, string? value)
        {
            var values = new Dictionary<string, object?> { [field] = value };
            if (given) pending.After = values; else pending.Before = values;
        }

        private static int? Int(EntityEntry entry, string property, bool original)
        {
            var p = entry.Property(property);
            return (original ? p.OriginalValue : p.CurrentValue) as int?;
        }

        /// <summary>A related record: one already loaded, otherwise read (for names only, so filters are ignored).</summary>
        private T? Find<T>(int? id) where T : AuditableEntity
        {
            if (id is null or <= 0) return null;
            return _db.Set<T>().Local.FirstOrDefault(x => x.Id == id)
                ?? _db.Set<T>().IgnoreQueryFilters().AsNoTracking().FirstOrDefault(x => x.Id == id);
        }

        // ── After the save ────────────────────────────────────────────────────────────

        public List<ActivityLog> Finish()
        {
            var now = DateTime.Now;
            var logs = new List<ActivityLog>();
            foreach (var p in _pending)
            {
                var tenant = p.TenantId;
                if (tenant <= 0 && p.Entry != null) tenant = TenantOf(p.Entry); // a new tenant has its id now
                if (tenant <= 0) continue; // nothing to file it under (set-up of the platform itself)

                logs.Add(new ActivityLog
                {
                    Time = now,
                    TenantId = tenant,
                    ShopId = p.ShopId ?? (p.Entry != null ? ShopOf(p.Entry) : null),
                    UserId = _user.UserId,
                    Action = p.Action,
                    Entity = p.Entity,
                    RecordId = Cut(p.RecordId?.Invoke(), 40),
                    Record = Cut(p.Record, 200),
                    Summary = Cut(p.Summary, MaxSummaryLength),
                    Before = p.Before is { Count: > 0 } ? JsonSerializer.Serialize(p.Before, Json) : null,
                    After = p.After is { Count: > 0 } ? JsonSerializer.Serialize(p.After, Json) : null
                });
            }

            foreach (var log in _deferred)
            {
                var source = _db.Entry(log.Source!);
                log.Entity ??= source.Metadata.ClrType.Name;
                log.RecordId ??= KeyOf(source);
                log.Record ??= Cut(NameOf(source, original: false), 200);
                log.ShopId ??= ShopOf(source);
                if (log.TenantId <= 0) log.TenantId = TenantOf(source);
                if (log.Time == default) log.Time = now;
                log.UserId ??= _user.UserId;
                log.Summary = Cut(log.Summary, MaxSummaryLength);
                log.Source = null;
                if (log.TenantId > 0) logs.Add(log);
            }
            return logs;
        }

        // ── Helpers ───────────────────────────────────────────────────────────────────

        private static Dictionary<string, object?> Values(EntityEntry entry, bool original, bool onlyChanged)
        {
            var values = new Dictionary<string, object?>();
            foreach (var p in entry.Properties)
            {
                var meta = p.Metadata;
                if (meta.IsShadowProperty() || NotShown.Contains(meta.Name)) continue;
                if (onlyChanged && (!p.IsModified || Equals(p.OriginalValue, p.CurrentValue))) continue;

                var value = original ? p.OriginalValue : p.CurrentValue;
                if (!onlyChanged && value is null) continue;
                values[meta.Name] = Clean(meta.Name, value);
            }
            return values;
        }

        private static object? Clean(string name, object? value)
        {
            var lower = name.ToLowerInvariant();
            if (Secret.Any(lower.Contains)) return value is null ? null : "(hidden)";
            return value switch
            {
                null => null,
                string s when s.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) => "(picture)",
                string s when s.Length > MaxValueLength => s[..MaxValueLength] + "…",
                Enum e => e.ToString(),
                DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                decimal or int or long or bool or double => value,
                _ => value.ToString()
            };
        }

        private static string? NameOf(EntityEntry entry, bool original)
        {
            foreach (var field in NameFields)
            {
                var p = entry.Metadata.FindProperty(field);
                if (p == null || p.ClrType != typeof(string)) continue;
                var prop = entry.Property(field);
                var value = (original && entry.State != EntityState.Added ? prop.OriginalValue : prop.CurrentValue) as string;
                if (!string.IsNullOrWhiteSpace(value)) return value;
            }
            return null;
        }

        private static string Amount(EntityEntry entry, bool original)
        {
            foreach (var field in AmountFields)
            {
                if (entry.Metadata.FindProperty(field)?.ClrType != typeof(decimal)) continue;
                var prop = entry.Property(field);
                var value = (decimal)((original ? prop.OriginalValue : prop.CurrentValue) ?? 0m);
                return $" ({value.ToString("N2", CultureInfo.InvariantCulture)})";
            }
            return "";
        }

        private static string? KeyOf(EntityEntry entry)
        {
            var key = entry.Metadata.FindPrimaryKey();
            if (key == null) return null;
            var parts = key.Properties.Select(p => Convert.ToString(entry.Property(p.Name).CurrentValue, CultureInfo.InvariantCulture));
            return string.Join("/", parts);
        }

        private int TenantOf(EntityEntry entry)
        {
            if (entry.Entity is Tenant tenant) return tenant.Id;
            if (entry.Metadata.FindProperty("TenantId") is { } p && entry.Property(p.Name).CurrentValue is int id && id > 0) return id;
            return _user.TenantId;
        }

        private int? ShopOf(EntityEntry entry)
        {
            if (entry.Entity is Shop shop) return shop.Id > 0 ? shop.Id : null;
            if (entry.Metadata.FindProperty("ShopId") is { } p && entry.Property(p.Name).CurrentValue is int id && id > 0) return id;
            return _user.ShopId;
        }

        private static string Quote(string? name) => string.IsNullOrWhiteSpace(name) ? "" : $"'{name}'";

        private static string Show(object? value) => value switch
        {
            null => "(empty)",
            "" => "(empty)",
            decimal d => d.ToString("0.##", CultureInfo.InvariantCulture),
            bool b => b ? "yes" : "no",
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""
        };

        /// <summary>"SaleReturn" → "sale return"; with capital: "SalePrice" → "Sale price".</summary>
        internal static string Words(string name, bool capital = false)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < name.Length; i++)
            {
                var c = name[i];
                if (i > 0 && char.IsUpper(c) && !char.IsUpper(name[i - 1])) sb.Append(' ');
                sb.Append(char.ToLowerInvariant(c));
            }
            var text = sb.ToString();
            return capital && text.Length > 0 ? char.ToUpperInvariant(text[0]) + text[1..] : text;
        }

        private static string? Cut(string? text, int max) => text == null || text.Length <= max ? text : text[..(max - 1)] + "…";
    }
}
