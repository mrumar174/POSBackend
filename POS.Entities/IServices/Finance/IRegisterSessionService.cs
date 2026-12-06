using POS.DTOs.Finance;

namespace POS.Entities.IServices.Finance
{
    public interface IRegisterSessionService
    {
        Task<List<RegisterSessionDto>> GetAllAsync(DateTime? fromDate, DateTime? toDate);
        Task<RegisterSessionDto?> GetCurrentAsync();
        Task<RegisterSessionDto?> GetByIdAsync(int id);
        Task<RegisterSessionDto> OpenAsync(OpenRegisterSessionDto dto);
        Task<RegisterCashMovementDto> AddMovementAsync(int sessionId, CreateRegisterCashMovementDto dto);
        Task<ZReportDto> CloseAsync(int sessionId, CloseRegisterSessionDto dto);
        Task<ZReportDto> GetZReportAsync(int sessionId);
    }
}
