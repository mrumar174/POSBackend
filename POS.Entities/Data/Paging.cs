using Microsoft.EntityFrameworkCore;
using POS.DTOs.Common;

namespace POS.Entities.Data
{
    public static class Paging
    {
        /// <summary>Loads one page of an already sorted query and counts all rows.</summary>
        public static async Task<PagedResultDto<T>> ToPagedAsync<T>(this IQueryable<T> sorted, int page, int pageSize)
        {
            page = Math.Max(page, 1);
            pageSize = Math.Clamp(pageSize, 1, 100);
            return new PagedResultDto<T>
            {
                TotalCount = await sorted.CountAsync(),
                Items = await sorted.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(),
                Page = page,
                PageSize = pageSize
            };
        }
    }
}
