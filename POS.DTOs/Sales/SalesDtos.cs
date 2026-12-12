using POS.DTOs.Purchasing;

namespace POS.DTOs.Sales
{
    public enum SaleStatus
    {
        Completed = 1,
        Held = 2
    }

    // ---------- Sale ----------
    public class SalePaymentDto
    {
        public int Id { get; set; }
        public int PaymentMethodId { get; set; }
        public string? PaymentMethodName { get; set; }
        public decimal Amount { get; set; }
        public string? ReferenceNo { get; set; }
    }

    public class CreateSalePaymentDto
    {
        public int PaymentMethodId { get; set; }
        public decimal Amount { get; set; }
        public string? ReferenceNo { get; set; }
    }

    public class SaleDetailDto
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public string? ProductName { get; set; }
        public decimal Quantity { get; set; }
        public int? PackId { get; set; }
        public string? PackName { get; set; }
        public decimal PiecesPerPack { get; set; } = 1;
        public decimal SalePrice { get; set; }
        public DiscountType DiscountType { get; set; }
        public decimal DiscountValue { get; set; }
        public decimal Discount { get; set; }
        public decimal Tax { get; set; }
        public decimal Total { get; set; }
        public int? BatchId { get; set; }
        public string? BatchNo { get; set; }
        public DateTime? ExpiryDate { get; set; }
    }

    public class CreateSaleDetailDto
    {
        public int ProductId { get; set; }
        public decimal Quantity { get; set; }
        /// <summary>Sell or buy in this pack: quantity and price are then per pack.</summary>
        public int? PackId { get; set; }
        public decimal SalePrice { get; set; }
        public DiscountType DiscountType { get; set; } = DiscountType.Flat;
        public decimal DiscountValue { get; set; }
        public decimal Tax { get; set; }
    }

    public class SaleDto
    {
        public int Id { get; set; }
        public string InvoiceNo { get; set; } = default!;
        public int? CustomerId { get; set; }
        public string? CustomerName { get; set; }
        public DateTime SaleDate { get; set; }
        public decimal SubTotal { get; set; }
        public DiscountType DiscountType { get; set; }
        public decimal DiscountValue { get; set; }
        public decimal Discount { get; set; }
        public decimal Tax { get; set; }
        public decimal GrandTotal { get; set; }
        public decimal PaidAmount { get; set; }
        public decimal DueAmount { get; set; }
        public decimal ChangeAmount { get; set; }
        public int? PaymentMethodId { get; set; }
        public string? PaymentMethodName { get; set; }
        public SaleStatus Status { get; set; } = SaleStatus.Completed;
        public string? HoldReference { get; set; }
        public string? Remarks { get; set; }
        public List<SaleDetailDto> Items { get; set; } = new();
        public List<SalePaymentDto> Payments { get; set; } = new();
    }

    // InvoiceNo generated server-side per Shop, same reasoning as Purchase.
    public class CreateSaleDto
    {
        /// <summary>One new id per bill. Sending the same bill again returns the saved sale.</summary>
        public Guid? RequestId { get; set; }
        public int? CustomerId { get; set; }
        public string? CustomerName { get; set; }
        public DateTime SaleDate { get; set; }
        public DiscountType DiscountType { get; set; } = DiscountType.Flat;
        public decimal DiscountValue { get; set; }
        public decimal Tax { get; set; }
        public decimal PaidAmount { get; set; }
        public int? PaymentMethodId { get; set; }
        public bool IsHeld { get; set; }
        public string? HoldReference { get; set; }
        public string? Remarks { get; set; }
        public List<CreateSaleDetailDto> Items { get; set; } = new();
        public List<CreateSalePaymentDto> Payments { get; set; } = new();
    }

    // ---------- SaleReturn ----------
    public class SaleReturnDetailDto
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public string? ProductName { get; set; }
        public decimal Quantity { get; set; }
        public int? PackId { get; set; }
        public string? PackName { get; set; }
        public decimal PiecesPerPack { get; set; } = 1;
        public decimal SalePrice { get; set; }
        public decimal Discount { get; set; }
        public decimal Tax { get; set; }
        public decimal Total { get; set; }
        public int? SaleDetailId { get; set; }
        public int? BatchId { get; set; }
        public string? BatchNo { get; set; }
        public bool IsDamaged { get; set; }
    }

    // With an invoice the server works out price, discount, tax and total from the sale.
    // SalePrice, Discount and Tax are only used for a return without an invoice.
    public class CreateSaleReturnDetailDto
    {
        public int? SaleDetailId { get; set; }
        public int ProductId { get; set; }
        public decimal Quantity { get; set; }
        /// <summary>Only for a return without an invoice; with one, the line of the sale decides.</summary>
        public int? PackId { get; set; }
        public decimal SalePrice { get; set; }
        public decimal Discount { get; set; }
        public decimal Tax { get; set; }
        public bool IsDamaged { get; set; }
    }

    public class SaleReturnDto
    {
        public int Id { get; set; }
        public string ReturnNo { get; set; } = default!;
        public int? SaleId { get; set; }
        public string? InvoiceNo { get; set; }
        public string? CustomerName { get; set; }
        public DateTime ReturnDate { get; set; }
        public decimal SubTotal { get; set; }
        public decimal Discount { get; set; }
        public decimal Tax { get; set; }
        public decimal GrandTotal { get; set; }
        public decimal BalanceReduced { get; set; }
        public decimal RefundAmount { get; set; }
        public int? RefundMethodId { get; set; }
        public string? RefundMethodName { get; set; }
        public string? Remarks { get; set; }
        public List<SaleReturnDetailDto> Items { get; set; } = new();
    }

    /// <summary>What saving this return would do, worked out without saving it.</summary>
    public class SaleReturnPreviewDto
    {
        public List<decimal> ItemTotals { get; set; } = new(); // same order as the items sent
        public decimal SubTotal { get; set; }
        public decimal Discount { get; set; }
        public decimal Tax { get; set; }
        public decimal GrandTotal { get; set; }
        public decimal DueReduced { get; set; }
        public decimal BalanceReduced { get; set; }
        public decimal RefundAmount { get; set; }
    }

    public class ReturnableLineDto
    {
        public int SaleDetailId { get; set; }
        public int ProductId { get; set; }
        public string? ProductName { get; set; }
        public string? BatchNo { get; set; }
        public DateTime? ExpiryDate { get; set; }
        public decimal SalePrice { get; set; }
        public int? PackId { get; set; }
        public string? PackName { get; set; }
        public decimal PiecesPerPack { get; set; } = 1;
        public decimal QuantitySold { get; set; }
        public decimal QuantityReturned { get; set; }
        public decimal QuantityLeft { get; set; }
    }

    public class CreateSaleReturnDto
    {
        public int? SaleId { get; set; }
        public DateTime ReturnDate { get; set; }
        public decimal Discount { get; set; }  // only for a return without an invoice
        public decimal Tax { get; set; }       // only for a return without an invoice
        public int? RefundMethodId { get; set; }
        public string? Remarks { get; set; }
        public List<CreateSaleReturnDetailDto> Items { get; set; } = new();
    }
    public class SaleReturnQueryDto
    {
        public string? ReturnNo { get; set; }
        public int? SaleId { get; set; }
        public DateTime? FromDate { get; set; }
        public DateTime? ToDate { get; set; }
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 20;
    }
}
