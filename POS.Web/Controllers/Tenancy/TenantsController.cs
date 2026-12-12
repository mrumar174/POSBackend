using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using POS.DTOs.Tenancy;
using POS.Entities.Common;
using POS.Entities.Entities.Tenancy;
using POS.Entities.IServices.Tenancy;
using POS.Web.Authorization;

namespace POS.Web.Controllers.Tenancy
{
    // Tenant management is for the platform owner only. Public signup does not use this
    // controller; it goes through POST /api/Auth/signup.
    [ApiController]
    [Authorize]
    [RequirePermission(PlatformPermissions.ManageTenants)]
    [Route("api/[controller]")]
    public class TenantsController : ControllerBase
    {
        private readonly ITenantService _tenantService;

        public TenantsController(ITenantService tenantService)
        {
            _tenantService = tenantService;
        }

        [HttpPost]
        public async Task<ActionResult<TenantDto>> Create(CreateTenantDto dto)
        {
            try
            {
                var created = await _tenantService.CreateAsync(dto);
                return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(ex.Message);
            }
        }

        [HttpGet]
        public async Task<ActionResult<List<TenantDto>>> GetAll()
            => Ok(await _tenantService.GetAllAsync());

        [HttpGet("{id:int}")]
        public async Task<ActionResult<TenantDto>> GetById(int id)
        {
            var tenant = await _tenantService.GetByIdAsync(id);
            return tenant is null ? NotFound() : Ok(tenant);
        }

        [HttpPut("{id:int}")]
        public async Task<ActionResult<TenantDto>> Update(int id, UpdateTenantDto dto)
        {
            if (id != dto.Id) return BadRequest("Route id does not match body id.");

            try
            {
                return Ok(await _tenantService.UpdateAsync(dto));
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(ex.Message);
            }
        }

        [HttpPatch("subscription")]
        public async Task<ActionResult<TenantDto>> UpdateSubscription(UpdateSubscriptionDto dto)
        {
            try
            {
                return Ok(await _tenantService.UpdateSubscriptionAsync(dto));
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(ex.Message);
            }
        }

        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id)
        {
            try
            {
                await _tenantService.DeleteAsync(id);
                return NoContent();
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(ex.Message);
            }
        }
    }
}