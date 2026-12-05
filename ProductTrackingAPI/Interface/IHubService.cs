using ProductTrackingAPI.DTOs;
using static ProductTrackingAPI.DTOs.HubTruckDTO;

namespace ProductTrackingAPI.Interface;

public interface IHubService
{    

    Task<List<HubTruckListDto>> GetHubTrucksAsync();

    Task<HubTruckScanResponse> ScanHubHuAsync(
    HubTruckScanRequest request, long userId);

    Task CompleteHubReceiveAsync(
    CompleteHubTruckRequest request,
    long userId);
}