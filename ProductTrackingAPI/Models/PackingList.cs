namespace ProductTrackingAPI.Models
{
    public class PackingList
    {
        public string SalesOrderNumber { get; set; } = "";
        public string DeliveryNumber { get; set; } = "";

        public List<PackingListItem> Items { get; set; } = new();
    }
}
