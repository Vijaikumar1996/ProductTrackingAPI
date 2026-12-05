
using ClosedXML.Excel;
using ProductTrackingAPI.Interface;
using ProductTrackingAPI.Models;

namespace ProductTrackingAPI.Services
{
    public class PackingListExcelGenerator : IPackingListExcelGenerator
    {
        public byte[] Generate(
            PackingList packingList,
            string templatePath)
        {
            if (packingList == null)
                throw new ArgumentNullException(nameof(packingList));

            if (string.IsNullOrWhiteSpace(templatePath) ||
                !File.Exists(templatePath))
            {
                throw new FileNotFoundException(
                    "Logistics upload template not found.",
                    templatePath);
            }

            using var workbook = new XLWorkbook(templatePath);

            if (!workbook.TryGetWorksheet(
                "Final_Upload_Format",
                out var worksheet))
            {
                throw new InvalidDataException(
                    "Worksheet 'Final_Upload_Format' not found in template.");
            }

            const int startRow = 2;
            int row = startRow;

            foreach (var item in packingList.Items)
            {
                // Copy template formatting before writing values.
                if (row > startRow)
                {
                    worksheet.Row(startRow).CopyTo(worksheet.Row(row));
                }

                // 1. HU / Package Number
                worksheet.Cell(row, 1).Value = item.HuNumber;

                // 2. Equipment Number
                worksheet.Cell(row, 2).Value = item.EquipmentNumber;

                // 3. Order Item Number
                var orderItemCell = worksheet.Cell(row, 3);
                orderItemCell.Style.NumberFormat.Format = "@";
                orderItemCell.Value = item.OrderItemNumber;

                // 4. Material ID
                worksheet.Cell(row, 4).Value = item.MaterialId;

                // 5. Material Description
                worksheet.Cell(row, 5).Value =
                    Limit(item.MaterialDescription);

                // 6. Package Description
                worksheet.Cell(row, 6).Value =
                    Limit(item.PackageDescription);

                // 7. Quantity
                worksheet.Cell(row, 7).Value = item.Quantity;

                // 8. UOM
                worksheet.Cell(row, 8).Value = item.Uom;

                // 9. Length
                worksheet.Cell(row, 9).Value = item.Length;

                // 10. Width
                worksheet.Cell(row, 10).Value = item.Width;

                // 11. Height
                worksheet.Cell(row, 11).Value = item.Height;

                // 12. Net Weight
                worksheet.Cell(row, 12).Value = item.NetWeight;

                // 13. Gross Weight
                worksheet.Cell(row, 13).Value = item.GrossWeight;

                // 14. Volume
                worksheet.Cell(row, 14).Value = item.Volume;

                // 15. Remarks
                worksheet.Cell(row, 15).Value = item.Remarks;

                row++;
            }

            // Save workbook into memory.
            using var stream = new MemoryStream();

            workbook.SaveAs(stream);

            return stream.ToArray();
        }

        private static string Limit(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return "";

            value = value.Trim();

            if (value.Length > 255)
            {
                throw new InvalidDataException(
                    $"Description exceeds the 255-character limit: {value}");
            }

            return value;
        }
    }
}
