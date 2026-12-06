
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
     @"Order\s*/\s*Item\s+(?<equipment>\d+)\s*/\s*(?<item>\d+)",
     RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Material IDs always start with KM.
        // No fixed length restriction.
        private static readonly Regex MaterialIdRegex = new(
            @"^KM[A-Z0-9]+$",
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
                throw new FileNotFoundException(
                    "PDF file not found.", pdfPath);

            using var document = PdfDocument.Open(pdfPath);

            var result = new PackingList();
            var allPageText = new List<string>();

            PackageData? currentPackage = null;
            MaterialData? pendingMaterial = null;

            foreach (var page in document.GetPages())
            {
                var words = page.GetWords().ToList();

                allPageText.Add(
                    string.Join(" ", words.Select(w => w.Text)));

                var lines = GroupIntoLines(words);

                foreach (var line in lines)
                {
                    var lineText = GetText(line.Words);

                    if (string.IsNullOrWhiteSpace(lineText))
                        continue;

                    // Ignore repeated page headers and table headings.
                    if (IsHeaderOrFooter(lineText))
                        continue;

                    // 1. Material Order/Item line.
                    var orderMatch = OrderItemRegex.Match(lineText);

                    if (orderMatch.Success)
                    {
                        if (pendingMaterial == null)
                        {
                            //throw new InvalidDataException(
                            //    $"Order/Item found without a material row: {lineText}");
                            continue;
                        }

                        var equipmentNumber =
                            orderMatch.Groups["equipment"].Value;

                        var orderItemNumber =
                            orderMatch.Groups["item"].Value;

                        pendingMaterial.Item.EquipmentNumber = equipmentNumber;

                        pendingMaterial.Item.OrderItemNumber =
                            orderItemNumber.PadLeft(6, '0');

                        bool huAlreadyExists = result.Items.Any(x =>
    string.Equals(
        x.HuNumber,
        pendingMaterial.Item.HuNumber,
        StringComparison.OrdinalIgnoreCase));

                        if (!huAlreadyExists)
                        {
                            result.Items.Add(pendingMaterial.Item);
                        }

                        pendingMaterial = null;
                        currentPackage = null;

                        // Keep currentPackage for the next material in the same HU.
                        continue;
                    }

                    // 2. New package/HU row.
                    if (TryGetPackagePosition(
                        line, out var position, out var huNumber))
                    {
                        if (pendingMaterial != null)
                        {
                            throw new InvalidDataException(
                                $"Package {huNumber} started before the previous material was completed.");
                        }

                        currentPackage = ReadPackage(
                            line, position, huNumber);

                        continue;
                    }

                    // Ignore content before the first package.
                    if (currentPackage == null)
                        continue;

                    // 3. New material row.
                    if (TryGetMaterialRow(
                        line, currentPackage, out var material))
                    {
                        //if (pendingMaterial != null)
                        //{
                        //    throw new InvalidDataException(
                        //        "A new material row was found before the previous material's Order/Item line.");
                        //}

                        pendingMaterial = material;
                        continue;
                    }

                    // 4. Multiline material description.
                    //if (pendingMaterial != null)
                    //{
                    //    var descriptionPart =
                    //        GetTextBetween(line.Words, 165, 420);

                    //    if (!string.IsNullOrWhiteSpace(descriptionPart))
                    //    {
                    //        pendingMaterial.Item.MaterialDescription =
                    //            AppendText(
                    //                pendingMaterial.Item.MaterialDescription,
                    //                descriptionPart);
                    //    }

                    //    continue;
                    //}

                    // 5. Multiline package description.
                    if (TryGetPackageDescriptionContinuation(
                        line, out var packageDescriptionPart))
                    {
                        currentPackage.PackageDescription =
                            AppendText(
                                currentPackage.PackageDescription,
                                packageDescriptionPart);
                    }
                }
            }

            //// Check for an unfinished material row.
            //if (pendingMaterial != null)
            //{
            //    throw new InvalidDataException(
            //        $"Missing Order/Item line for material {pendingMaterial.Item.MaterialId}.");
            //}

            // Extract document-level information.
            var fullText = string.Join(
                Environment.NewLine, allPageText);

            result.SalesOrderNumber = result.Items[0].EquipmentNumber;
            //SalesOrderRegex.Match(fullText).Groups[1].Value;

            //result.DeliveryNumber =
            //    DeliveryRegex.Match(fullText).Groups[1].Value;

            if (string.IsNullOrWhiteSpace(result.SalesOrderNumber))
                throw new InvalidDataException(
                    "Sales Order Number not found.");

            //if (string.IsNullOrWhiteSpace(result.DeliveryNumber))
            //    throw new InvalidDataException(
            //        "Delivery Number not found.");

            if (result.Items.Count == 0)
                throw new InvalidDataException(
                    "No material records were extracted.");

            //// Equipment Number fallback.
            //foreach (var item in result.Items)
            //{
            //    if (string.IsNullOrWhiteSpace(item.EquipmentNumber))
            //    {
            //        item.EquipmentNumber =
            //            result.SalesOrderNumber;
            //    }
            //}

            ValidateResult(result);

            return result;
        }

        // -------------------------------------------------------
        // HEADER / FOOTER FILTER
        // -------------------------------------------------------

        private static bool IsHeaderOrFooter(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
                return true;

            var normalized = Regex.Replace(
                line.Trim(), @"\s+", " ");

            return normalized.Contains(
                       "KONE Elevator India Private Ltd",
                       StringComparison.OrdinalIgnoreCase)
                   || normalized.Contains(
                       "KONE Elevator India Private Limited",
                       StringComparison.OrdinalIgnoreCase)
                   || normalized.Contains(
                       "Delivery note / Packing List",
                       StringComparison.OrdinalIgnoreCase)
                   || normalized.Contains(
                       "Delivery number",
                       StringComparison.OrdinalIgnoreCase)
                   || normalized.Contains(
                       "Material_ID",
                       StringComparison.OrdinalIgnoreCase)
                   || normalized.Contains(
                       "Material description",
                       StringComparison.OrdinalIgnoreCase)
                   || normalized.Contains(
                       "Package Nr",
                       StringComparison.OrdinalIgnoreCase);
        }

        // -------------------------------------------------------
        // PACKAGE DESCRIPTION CONTINUATION
        // -------------------------------------------------------

        private static bool TryGetPackageDescriptionContinuation(
            PdfLine line,
            out string description)
        {
            description = "";

            var descriptionText =
                GetTextBetween(line.Words, 60, 420);

            if (string.IsNullOrWhiteSpace(descriptionText))
                return false;

            // Do not treat a line with material quantity/UOM
            // as a package description continuation.
            var materialRowValues =
                GetTextBetween(line.Words, 420, 560);

            if (!string.IsNullOrWhiteSpace(materialRowValues))
                return false;

            description = descriptionText;

            return true;
        }

        // -------------------------------------------------------
        // PDF LINE GROUPING
        // -------------------------------------------------------

        private static List<PdfLine> GroupIntoLines(
            List<Word> words)
        {
            var sortedWords = words
                .OrderByDescending(GetCenterY)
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
            return (word.BoundingBox.Top +
                    word.BoundingBox.Bottom) / 2;
        }

        private static double GetCenterX(Word word)
        {
            return (word.BoundingBox.Left +
                    word.BoundingBox.Right) / 2;
        }

        private static string GetText(List<Word> words)
        {
            return string.Join(
                " ", words.Select(w => w.Text)).Trim();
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

        // -------------------------------------------------------
        // PACKAGE DETECTION
        // -------------------------------------------------------

        //private static bool TryGetPackagePosition(
        //    PdfLine line,
        //    out string position,
        //    out string huNumber)
        //{
        //    position = "";
        //    huNumber = "";

        //    var positionText =
        //        GetTextBetween(line.Words, 20, 50);

        //    var huText =
        //        GetTextBetween(line.Words, 50, 110);

        //    if (!Regex.IsMatch(positionText, @"^\d{1,3}$"))
        //        return false;

        //    if (!Regex.IsMatch(huText, @"^\d{7,12}$"))
        //        return false;

        //    position = positionText;
        //    huNumber = huText;

        //    return true;
        //}

        private static bool TryGetPackagePosition(
    PdfLine line,
    out string position,
    out string huNumber)
        {
            position = "";
            huNumber = "";

            var positionText =
                GetTextBetween(line.Words, 20, 50);

            var huText =
                GetTextBetween(line.Words, 50, 110);

            if (!Regex.IsMatch(positionText.Trim(), @"^\d{1,3}$"))
                return false;

            // Extract only the leading numeric HU value.
            var huMatch = Regex.Match(
                huText.Trim(),
                @"^(\d{7,12})");

            if (!huMatch.Success)
                return false;

            position = positionText.Trim();
            huNumber = huMatch.Groups[1].Value;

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

                PackageDescription =
                    GetTextBetween(line.Words, 110, 245),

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

        // -------------------------------------------------------
        // MATERIAL ROW DETECTION
        // -------------------------------------------------------

        private static bool TryGetMaterialRow(
            PdfLine line,
            PackageData package,
            out MaterialData material)
        {
            material = null!;

            var materialId =
                GetTextBetween(line.Words, 60, 165).Trim();

            var materialDescription =
                GetTextBetween(line.Words, 165, 420);

            var quantityText =
                GetTextBetween(line.Words, 420, 510);

            var uom =
                GetTextBetween(line.Words, 510, 560);

            var hasValidMaterialId =
                !string.IsNullOrWhiteSpace(materialId)
                && MaterialIdRegex.IsMatch(materialId);

            var hasMaterialDetails =
                !string.IsNullOrWhiteSpace(materialDescription)
                && (
                    !string.IsNullOrWhiteSpace(quantityText)
                    || !string.IsNullOrWhiteSpace(uom)
                );

            if (!hasValidMaterialId && !hasMaterialDetails)
                return false;

            // Material ID is optional.
            // Keep it empty when it is missing.
            if (!hasValidMaterialId)
                materialId = "";

            var item = new PackingListItem
            {
                HuNumber = package.HuNumber,

                MaterialId = materialId,

                PackageDescription =
                    package.PackageDescription,

                Length = package.Length,
                Width = package.Width,
                Height = package.Height,

                NetWeight = package.NetWeight,
                GrossWeight = package.GrossWeight,
                Volume = package.Volume,

                MaterialDescription =
                    materialDescription,

                Quantity = ParseNumber(
                    quantityText, true),

                Uom = uom
            };

            material = new MaterialData
            {
                Item = item
            };

            return true;
        }

        // -------------------------------------------------------
        // NUMBER PARSING
        // -------------------------------------------------------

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

        // -------------------------------------------------------
        // TEXT HELPERS
        // -------------------------------------------------------

        private static string AppendText(
            string existing,
            string addition)
        {
            if (string.IsNullOrWhiteSpace(existing))
                return addition.Trim();

            return $"{existing.Trim()} {addition.Trim()}";
        }

        // -------------------------------------------------------
        // VALIDATION
        // -------------------------------------------------------

        private static void ValidateResult(PackingList result)
        {
            // Material IDs are optional.
            // Validate the KM prefix only when an ID exists.
            var invalidMaterialIds = result.Items
                .Where(x =>
                    !string.IsNullOrWhiteSpace(x.MaterialId)
                    && !MaterialIdRegex.IsMatch(x.MaterialId))
                .ToList();

            if (invalidMaterialIds.Count > 0)
            {
                throw new InvalidDataException(
                    "One or more Material IDs are invalid. Material IDs must start with KM.");
            }

            var missingOrderItems = result.Items
                .Where(x =>
                    string.IsNullOrWhiteSpace(x.OrderItemNumber))
                .ToList();

            if (missingOrderItems.Count > 0)
            {
                throw new InvalidDataException(
                    "Some Order Item Numbers are missing.");
            }

            var invalidDescriptions = result.Items
                .Where(x =>
                    (x.MaterialDescription?.Length ?? 0) > 255
                    || (x.PackageDescription?.Length ?? 0) > 255)
                .ToList();

            if (invalidDescriptions.Count > 0)
            {
                throw new InvalidDataException(
                    "One or more descriptions exceed 255 characters.");
            }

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
            {
                throw new InvalidDataException(
                    "Duplicate HU / Order Item / Material combinations found.");
            }
        }

        // -------------------------------------------------------
        // INTERNAL CLASSES
        // -------------------------------------------------------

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
