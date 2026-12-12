using POS.Entities.Finance;

namespace POS.Entities.IServices.Finance
{
    /// <summary>The only place that decides what went into and out of the cash drawer.</summary>
    public interface ICashSummaryService
    {
        Task<CashSummary> ForShiftAsync(RegisterSession session, DateTime endBoundary);
        Task<CashSummary> ForDayAsync(int shopId, DateTime day);
    }

    public sealed record MethodTotal(int Count, decimal Amount);

    public sealed record CashSummary
    {
        // Into the drawer
        public decimal CashSales { get; init; }          // less change given
        public decimal CustomerPayments { get; init; }
        public decimal ManualIn { get; init; }

        // Out of the drawer
        public decimal Refunds { get; init; }
        public decimal Expenses { get; init; }
        public decimal SupplierPayments { get; init; }
        public decimal ManualOut { get; init; }

        public decimal CashIn => CashSales + CustomerPayments + ManualIn;
        public decimal CashOut => Refunds + Expenses + SupplierPayments + ManualOut;

        /// <summary>Money taken when the sales were made, per payment method id, less change.</summary>
        public Dictionary<int, MethodTotal> PaidAtSale { get; init; } = new();
    }
}
