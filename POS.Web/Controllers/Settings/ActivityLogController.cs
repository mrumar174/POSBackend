using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using POS.DTOs.Common;
using POS.DTOs.Settings;
using POS.Entities.IServices.Settings;
using POS.Web.Authorization;

namespace POS.Web.Controllers
{
    /// <summary>Who changed what. Read only: the app has no way to change or delete entries.</summary>
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    [RequirePermission("ActivityLog.View")]
    public class ActivityLogController : ControllerBase
    {
        private readonly IActivityLogService _log;

        public ActivityLogController(IActivityLogService log) => _log = log;

        [HttpGet]
        [ProducesResponseType(typeof(PagedResultDto<ActivityLogDto>), StatusCodes.Status200OK)]
        public async Task<ActionResult<PagedResultDto<ActivityLogDto>>> Search([FromQuery] ActivityLogQueryDto query)
            => Ok(await _log.SearchAsync(query));

        [HttpGet("filters")]
        [ProducesResponseType(typeof(ActivityLogFiltersDto), StatusCodes.Status200OK)]
        public async Task<ActionResult<ActivityLogFiltersDto>> Filters()
            => Ok(await _log.GetFiltersAsync());
    }
}
