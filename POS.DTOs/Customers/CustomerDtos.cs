namespace POS.DTOs.Customers
{
    public enum CustomerCreditType
    {
        Credit = 1,
        Payment = 2,
        /// <summary>Goods returned against an unpaid invoice. Only a sale return creates it.</summary>
        Return = 3
    }

    public class CustomerDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = default!;
        public string? ContactPerson { get; set; }
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public string? Address { get; set; }
        public decimal CreditLimit { get; set; }
        public decimal OpeningBalance { get; set; }

        public decimal TotalSales { get; set; }
        public decimal TotalCredit { get; set; }
        public decimal TotalPaid { get; set; }
        public decimal CurrentBalance { get; set; }
    }

    public class CreateCustomerDto
    {
        public string Name { get; set; } = default!;
        public string? ContactPerson { get; set; }
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public string? Address { get; set; }
        public decimal CreditLimit { get; set; }
        public decimal OpeningBalance { get; set; }
    }

    public class UpdateCustomerDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = default!;
        public string? ContactPerson { get; set; }
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public string? Address { get; set; }
        public decimal CreditLimit { get; set; }
        public decimal OpeningBalance { get; set; }
    }

    public class CustomerHistoryItemDto
    {
        public int Id { get; set; }
        public DateTime Date { get; set; }
        public string Type { get; set; } = default!; // "Sale", "Credit", "Payment", "Return", "Opening Balance"
        public string ReferenceNo { get; set; } = default!; // InvoiceNo or CreditNo
        public int? SaleId { get; set; }
        public decimal TotalAmount { get; set; }
        public decimal Debit { get; set; } // increases receivable (Sale on credit / manual credit)
        public decimal Credit { get; set; } // decreases receivable (Payment)
        public decimal RunningBalance { get; set; }
        public string? PaymentMethod { get; set; }
        public string? Remarks { get; set; }
    }

    public class CustomerHistoryDto
    {
        public CustomerDto Customer { get; set; } = default!;
        public List<CustomerHistoryItemDto> Items { get; set; } = new();
    }

    public class CustomerCreditDto
    {
        public int Id { get; set; }
        public string CreditNo { get; set; } = default!;
        public int CustomerId { get; set; }
        public string CustomerName { get; set; } = default!;
        public string? CustomerPhone { get; set; }
        public int? SaleId { get; set; }
        public string? InvoiceNo { get; set; }
        public DateTime TransactionDate { get; set; }
        public string Type { get; set; } = default!; // "Credit", "Payment" or "Return"
        public decimal Amount { get; set; }
        public int? PaymentMethodId { get; set; }
        public string? PaymentMethodName { get; set; }
        public string? ReferenceNo { get; set; }
        public string? Remarks { get; set; }
    }

    public class CreateCustomerCreditDto
    {
        public int CustomerId { get; set; }
        public int? SaleId { get; set; }
        public DateTime TransactionDate { get; set; } = DateTime.Now;
        public CustomerCreditType Type { get; set; } = CustomerCreditType.Payment;
        public decimal Amount { get; set; }
        public int? PaymentMethodId { get; set; }
        public string? ReferenceNo { get; set; }
        public string? Remarks { get; set; }
    }

    public class CustomerCreditQueryDto
    {
        /// <summary>Part of the number, customer name or phone, invoice, reference or remarks.</summary>
        public string? Search { get; set; }
        public int? CustomerId { get; set; }
        public CustomerCreditType? Type { get; set; }
        public string? CreditNo { get; set; }
        public DateTime? FromDate { get; set; }
        public DateTime? ToDate { get; set; }
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 20;
    }

    public class CustomerUnpaidSaleDto
    {
        public int Id { get; set; }
        public string InvoiceNo { get; set; } = default!;
        public DateTime SaleDate { get; set; }
        public decimal GrandTotal { get; set; }
        public decimal PaidAmount { get; set; }
        public decimal DueAmount { get; set; }
    }
}
