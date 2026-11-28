using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using POS.DTOs.Common;
using POS.DTOs.Customers;
using POS.Entities.Common;
using POS.Entities.IServices.Customers;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace POS.Web.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class CustomerCreditsController : ControllerBase
    {
        private readonly ICustomerCreditService _creditService;

        public CustomerCreditsController(ICustomerCreditService creditService)
        {
            _creditService = creditService;
        }

        [HttpGet("search")]
        [ProducesResponseType(typeof(PagedResultDto<CustomerCreditDto>), StatusCodes.Status200OK)]
        public async Task<ActionResult<PagedResultDto<CustomerCreditDto>>> Search(
            [FromQuery] int? customerId,
            [FromQuery] CustomerCreditType? type,
            [FromQuery] string? creditNo,
            [FromQuery] DateTime? fromDate,
            [FromQuery] DateTime? toDate,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20)
        {
            var result = await _creditService.SearchAsync(new CustomerCreditQueryDto
            {
                CustomerId = customerId,
                Type = type,
                CreditNo = creditNo,
                FromDate = fromDate,
                ToDate = toDate,
                Page = page,
                PageSize = pageSize
            });
            return Ok(result);
        }

        [HttpGet("unpaid-sales")]
        [ProducesResponseType(typeof(List<CustomerUnpaidSaleDto>), StatusCodes.Status200OK)]
        public async Task<ActionResult<List<CustomerUnpaidSaleDto>>> GetUnpaidSales([FromQuery] int customerId)
            => Ok(await _creditService.GetUnpaidSalesAsync(customerId));

        [HttpGet("balance/{customerId:int}")]
        [ProducesResponseType(typeof(decimal), StatusCodes.Status200OK)]
        public async Task<ActionResult<decimal>> GetCustomerBalance(int customerId)
            => Ok(await _creditService.GetCustomerBalanceAsync(customerId));

        [HttpGet("{id:int}")]
        [ProducesResponseType(typeof(CustomerCreditDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<ActionResult<CustomerCreditDto>> GetById(int id)
        {
            var credit = await _creditService.GetByIdAsync(id);
            return credit is null ? NotFound() : Ok(credit);
        }

        [HttpPost]
        [ProducesResponseType(typeof(CustomerCreditDto), StatusCodes.Status201Created)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        public async Task<ActionResult<CustomerCreditDto>> Create(CreateCustomerCreditDto dto)
        {
            try
            {
                var created = await _creditService.CreateAsync(dto);
                return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
            }
            catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
            catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        }

        [HttpDelete("{id:int}")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Delete(int id)
        {
            try
            {
                await _creditService.DeleteAsync(id);
                return NoContent();
            }
            catch (KeyNotFoundException) { return NotFound(); }
            catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
        }
    }
}
