using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using POS.Web.Authorization;
using POS.DTOs.Reports;
using POS.Entities.IServices;
using POS.Entities.IServices.Reports;

namespace POS.Web.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize] // each report also needs Reports.View, or Reports.Profit where it shows cost or profit
    public class ReportsController : ControllerBase
    {
        private readonly IReportService _reportService;

        public ReportsController(IReportService reportService)
        {
            _reportService = reportService;
        }

        // ---- Available now ----

        [RequirePermission("Reports.View")]
        [HttpGet("purchase-summary")]
        [ProducesResponseType(typeof(PurchaseSummaryReportDto), StatusCodes.Status200OK)]
        public async Task<ActionResult<PurchaseSummaryReportDto>> GetPurchaseSummary(
            [FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate)
            => Ok(await _reportService.GetPurchaseSummaryAsync(fromDate, toDate));

        [RequirePermission("Reports.View")]
        [HttpGet("purchases-by-supplier")]
        [ProducesResponseType(typeof(List<SupplierPurchaseReportRowDto>), StatusCodes.Status200OK)]
        public async Task<ActionResult<List<SupplierPurchaseReportRowDto>>> GetPurchasesBySupplier(
            [FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate, [FromQuery] string? sortBy)
            => Ok(await _reportService.GetPurchasesBySupplierAsync(fromDate, toDate, sortBy ?? "totalPurchased"));

        [RequirePermission("Reports.Profit")]
        [HttpGet("stock-valuation")]
        [ProducesResponseType(typeof(StockValuationSummaryDto), StatusCodes.Status200OK)]
        public async Task<ActionResult<StockValuationSummaryDto>> GetStockValuation([FromQuery] int? categoryId)
            => Ok(await _reportService.GetStockValuationAsync(categoryId));

        [RequirePermission("Reports.View")]
        [HttpGet("stock-movement")]
        [ProducesResponseType(typeof(List<StockMovementRowDto>), StatusCodes.Status200OK)]
        public async Task<ActionResult<List<StockMovementRowDto>>> GetStockMovement(
            [FromQuery] int productId, [FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate)
            => Ok(await _reportService.GetStockMovementAsync(productId, fromDate, toDate));

        [RequirePermission("Reports.View")]
        [HttpGet("low-stock")]
        [ProducesResponseType(typeof(List<LowStockReportRowDto>), StatusCodes.Status200OK)]
        public async Task<ActionResult<List<LowStockReportRowDto>>> GetLowStock([FromQuery] int? categoryId)
            => Ok(await _reportService.GetLowStockAsync(categoryId));

        [RequirePermission("Reports.View")]
        [HttpGet("supplier-dues")]
        [ProducesResponseType(typeof(List<SupplierDueReportRowDto>), StatusCodes.Status200OK)]
        public async Task<ActionResult<List<SupplierDueReportRowDto>>> GetSupplierDues([FromQuery] int? minDaysOverdue)
            => Ok(await _reportService.GetSupplierDuesAsync(minDaysOverdue));

        [RequirePermission("Reports.View")]
        [HttpGet("tax")]
        [ProducesResponseType(typeof(TaxReportDto), StatusCodes.Status200OK)]
        public async Task<ActionResult<TaxReportDto>> GetTaxReport(
            [FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate)
            => Ok(await _reportService.GetTaxReportAsync(fromDate, toDate));

        // ---- Requires Sales module — remove if Sale/SaleDetail don't exist ----

        [RequirePermission("Reports.View")]
        [HttpGet("sales-summary")]
        [ProducesResponseType(typeof(SalesSummaryReportDto), StatusCodes.Status200OK)]
        public async Task<ActionResult<SalesSummaryReportDto>> GetSalesSummary(
            [FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate)
            => Ok(await _reportService.GetSalesSummaryAsync(fromDate, toDate));

        [RequirePermission("Reports.View")]
        [HttpGet("sales-by-product")]
        [ProducesResponseType(typeof(List<ProductSalesReportRowDto>), StatusCodes.Status200OK)]
        public async Task<ActionResult<List<ProductSalesReportRowDto>>> GetSalesByProduct(
            [FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate,
            [FromQuery] int? categoryId, [FromQuery] string? sortBy, [FromQuery] int top = 20)
            => Ok(await _reportService.GetSalesByProductAsync(fromDate, toDate, categoryId, sortBy ?? "revenue", top));

        [RequirePermission("Reports.View")]
        [HttpGet("sales-by-category")]
        [ProducesResponseType(typeof(List<CategorySalesReportRowDto>), StatusCodes.Status200OK)]
        public async Task<ActionResult<List<CategorySalesReportRowDto>>> GetSalesByCategory(
            [FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate)
            => Ok(await _reportService.GetSalesByCategoryAsync(fromDate, toDate));

        [RequirePermission("Reports.Profit")]
        [HttpGet("profit")]
        [ProducesResponseType(typeof(ProfitSummaryReportDto), StatusCodes.Status200OK)]
        public async Task<ActionResult<ProfitSummaryReportDto>> GetProfitReport(
            [FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate, [FromQuery] int? categoryId)
            => Ok(await _reportService.GetProfitReportAsync(fromDate, toDate, categoryId));

        [RequirePermission("Reports.View")]
        [HttpGet("cashier-performance")]
        [ProducesResponseType(typeof(List<CashierPerformanceRowDto>), StatusCodes.Status200OK)]
        public async Task<ActionResult<List<CashierPerformanceRowDto>>> GetCashierPerformance(
            [FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate)
            => Ok(await _reportService.GetCashierPerformanceAsync(fromDate, toDate));

        // ---- Customer Credits and Dues Reports ----

        [RequirePermission("Reports.View")]
        [HttpGet("customer-dues")]
        [ProducesResponseType(typeof(List<CustomerDueReportRowDto>), StatusCodes.Status200OK)]
        public async Task<ActionResult<List<CustomerDueReportRowDto>>> GetCustomerDues([FromQuery] int? minDaysOverdue)
            => Ok(await _reportService.GetCustomerDuesAsync(minDaysOverdue));

        [RequirePermission("Reports.View", "CustomerCredits.Create", "CustomerCredits.Delete")]
        [HttpGet("customer-credits-summary")]
        [ProducesResponseType(typeof(CustomerCreditSummaryReportDto), StatusCodes.Status200OK)]
        public async Task<ActionResult<CustomerCreditSummaryReportDto>> GetCustomerCreditsSummary(
            [FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate)
            => Ok(await _reportService.GetCustomerCreditSummaryAsync(fromDate, toDate));

        // ---- Requires Expenses module — remove if Expense/ExpenseCategory don't exist ----

        [RequirePermission("Reports.View")]
        [HttpGet("expenses")]
        [ProducesResponseType(typeof(ExpenseSummaryReportDto), StatusCodes.Status200OK)]
        public async Task<ActionResult<ExpenseSummaryReportDto>> GetExpenseReport(
            [FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate)
            => Ok(await _reportService.GetExpenseReportAsync(fromDate, toDate));
    }
}
