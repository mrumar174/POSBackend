using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using POS.DTOs.Finance;
using POS.Entities.IServices.Finance;
using POS.Web.Authorization;

namespace POS.Web.Controllers.Finance
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    [RequirePermission("Register.Use", "Register.Manage")] // the service limits Register.Use to the cashier's own shift
    public class RegisterSessionsController : ControllerBase
    {
        private readonly IRegisterSessionService _service;

        public RegisterSessionsController(IRegisterSessionService service)
        {
            _service = service;
        }

        [HttpGet]
        [ProducesResponseType(typeof(List<RegisterSessionDto>), StatusCodes.Status200OK)]
        public async Task<ActionResult<List<RegisterSessionDto>>> GetAll([FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate)
            => Ok(await _service.GetAllAsync(fromDate, toDate));

        [HttpGet("current")]
        [ProducesResponseType(typeof(RegisterSessionDto), StatusCodes.Status200OK)]
        public async Task<ActionResult<RegisterSessionDto?>> GetCurrent()
            => Ok(await _service.GetCurrentAsync());

        [HttpGet("{id:int}")]
        [ProducesResponseType(typeof(RegisterSessionDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<ActionResult<RegisterSessionDto>> GetById(int id)
        {
            try
            {
                var item = await _service.GetByIdAsync(id);
                return item is null ? NotFound() : Ok(item);
            }
            catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message }); }
        }

        [HttpPost("open")]
        [ProducesResponseType(typeof(RegisterSessionDto), StatusCodes.Status201Created)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        public async Task<ActionResult<RegisterSessionDto>> Open(OpenRegisterSessionDto dto)
        {
            try
            {
                var created = await _service.OpenAsync(dto);
                return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
            }
            catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
        }

        [HttpPost("{id:int}/movements")]
        [ProducesResponseType(typeof(RegisterCashMovementDto), StatusCodes.Status201Created)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<ActionResult<RegisterCashMovementDto>> AddMovement(int id, CreateRegisterCashMovementDto dto)
        {
            try { return Ok(await _service.AddMovementAsync(id, dto)); }
            catch (KeyNotFoundException) { return NotFound(); }
            catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message }); }
            catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
        }

        [HttpPost("{id:int}/close")]
        [ProducesResponseType(typeof(ZReportDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<ActionResult<ZReportDto>> Close(int id, CloseRegisterSessionDto dto)
        {
            try { return Ok(await _service.CloseAsync(id, dto)); }
            catch (KeyNotFoundException) { return NotFound(); }
            catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message }); }
            catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
        }

        [HttpGet("{id:int}/z-report")]
        [ProducesResponseType(typeof(ZReportDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<ActionResult<ZReportDto>> GetZReport(int id)
        {
            try { return Ok(await _service.GetZReportAsync(id)); }
            catch (KeyNotFoundException) { return NotFound(); }
            catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message }); }
        }
    }
}
