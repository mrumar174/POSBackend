using POS.DTOs.Common;
using POS.DTOs.Purchasing;

namespace POS.Entities.IServices
{
    public interface IPurchaseService
    {
        Task<PagedResultDto<PurchaseDto>> SearchAsync(DocumentQueryDto query);
        Task<PurchaseDto?> GetByIdAsync(int id);
        Task<PurchaseDto> CreateAsync(CreatePurchaseDto dto);
        Task<PurchaseDto> UpdateAsync(int id, CreatePurchaseDto dto);
        Task DeleteAsync(int id);
        Task<List<PurchaseDto>> GetBySupplierAsync(int supplierId);
    }
}