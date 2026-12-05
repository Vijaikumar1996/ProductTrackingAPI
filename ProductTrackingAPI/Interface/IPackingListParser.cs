using ProductTrackingAPI.Models;

namespace ProductTrackingAPI.Interface
{
    public interface IPackingListParser
    {
        PackingList Parse(string pdfPath);
    }
}
