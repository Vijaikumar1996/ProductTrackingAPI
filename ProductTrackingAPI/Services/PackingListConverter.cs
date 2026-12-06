
using ProductTrackingAPI.Interface;
using ProductTrackingAPI.Models;

namespace ProductTrackingAPI.Services
{
    public class PackingListConverter
    {
        private readonly IPackingListParser _parser;
        private readonly IPackingListExcelGenerator _excelGenerator;

        public PackingListConverter(
            IPackingListParser parser,
            IPackingListExcelGenerator excelGenerator)
        {
            _parser = parser;
            _excelGenerator = excelGenerator;
        }

        public (byte[] ExcelBytes, PackingList PackingList) Convert(
            IEnumerable<string> pdfPaths,
            string templatePath)
        {
            var paths = pdfPaths.ToList();

            if (paths.Count == 0)
                throw new InvalidOperationException(
                    "Please provide at least one PDF.");

            var combinedList = new PackingList();

            var deliveryNumbers = new List<string>();

            foreach (var pdfPath in paths)
            {
                // Parse each PDF independently.
                var parsedList = _parser.Parse(pdfPath);

                if (string.IsNullOrWhiteSpace(parsedList.SalesOrderNumber))
                {
                    throw new InvalidDataException(
                        $"Sales Order Number not found in {Path.GetFileName(pdfPath)}.");
                }

                // First PDF establishes the Sales Order Number.
                if (string.IsNullOrWhiteSpace(combinedList.SalesOrderNumber))
                {
                    combinedList.SalesOrderNumber =
                        parsedList.SalesOrderNumber;
                }
                else if (!string.Equals(
                    combinedList.SalesOrderNumber,
                    parsedList.SalesOrderNumber,
                    StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        "All uploaded PDFs must belong to the same Sales Order. " +
                        $"Expected {combinedList.SalesOrderNumber}, " +
                        $"but found {parsedList.SalesOrderNumber} in " +
                        $"{Path.GetFileName(pdfPath)}.");
                }

                if (!string.IsNullOrWhiteSpace(parsedList.DeliveryNumber))
                {
                    deliveryNumbers.Add(parsedList.DeliveryNumber);
                }

                // Merge all material rows.
                combinedList.Items.AddRange(parsedList.Items);
            }

            // Keep all delivery numbers for traceability.
            combinedList.DeliveryNumber = string.Join(
                ", ",
                deliveryNumbers.Distinct());

            if (combinedList.Items.Count == 0)
            {
                throw new InvalidDataException(
                    "No material records found in uploaded PDFs.");
            }

            // Equipment Number fallback.
            //foreach (var item in combinedList.Items)
            //{
            //    if (string.IsNullOrWhiteSpace(item.EquipmentNumber))
            //    {
            //        item.EquipmentNumber =
            //            combinedList.SalesOrderNumber;
            //    }
            //}

            // Check duplicates across all uploaded documents.
            var duplicates = combinedList.Items
                .GroupBy(x => new
                {
                    x.HuNumber,
                    x.OrderItemNumber,
                    x.MaterialId
                })
                .Where(g => g.Count() > 1)
                .ToList();

            if (duplicates.Any())
            {
                throw new InvalidDataException(
                    "Duplicate HU / Order Item / Material combinations " +
                    "were found across the uploaded PDFs.");
            }

            // Generate one Excel workbook.
            var excelBytes = _excelGenerator.Generate(
                combinedList,
                templatePath);

            return (excelBytes, combinedList);
        }
    }
}
