namespace POS.DTOs.Finance
{
    public enum RegisterSessionStatus
    {
        Open = 1,
        Closed = 2
    }

    public enum RegisterCashMovementType
    {
        CashIn = 1,
        CashOut = 2
    }

    public class RegisterCashMovementDto
    {
        public int Id { get; set; }
        public int RegisterSessionId { get; set; }
        public RegisterCashMovementType Type { get; set; }
        public string TypeName { get; set; } = default!;
        public decimal Amount { get; set; }
        public string Reason { get; set; } = default!;
        public DateTime TransactionDate { get; set; }
        public string? PerformedByName { get; set; }
    }

    public class CreateRegisterCashMovementDto
    {
        public RegisterCashMovementType Type { get; set; }
        public decimal Amount { get; set; }
        public string Reason { get; set; } = default!;
    }

    public class OpenRegisterSessionDto
    {
        public string? RegisterName { get; set; }
        public decimal OpeningFloat { get; set; }
        public string? OpeningNotes { get; set; }
    }

    public class CloseRegisterSessionDto
    {
        public decimal CountedCash { get; set; }
        public string? ClosingNotes { get; set; }
    }

    public class RegisterSessionDto
    {
        public int Id { get; set; }
        public string SessionNo { get; set; } = default!;
        public int UserId { get; set; }
        public string CashierName { get; set; } = default!;
        public string RegisterName { get; set; } = default!;
        public RegisterSessionStatus Status { get; set; }
        public DateTime OpenedAt { get; set; }
        public decimal OpeningFloat { get; set; }
        public DateTime? ClosedAt { get; set; }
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
        public List<RegisterCashMovementDto> Movements { get; set; } = new();
    }

    public class ZReportPaymentRowDto
    {
        public string PaymentMethodName { get; set; } = default!;
        public int TransactionCount { get; set; }
        public decimal Amount { get; set; }
    }

    public class ZReportDto
    {
        public int SessionId { get; set; }
        public string SessionNo { get; set; } = default!;
        public string RegisterName { get; set; } = default!;
        public string CashierName { get; set; } = default!;
        public RegisterSessionStatus Status { get; set; }
        public DateTime OpenedAt { get; set; }
        public DateTime? ClosedAt { get; set; }

        // Cash Drawer Reconciliation
        public decimal OpeningFloat { get; set; }
        public decimal CashSalesNet { get; set; }
        public decimal CustomerPayments { get; set; }
        public decimal CashRefunds { get; set; }
        public decimal CashExpenses { get; set; }
        public decimal SupplierPayments { get; set; }
        public decimal TotalCashIn { get; set; }
        public decimal TotalCashOut { get; set; }
        public decimal ExpectedCash { get; set; }
        public decimal? CountedCash { get; set; }
        public decimal? Variance { get; set; }

        // Sales Summary
        public int SalesCount { get; set; }
        public decimal SubTotal { get; set; }
        public decimal TotalDiscounts { get; set; }
        public decimal TotalTax { get; set; }
        public decimal NetSales { get; set; }
        public decimal TotalReturns { get; set; }
        public decimal TotalPaid { get; set; }
        public decimal TotalCreditDue { get; set; }

        public string? OpeningNotes { get; set; }
        public string? ClosingNotes { get; set; }

        public List<ZReportPaymentRowDto> PaymentBreakdown { get; set; } = new();
        public List<RegisterCashMovementDto> Movements { get; set; } = new();
    }
}
