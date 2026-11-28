using POS.DTOs.Common;
using POS.DTOs.Customers;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace POS.Entities.IServices.Customers
{
    public interface ICustomerCreditService
    {
        Task<PagedResultDto<CustomerCreditDto>> SearchAsync(CustomerCreditQueryDto query);
        Task<CustomerCreditDto?> GetByIdAsync(int id);
        Task<CustomerCreditDto> CreateAsync(CreateCustomerCreditDto dto);
        Task DeleteAsync(int id);
        Task<List<CustomerUnpaidSaleDto>> GetUnpaidSalesAsync(int customerId);
        Task<decimal> GetCustomerBalanceAsync(int customerId);
    }
}
