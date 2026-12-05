
using System.Globalization;
using System.Text.RegularExpressions;
using ProductTrackingAPI.Interface;
using ProductTrackingAPI.Models;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace ProductTrackingAPI.Services
{
    public class KonePackingListParser : IPackingListParser
    {
        private const double LineTolerance = 2.5;

        private static readonly Regex OrderItemRegex = new(
            @"Order\s*/\s*Item\s+\d+\s*/\s*(?<item>\d+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex MaterialIdRegex = new(
            @"^[A-Z0-9][A-Z0-9_-]{5,}$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex SalesOrderRegex = new(
            @"SL\s+sales\s+order\s*:?\s*(\d{9,})",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex DeliveryRegex = new(
            @"Delivery\s+number\s*:?\s*(\d{8,})",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public PackingList Parse(string pdfPath)
        {
            if (!File.Exists(pdfPath))
                throw new FileNotFoundException("PDF file not found.", pdfPath);

            using var document = PdfDocument.Open(pdfPath);

            var result = new PackingList();

            var allPageText = new List<string>();

            PackageData? currentPackage = null;
            MaterialData? pendingMaterial = null;

            foreach (var page in document.GetPages())
            {
                var words = page.GetWords().ToList();

                allPageText.Add(string.Join(" ", words.Select(w => w.Text)));

                var lines = GroupIntoLines(words);

                foreach (var line in lines)
                {
                    var lineText = GetText(line.Words);

                    if (string.IsNullOrWhiteSpace(lineText))
                        continue;

                    // Ignore page headers and table headings.
                    if (lineText.Contains("Delivery number", StringComparison.OrdinalIgnoreCase)
                        || lineText.Contains("Material_ID", StringComparison.OrdinalIgnoreCase)
                        || lineText.Contains("Material description", StringComparison.OrdinalIgnoreCase)
                        || lineText.Contains("Package Nr", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    // 1. Material Order/Item line.
                    var orderMatch = OrderItemRegex.Match(lineText);

                    if (orderMatch.Success)
                    {
                        if (pendingMaterial == null || currentPackage == null)
                        {
                            throw new InvalidDataException(
                                $"Order/Item found without a material/package: {lineText}");
                        }

                        pendingMaterial.Item.OrderItemNumber =
                            orderMatch.Groups["item"].Value.PadLeft(6, '0');

                        result.Items.Add(pendingMaterial.Item);

                        pendingMaterial = null;
                        continue;
                    }

                    // 2. New package/HU row.
                    if (TryGetPackagePosition(line, out var position, out var huNumber))
                    {
                        if (pendingMaterial != null)
                        {
                            throw new InvalidDataException(
                                $"Package {huNumber} started before the previous material was completed.");
                        }

                        currentPackage = ReadPackage(line, position, huNumber);
                        continue;
                    }

                    // 3. New material ID row.
                    if (TryGetMaterialId(line, out var materialId))
                    {
                        if (currentPackage == null)
                        {
                            throw new InvalidDataException(
                                $"Material {materialId} found before a package row.");
                        }

                        if (pendingMaterial != null)
                        {
                            throw new InvalidDataException(
                                $"Material {materialId} found before the previous material's Order/Item line.");
                        }

                        pendingMaterial = ReadMaterial(line, currentPackage, materialId);
                        continue;
                    }

                    // 4. Multiline material description.
                    if (pendingMaterial != null)
                    {
                        var descriptionPart = GetTextBetween(line.Words, 165, 420);

                        if (!string.IsNullOrWhiteSpace(descriptionPart))
                        {
                            pendingMaterial.Item.MaterialDescription =
                                AppendText(
                                    pendingMaterial.Item.MaterialDescription,
                                    descriptionPart);
                        }

                        continue;
                    }

                    // 5. Multiline package description.
                    if (currentPackage != null)
                    {
                        var descriptionPart = GetTextBetween(line.Words, 110, 250);

                        if (!string.IsNullOrWhiteSpace(descriptionPart))
                        {
                            currentPackage.PackageDescription =
                                AppendText(
                                    currentPackage.PackageDescription,
                                    descriptionPart);
                        }
                    }
                }
            }

            if (pendingMaterial != null)
            {
                throw new InvalidDataException(
                    $"Missing Order/Item line for material {pendingMaterial.Item.MaterialId}.");
            }

            // Extract document-level information.
            var fullText = string.Join(Environment.NewLine, allPageText);

            result.SalesOrderNumber =
                SalesOrderRegex.Match(fullText).Groups[1].Value;

            result.DeliveryNumber =
                DeliveryRegex.Match(fullText).Groups[1].Value;

            if (string.IsNullOrWhiteSpace(result.SalesOrderNumber))
                throw new InvalidDataException("Sales Order Number not found.");

            if (string.IsNullOrWhiteSpace(result.DeliveryNumber))
                throw new InvalidDataException("Delivery Number not found.");

            if (result.Items.Count == 0)
                throw new InvalidDataException("No material records were extracted.");

            // Apply document-level equipment number fallback.
            foreach (var item in result.Items)
            {
                if (string.IsNullOrWhiteSpace(item.EquipmentNumber))
                    item.EquipmentNumber = result.SalesOrderNumber;
            }

            ValidateResult(result);

            return result;
        }

        private static List<PdfLine> GroupIntoLines(List<Word> words)
        {
            var sortedWords = words
                .OrderByDescending(w => GetCenterY(w))
                .ThenBy(w => w.BoundingBox.Left)
                .ToList();

            var lines = new List<PdfLine>();

            foreach (var word in sortedWords)
            {
                var centerY = GetCenterY(word);

                var existingLine = lines.FirstOrDefault(
                    l => Math.Abs(l.CenterY - centerY) <= LineTolerance);

                if (existingLine == null)
                {
                    existingLine = new PdfLine();
                    lines.Add(existingLine);
                }

                existingLine.Words.Add(word);

                existingLine.CenterY =
                    existingLine.Words.Average(GetCenterY);
            }

            foreach (var line in lines)
            {
                line.Words = line.Words
                    .OrderBy(w => w.BoundingBox.Left)
                    .ToList();
            }

            return lines
                .OrderByDescending(l => l.CenterY)
                .ToList();
        }

        private static double GetCenterY(Word word)
        {
            return (word.BoundingBox.Top + word.BoundingBox.Bottom) / 2;
        }

        private static double GetCenterX(Word word)
        {
            return (word.BoundingBox.Left + word.BoundingBox.Right) / 2;
        }

        private static string GetText(List<Word> words)
        {
            return string.Join(" ", words.Select(w => w.Text)).Trim();
        }

        private static string GetTextBetween(
            List<Word> words,
            double minX,
            double maxX)
        {
            return string.Join(
                " ",
                words
                    .Where(w =>
                    {
                        var x = GetCenterX(w);
                        return x >= minX && x < maxX;
                    })
                    .OrderBy(w => w.BoundingBox.Left)
                    .Select(w => w.Text)
            ).Trim();
        }

        private static bool TryGetPackagePosition(
            PdfLine line,
            out string position,
            out string huNumber)
        {
            position = "";
            huNumber = "";

            var positionText = GetTextBetween(line.Words, 20, 50);
            var huText = GetTextBetween(line.Words, 50, 110);

            if (!Regex.IsMatch(positionText, @"^\d{1,3}$"))
                return false;

            if (!Regex.IsMatch(huText, @"^\d{7,12}$"))
                return false;

            position = positionText;
            huNumber = huText;

            return true;
        }

        private static PackageData ReadPackage(
            PdfLine line,
            string position,
            string huNumber)
        {
            return new PackageData
            {
                Position = position,
                HuNumber = huNumber,

                PackageDescription = GetTextBetween(
                    line.Words, 110, 245),

                Length = ParseNumber(
                    GetTextBetween(line.Words, 240, 300), false),

                Width = ParseNumber(
                    GetTextBetween(line.Words, 300, 350), false),

                Height = ParseNumber(
                    GetTextBetween(line.Words, 350, 395), false),

                NetWeight = ParseNumber(
                    GetTextBetween(line.Words, 395, 440), true),

                GrossWeight = ParseNumber(
                    GetTextBetween(line.Words, 440, 495), true),

                Volume = ParseNumber(
                    GetTextBetween(line.Words, 495, 560), true)
            };
        }

        private static bool TryGetMaterialId(
            PdfLine line,
            out string materialId)
        {
            materialId = GetTextBetween(line.Words, 60, 165);

            return MaterialIdRegex.IsMatch(materialId);
        }

        private static MaterialData ReadMaterial(
            PdfLine line,
            PackageData package,
            string materialId)
        {
            var item = new PackingListItem
            {
                HuNumber = package.HuNumber,
                MaterialId = materialId,

                PackageDescription = package.PackageDescription,

                Length = package.Length,
                Width = package.Width,
                Height = package.Height,

                NetWeight = package.NetWeight,
                GrossWeight = package.GrossWeight,
                Volume = package.Volume,

                MaterialDescription = GetTextBetween(
                    line.Words, 165, 420),

                Quantity = ParseNumber(
                    GetTextBetween(line.Words, 420, 510), true),

                Uom = GetTextBetween(
                    line.Words, 510, 560)
            };

            return new MaterialData
            {
                Item = item
            };
        }

        private static decimal? ParseNumber(
            string value,
            bool commaIsDecimal)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;

            value = value.Trim();

            // Remove spaces used inside formatted numbers.
            value = value.Replace(" ", "");

            if (value.Contains(',') && value.Contains('.'))
            {
                // Example: 1,234.500
                value = value.Replace(",", "");
            }
            else if (value.Contains(','))
            {
                if (commaIsDecimal)
                {
                    // Example: 1,100 -> 1.100
                    value = value.Replace(',', '.');
                }
                else
                {
                    // Example: 2,000 -> 2000
                    value = value.Replace(",", "");
                }
            }

            if (decimal.TryParse(
                value,
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out var number))
            {
                return number;
            }

            return null;
        }

        private static string AppendText(string existing, string addition)
        {
            if (string.IsNullOrWhiteSpace(existing))
                return addition.Trim();

            return $"{existing.Trim()} {addition.Trim()}";
        }

        private static void ValidateResult(PackingList result)
        {
            var missingMaterialIds = result.Items
                .Where(x => string.IsNullOrWhiteSpace(x.MaterialId))
                .ToList();

            if (missingMaterialIds.Count > 0)
                throw new InvalidDataException("Some material IDs are missing.");

            var missingOrderItems = result.Items
                .Where(x => string.IsNullOrWhiteSpace(x.OrderItemNumber))
                .ToList();

            if (missingOrderItems.Count > 0)
                throw new InvalidDataException("Some Order Item Numbers are missing.");

            var invalidDescriptions = result.Items
                .Where(x =>
                    x.MaterialDescription.Length > 255 ||
                    x.PackageDescription.Length > 255)
                .ToList();

            if (invalidDescriptions.Count > 0)
                throw new InvalidDataException(
                    "One or more descriptions exceed 255 characters.");

            var duplicateRows = result.Items
                .GroupBy(x => new
                {
                    x.HuNumber,
                    x.OrderItemNumber,
                    x.MaterialId
                })
                .Where(g => g.Count() > 1)
                .ToList();

            if (duplicateRows.Count > 0)
                throw new InvalidDataException(
                    "Duplicate HU / Order Item / Material combinations found.");
        }

        private class PdfLine
        {
            public List<Word> Words { get; set; } = new();

            public double CenterY { get; set; }
        }

        private class PackageData
        {
            public string Position { get; set; } = "";
            public string HuNumber { get; set; } = "";
            public string PackageDescription { get; set; } = "";

            public decimal? Length { get; set; }
            public decimal? Width { get; set; }
            public decimal? Height { get; set; }

            public decimal? NetWeight { get; set; }
            public decimal? GrossWeight { get; set; }
            public decimal? Volume { get; set; }
        }

        private class MaterialData
        {
            public PackingListItem Item { get; set; } = new();
        }
    }
}
