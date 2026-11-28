using AutoMapper;
using POS.DTOs.Customers;
using POS.Entities.Customers;

namespace POS.Web.Mapping
{
    public class CustomerProfile : Profile
    {
        public CustomerProfile()
        {
            CreateMap<Customer, CustomerDto>();
            CreateMap<CreateCustomerDto, Customer>();
            CreateMap<UpdateCustomerDto, Customer>();

            CreateMap<CustomerCredit, CustomerCreditDto>()
                .ForMember(d => d.CustomerName, o => o.MapFrom(s => s.Customer.Name))
                .ForMember(d => d.CustomerPhone, o => o.MapFrom(s => s.Customer.Phone))
                .ForMember(d => d.InvoiceNo, o => o.MapFrom(s => s.Sale != null ? s.Sale.InvoiceNo : null))
                .ForMember(d => d.PaymentMethodName, o => o.MapFrom(s => s.PaymentMethod != null ? s.PaymentMethod.Name : null))
                .ForMember(d => d.Type, o => o.MapFrom(s => s.Type.ToString()));

            CreateMap<CreateCustomerCreditDto, CustomerCredit>();
        }
    }
}
