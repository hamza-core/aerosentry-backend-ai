using AeroSentry.Api.DTOs;
using AeroSentry.Api.Helpers;
using AeroSentry.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroSentry.Api.Controllers;

[Route("api/v1/detection")]
public class DetectionController : BaseController
{
    private readonly DetectionService _detectionService;

    public DetectionController(DetectionService detectionService)
    {
        _detectionService = detectionService;
    }

    // POST /api/v1/detection/start?propertyId=...&wallId=...[&threshold=0.5]
    [HttpPost("start")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Start(Guid propertyId, Guid wallId, double? threshold)
    {
        var result = await _detectionService.StartAsync(CallerId, propertyId, wallId, threshold);
        return Ok(result);
    }

    // POST /api/v1/detection/send-frame?propertyId=...&wallId=...
    // multipart/form-data: frame (JPEG file), optional frameIndex and timestampSeconds.
    [HttpPost("send-frame")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> SendFrame(Guid propertyId, Guid wallId, [FromForm] DetectionFrameRequest request)
    {
        var jpeg = await UploadReader.ReadBytesAsync(request.Frame);
        var result = await _detectionService.FrameAsync(
            CallerId, propertyId, wallId, jpeg, request.FrameIndex, request.TimestampSeconds);
        return Ok(result);
    }

    // POST /api/v1/detection/stop?propertyId=...&wallId=...
    [HttpPost("stop")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Stop(Guid propertyId, Guid wallId)
    {
        var result = await _detectionService.StopAsync(CallerId, propertyId, wallId);
        return Ok(result);
    }

    // GET /api/v1/detection/list-events?propertyId=...&wallId=...&page=1&pageSize=20
    [HttpGet("list-events")]
    public async Task<IActionResult> ListEvents(Guid propertyId, Guid wallId, int page = 1, int pageSize = 20)
    {
        var events = await _detectionService.ListEventsAsync(CallerId, CallerRole, propertyId, wallId, page, pageSize);
        return Ok(events);
    }
}
