using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using POS.DTOs.Catalog;
using POS.Entities.IServices.Catalog;
using POS.Entities.Services.Catalog.Import;
using POS.Web.Authorization;

namespace POS.Web.Controllers.Catalog
{
    /// <summary>Products from Excel: download the template, check a filled file, import it.</summary>
    [ApiController]
    [Route("api/Products/import")]
    [Authorize]
    [RequirePermission("Products.Import")]
    public class ProductImportController : ControllerBase
    {
        private const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
        private const long MaxRequest = XlsxReader.MaxFileBytes + 64 * 1024;

        private readonly IProductImportService _import;

        public ProductImportController(IProductImportService import) => _import = import;

        [HttpGet("template")]
        public async Task<IActionResult> Template([FromQuery] bool withProducts = false)
            => File(await _import.TemplateAsync(withProducts), Xlsx, withProducts ? "products.xlsx" : "products-template.xlsx");

        /// <summary>What importing the file would do. Saves nothing.</summary>
        [HttpPost("preview")]
        [RequestSizeLimit(MaxRequest)]
        public async Task<ActionResult<ProductImportPreviewDto>> Preview(IFormFile file, [FromForm] bool createMissing = false)
        {
            try
            {
                await using var stream = file.OpenReadStream();
                return Ok(await _import.PreviewAsync(stream, createMissing));
            }
            catch (InvalidDataException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        /// <summary>Saves the whole file, or nothing: then 422 with the preview of the wrong rows.</summary>
        [HttpPost]
        [RequestSizeLimit(MaxRequest)]
        public async Task<ActionResult<ProductImportResultDto>> Import(IFormFile file, [FromForm] bool createMissing = false)
        {
            try
            {
                await using var stream = file.OpenReadStream();
                return Ok(await _import.ImportAsync(stream, createMissing, file.FileName));
            }
            catch (ProductImportRejectedException ex)
            {
                return UnprocessableEntity(ex.Preview);
            }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException)
            {
                return BadRequest(ex.Message);
            }
        }
    }
}
