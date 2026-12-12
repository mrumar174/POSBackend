using POS.DTOs.Common;
using POS.DTOs.Settings;

namespace POS.Entities.IServices.Settings
{
    /// <summary>Reads the activity log. There is no way to add, change or delete entries here.</summary>
    public interface IActivityLogService
    {
        Task<PagedResultDto<ActivityLogDto>> SearchAsync(ActivityLogQueryDto query);
        Task<ActivityLogFiltersDto> GetFiltersAsync();

        /// <summary>Deletes, for every tenant, the entries older than its setting (12 months unless set). Returns how many.</summary>
        Task<int> DeleteOldAsync(CancellationToken cancellationToken = default);
    }
}
