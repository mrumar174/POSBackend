using POS.DTOs.Catalog;

namespace POS.Entities.IServices.Catalog
{
    public interface IProductImportService
    {
        /// <summary>An empty template, or one filled with the products there are now.</summary>
        Task<byte[]> TemplateAsync(bool withProducts);

        /// <summary>Checks the file and says what importing it would do. Saves nothing.</summary>
        Task<ProductImportPreviewDto> PreviewAsync(Stream file, bool createMissing);

        /// <summary>Checks the file again and saves all of it, or nothing (ProductImportRejectedException).</summary>
        Task<ProductImportResultDto> ImportAsync(Stream file, bool createMissing, string? fileName);
    }
}
