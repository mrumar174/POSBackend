using POS.Entities.Common;
using POS.Entities.Identity;

namespace POS.Entities.Finance
{
    /// <summary>
    /// Shop-scoped: manual cash drawer additions (Cash In) or removals/drops (Cash Out)
    /// recorded during an open RegisterSession.
    /// </summary>
    public class RegisterCashMovement : ShopAuditableEntity
    {
        public int RegisterSessionId { get; set; }
        public RegisterSession RegisterSession { get; set; } = default!;

        public RegisterCashMovementType Type { get; set; }
        public decimal Amount { get; set; }
        public string Reason { get; set; } = default!;
        public DateTime TransactionDate { get; set; } = DateTime.Now;

        public int? PerformedByUserId { get; set; }
        public User? PerformedByUser { get; set; }
    }
}
