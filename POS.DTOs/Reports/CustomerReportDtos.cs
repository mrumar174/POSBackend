using System;
using System.Collections.Generic;

namespace POS.DTOs.Reports
{
    public class CustomerDueReportRowDto
    {
        public int CustomerId { get; set; }
        public string CustomerName { get; set; } = default!;
        public string? ContactNo { get; set; }
        public int UnpaidInvoiceCount { get; set; }
        public decimal TotalSales { get; set; }
        public decimal TotalCredit { get; set; }
        public decimal TotalPaid { get; set; }
        public decimal CurrentBalance { get; set; }
        public decimal CreditLimit { get; set; }
        public DateTime? OldestUnpaidInvoiceDate { get; set; }
        public int DaysOverdue { get; set; }
    }

    public class CustomerCreditSummaryReportDto
    {
        public decimal TotalCreditGiven { get; set; }
        public decimal TotalPaymentReceived { get; set; }
        public decimal NetOutstandingBalance { get; set; }
        public int TotalCustomersWithDue { get; set; }
        public List<CustomerDueReportRowDto> Rows { get; set; } = new();
    }
}
