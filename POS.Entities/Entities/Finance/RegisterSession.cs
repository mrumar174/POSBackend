using POS.Entities.Common;
using POS.Entities.Identity;

namespace POS.Entities.Finance
{
    /// <summary>
    /// Shop-scoped: represents a single cashier shift / cash-drawer session
    /// from Open (with starting float) through Cash In/Out to Blind Close & Z-Report.
    /// </summary>
    public class RegisterSession : ShopAuditableEntity
    {
        public string SessionNo { get; set; } = default!;

        public int UserId { get; set; }
        public User User { get; set; } = default!;

        public string RegisterName { get; set; } = "Main Register";
        public RegisterSessionStatus Status { get; set; } = RegisterSessionStatus.Open;

        public DateTime OpenedAt { get; set; } = DateTime.Now;
        public decimal OpeningFloat { get; set; }

        public DateTime? ClosedAt { get; set; }
        public int? ClosedByUserId { get; set; }

        public decimal ExpectedCash { get; set; }
        public decimal? CountedCash { get; set; }
        public decimal? Variance { get; set; }

        public int TotalSalesCount { get; set; }
        public decimal TotalGrossSales { get; set; }
        public decimal TotalDiscounts { get; set; }
        public decimal TotalTax { get; set; }
        public decimal TotalCashIn { get; set; }
        public decimal TotalCashOut { get; set; }

        public string? OpeningNotes { get; set; }
        public string? ClosingNotes { get; set; }

        public ICollection<RegisterCashMovement> Movements { get; set; } = new List<RegisterCashMovement>();
    }
}
