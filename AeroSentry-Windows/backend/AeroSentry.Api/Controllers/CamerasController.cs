using AeroSentry.Api.DTOs;
using AeroSentry.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroSentry.Api.Controllers;

[Route("api/v1/cameras")]
public class CamerasController : BaseController
{
    private readonly CameraService _cameraService;

    public CamerasController(CameraService cameraService)
    {
        _cameraService = cameraService;
    }

    // POST /api/v1/cameras/create?propertyId=...
    [HttpPost("create")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Create(Guid propertyId, CameraRequest request)
    {
        var camera = await _cameraService.CreateAsync(CallerId, propertyId, request);
        return StatusCode(201, camera);
    }

    // GET /api/v1/cameras/list?propertyId=...
    [HttpGet("list")]
    public async Task<IActionResult> List(Guid propertyId)
    {
        var cameras = await _cameraService.ListAsync(CallerId, CallerRole, propertyId);
        return Ok(cameras);
    }

    // GET /api/v1/cameras/get?propertyId=...&cameraId=...
    [HttpGet("get")]
    public async Task<IActionResult> Get(Guid propertyId, Guid cameraId)
    {
        var camera = await _cameraService.GetAsync(CallerId, CallerRole, propertyId, cameraId);
        return Ok(camera);
    }

    // PUT /api/v1/cameras/update?propertyId=...&cameraId=...
    [HttpPut("update")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Update(Guid propertyId, Guid cameraId, CameraRequest request)
    {
        var camera = await _cameraService.UpdateAsync(CallerId, propertyId, cameraId, request);
        return Ok(camera);
    }

    // DELETE /api/v1/cameras/delete?propertyId=...&cameraId=...
    [HttpDelete("delete")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(Guid propertyId, Guid cameraId)
    {
        await _cameraService.DeleteAsync(CallerId, propertyId, cameraId);
        return NoContent();
    }

    // POST /api/v1/cameras/test-connection?propertyId=...   (nothing is saved)
    [HttpPost("test-connection")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> TestConnection(Guid propertyId, CameraRequest request)
    {
        var result = await _cameraService.TestAsync(CallerId, propertyId, request);
        return Ok(result);
    }

    // GET /api/v1/cameras/get-snapshot?propertyId=...&cameraId=...      (Admin)
    // Answers with the picture itself (image/jpeg). Its size is in the headers X-Frame-Width and X-Frame-Height:
    // send those as frameWidth / frameHeight when you save the annotation (walls/save-annotation).
    [HttpGet("get-snapshot")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetSnapshot(Guid propertyId, Guid cameraId)
    {
        var snapshot = await _cameraService.GetSnapshotAsync(CallerId, propertyId, cameraId);

        Response.Headers["X-Frame-Width"] = snapshot.Width.ToString();
        Response.Headers["X-Frame-Height"] = snapshot.Height.ToString();
        return File(snapshot.Image, "image/jpeg");
    }
}
