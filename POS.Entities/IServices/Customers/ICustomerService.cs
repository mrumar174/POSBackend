using POS.DTOs.Customers;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace POS.Entities.IServices.Customers
{
    public interface ICustomerService
    {
        Task<List<CustomerDto>> GetAllAsync();
        Task<CustomerDto?> GetByIdAsync(int id);
        Task<CustomerDto> CreateAsync(CreateCustomerDto dto);
        Task<CustomerDto> UpdateAsync(UpdateCustomerDto dto);
        Task DeleteAsync(int id);
        Task<CustomerHistoryDto> GetHistoryAsync(int customerId);
    }
}
