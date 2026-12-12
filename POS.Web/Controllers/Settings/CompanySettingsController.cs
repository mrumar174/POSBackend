using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using POS.DTOs.Settings;
using POS.Entities.IServices.Settings;
using POS.Web.Authorization;

namespace POS.Web.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class CompanySettingsController : ControllerBase
    {
        private readonly ICompanySettingsService _companySettingsService;

        public CompanySettingsController(ICompanySettingsService companySettingsService)
        {
            _companySettingsService = companySettingsService;
        }

        [HttpGet]
        [ProducesResponseType(typeof(CompanySettingsDto), StatusCodes.Status200OK)]
        public async Task<ActionResult<CompanySettingsDto>> Get()
        {
            return Ok(await _companySettingsService.GetAsync());
        }

        /// <summary>Logo, names and address for the top of receipts and reports. Every logged-in user may read it.</summary>
        [HttpGet("print-header")]
        public async Task<ActionResult<PrintHeaderDto>> PrintHeader()
            => Ok(await _companySettingsService.GetPrintHeaderAsync());

        [RequirePermission("CompanySettings.Edit")]
        [HttpPut]
        [ProducesResponseType(typeof(CompanySettingsDto), StatusCodes.Status200OK)]
        public async Task<ActionResult<CompanySettingsDto>> Update(UpdateCompanySettingsDto dto)
        {
            try
            {
                return Ok(await _companySettingsService.UpdateAsync(dto));
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
        }
    }
}