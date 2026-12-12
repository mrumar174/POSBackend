namespace POS.Entities.IServices.Finance
{
    /// <summary>Which shift an entry belongs to, and whether its day or shift is still open for changes.</summary>
    public interface ITillPeriodService
    {
        /// <summary>The caller's own open shift, otherwise the shop's latest open one.</summary>
        Task<int?> GetOpenShiftIdAsync(int shopId);

        /// <summary>Only cash entries touch the drawer, so only they belong to a shift and a cash closing.</summary>
        Task<bool> IsCashAsync(int? paymentMethodId);

        /// <summary>For a new entry: refuses a past date whose cash closing is already saved.</summary>
        Task EnsureCanAddAsync(int shopId, DateTime date);

        /// <summary>For a change to a saved entry: refuses when its day or its shift is closed.</summary>
        Task EnsureCanChangeAsync(int shopId, DateTime date, int? shiftId = null);
    }
}
