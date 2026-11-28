using POS.Entities.Common;
using POS.Entities.Sales;

namespace POS.Entities.Customers
{
    /// <summary>
    /// Tenant-scoped: a customer belongs to the tenant business and can buy at any branch.
    /// </summary>
    public class Customer : TenantAuditableEntity
    {
        public string Name { get; set; } = default!;
        public string? ContactPerson { get; set; }
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public string? Address { get; set; }
        public decimal CreditLimit { get; set; }
        public decimal OpeningBalance { get; set; }

        public ICollection<Sale> Sales { get; set; } = new List<Sale>();
        public ICollection<CustomerCredit> Credits { get; set; } = new List<CustomerCredit>();
    }
}
