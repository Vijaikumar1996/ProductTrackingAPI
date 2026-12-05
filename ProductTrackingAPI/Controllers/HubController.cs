using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProductTrackingAPI.DTOs;
using ProductTrackingAPI.Interface;
using ProductTrackingAPI.Services;
using System.Security.Claims;
using static ProductTrackingAPI.DTOs.HubTruckDTO;

namespace ProductTrackingAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
public class HubController : ControllerBase
{
    private readonly IHubService _hubService;

    public HubController(IHubService hubService)
    {
        _hubService = hubService;
    }


    [HttpGet("trucks")]
    public async Task<IActionResult> GetHubTrucks()
    {
        var result =
            await _hubService.GetHubTrucksAsync();

        return Ok(result);
    }

  
    [HttpPost("truck/scan")]
    public async Task<IActionResult> ScanHubHu(
       [FromBody] HubTruckScanRequest request)
    {
        var userId = long.Parse(
            User.FindFirstValue(
                ClaimTypes.NameIdentifier)!);

        var result =
            await _hubService.ScanHubHuAsync(
                request,
                userId);

        return Ok(result);
    }


    [HttpPost("complete")]
    public async Task<IActionResult> CompleteHubReceive(
        [FromBody] CompleteHubTruckRequest request)
    {

        var userId = long.Parse(
         User.FindFirstValue(
             ClaimTypes.NameIdentifier)!);

        await _hubService.CompleteHubReceiveAsync(
            request,
            userId);

        return Ok(new
        {
            message =
                "Hub receiving completed successfully."
        });
    }
}