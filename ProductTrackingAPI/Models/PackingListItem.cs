namespace ProductTrackingAPI.Models
{
    public class PackingListItem
    {
        public string HuNumber { get; set; } = "";
        public string EquipmentNumber { get; set; } = "";
        public string OrderItemNumber { get; set; } = "";
        public string MaterialId { get; set; } = "";
        public string MaterialDescription { get; set; } = "";
        public string PackageDescription { get; set; } = "";

        public decimal? Quantity { get; set; }
        public string Uom { get; set; } = "";

        public decimal? Length { get; set; }
        public decimal? Width { get; set; }
        public decimal? Height { get; set; }

        public decimal? NetWeight { get; set; }
        public decimal? GrossWeight { get; set; }
        public decimal? Volume { get; set; }

        public string Remarks { get; set; } = "";
    }
}
