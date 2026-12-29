
using Microsoft.AspNetCore.Mvc;
using ProductTrackingAPI.Services;

namespace ProductTrackingAPI.Controllers
{
    [ApiController]
    [Route("api/kone-packing-list")]
    public class KonePackingListController : ControllerBase
    {
        private readonly PackingListConverter _converter;
        private readonly IWebHostEnvironment _environment;

        private const int MaxFileCount = 10;
        private const long MaxFileSize = 25 * 1024 * 1024;

        public KonePackingListController(
            PackingListConverter converter,
            IWebHostEnvironment environment)
        {
            _converter = converter;
            _environment = environment;
        }

        [HttpPost("convert")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(260 * 1024 * 1024)]
        public async Task<IActionResult> Convert(
            [FromForm] List<IFormFile> files)
        {

            if (files == null || files.Count == 0)
            {
                return BadRequest(
                    "Please upload at least one PDF file.");
            }
            //if (files.Count > 0)
            //{
            //    return BadRequest(
            //        $"Maximum limit reached. Please contact administrator");
            //}

            if (files.Count > MaxFileCount)
            {
                return BadRequest(
                    $"Maximum {MaxFileCount} PDF files are allowed.");
            }

            foreach (var file in files)
            {
                if (file.Length == 0)
                {
                    return BadRequest(
                        $"The file {file.FileName} is empty.");
                }

                if (file.Length > MaxFileSize)
                {
                    return BadRequest(
                        $"{file.FileName} exceeds the 25 MB limit.");
                }

                if (!string.Equals(
                    Path.GetExtension(file.FileName),
                    ".pdf",
                    StringComparison.OrdinalIgnoreCase))
                {
                    return BadRequest(
                        $"{file.FileName} is not a PDF file.");
                }
            }

            var tempDirectory = Path.Combine(
                Path.GetTempPath(),
                "KonePackingList",
                Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(tempDirectory);

            try
            {
                var pdfPaths = new List<string>();

                // Save all uploaded PDFs temporarily.
                foreach (var file in files)
                {
                    var tempFilePath = Path.Combine(
                        tempDirectory,
                        $"{Guid.NewGuid():N}.pdf");

                    await using var stream =
                        System.IO.File.Create(tempFilePath);

                    await file.CopyToAsync(stream);

                    pdfPaths.Add(tempFilePath);
                }

                var templatePath = Path.Combine(
                    AppContext.BaseDirectory,
                    "Templates",
                    "Logistics_upload_template.xlsx");

                if (!System.IO.File.Exists(templatePath))
                {
                    return StatusCode(
                        500,
                        $"Logistics Excel template not found at: {templatePath}");
                }

                // Parse, merge and generate one Excel file.
                var result = _converter.Convert(
                    pdfPaths,
                    templatePath);

                var salesOrder = result.PackingList.SalesOrderNumber;

                var fileName =
                    $"{salesOrder}_Logistics_Upload.xlsx";

                return File(
                    result.ExcelBytes,
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                    fileName);
            }
            catch (InvalidDataException ex)
            {
                return BadRequest(new
                {
                    message = ex.Message
                });
            }
            catch (Exception ex)
            {
                // Log the exception in your application logger.
                return StatusCode(500, new
                {
                    message = "Error while converting KONE packing lists.",
                    error = ex.Message
                });
            }
            finally
            {
                if (Directory.Exists(tempDirectory))
                {
                    Directory.Delete(tempDirectory, true);
                }
            }
        }
    }
}
