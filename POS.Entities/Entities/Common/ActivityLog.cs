namespace POS.Entities.Common
{
    /// <summary>
    /// One change or event: who did what, when, and the values before and after.
    /// The database context writes it for every change it saves (see ActivityRecorder), and a few services add events
    /// such as logins. The app never changes or deletes an entry; only the clean-up removes entries older than the
    /// owner's setting (CompanySettings.ActivityLogMonths).
    /// </summary>
    public class ActivityLog
    {
        public long Id { get; set; }
        public DateTime Time { get; set; }
        public int TenantId { get; set; }
        public int? ShopId { get; set; }
        public int? UserId { get; set; }

        /// <summary>Only for events without a logged-in user, such as a failed login: the name that was typed.</summary>
        public string? UserName { get; set; }

        /// <summary>One of <see cref="ActivityActions"/>.</summary>
        public string Action { get; set; } = default!;

        /// <summary>The kind of record, such as "Product" or "Sale".</summary>
        public string? Entity { get; set; }
        public string? RecordId { get; set; }

        /// <summary>The record's name or number, such as "Rice" or "INV-00012".</summary>
        public string? Record { get; set; }

        public string? Summary { get; set; }

        /// <summary>The values before and after, as JSON objects of field name and value. Secrets are never written.</summary>
        public string? Before { get; set; }
        public string? After { get; set; }

        /// <summary>
        /// When set, the record this event is about, saved in the same call: its id and number are filled in once it
        /// has them. Not stored.
        /// </summary>
        public object? Source { get; set; }
    }

    public static class ActivityActions
    {
        public const string Created = "Created";
        public const string Updated = "Updated";
        public const string Deleted = "Deleted";
        public const string PriceChanged = "PriceChanged";
        public const string SoldAtOtherPrice = "SoldAtOtherPrice";
        public const string DiscountOverLimit = "DiscountOverLimit";
        public const string BillDeleted = "BillDeleted";
        public const string Return = "Return";
        public const string PermissionChanged = "PermissionChanged";
        public const string Login = "Login";
        public const string LoginFailed = "LoginFailed";

        public static readonly string[] All =
        {
            Login, LoginFailed, Created, Updated, Deleted, PriceChanged, SoldAtOtherPrice, DiscountOverLimit,
            BillDeleted, Return, PermissionChanged
        };
    }

    /// <summary>Rows that only repeat their parent document (bill lines, stock and cash rows) are not logged one by one.</summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class NotLoggedAttribute : Attribute { }
}
