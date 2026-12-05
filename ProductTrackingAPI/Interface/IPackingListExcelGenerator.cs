using ProductTrackingAPI.Models;

namespace ProductTrackingAPI.Interface
{
    public interface IPackingListExcelGenerator
    {
        byte[] Generate(
            PackingList packingList,
            string templatePath);
    }
}
