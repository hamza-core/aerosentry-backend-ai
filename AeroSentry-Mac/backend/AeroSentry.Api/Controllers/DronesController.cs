using AeroSentry.Api.DTOs;
using AeroSentry.Api.Helpers;
using AeroSentry.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroSentry.Api.Controllers;

// Drones (Feature 8). For now every drone is SIMULATED by the backend; see DroneService.
// Live position: the SignalR event "DroneStatusChanged" on /hubs/alerts.
[Route("api/v1/drones")]
public class DronesController : BaseController
{
    private readonly DroneService _droneService;
    private readonly LaserService _laserService;

    public DronesController(DroneService droneService, LaserService laserService)
    {
        _droneService = droneService;
        _laserService = laserService;
    }

    // ---- registry ----

    // GET /api/v1/drones/list?propertyId=...
    [HttpGet("list")]
    public async Task<IActionResult> List(Guid propertyId)
    {
        var drones = await _droneService.ListAsync(CallerId, CallerRole, propertyId);
        return Ok(drones);
    }

    // POST /api/v1/drones/create?propertyId=...      body: { "name": "Drone 1", "laserGridId": "..." }
    [HttpPost("create")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Create(Guid propertyId, DroneRequest request)
    {
        var drone = await _droneService.CreateAsync(CallerId, propertyId, request);
        return StatusCode(201, drone);
    }

    // DELETE /api/v1/drones/delete?propertyId=...&droneId=...
    [HttpDelete("delete")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(Guid propertyId, Guid droneId)
    {
        await _droneService.DeleteAsync(CallerId, propertyId, droneId);
        return NoContent();
    }

    // ---- missions (admins and the property's guards) ----

    // POST /api/v1/drones/dispatch?propertyId=...&droneId=...    body: { "x": 2, "y": 1 }   (a CELL)
    // No x and y = fly to the cell where the lasers see a person right now (X beam x and Y beam y cut -> cell (x, y))
    // (409 when nobody is seen).
    [HttpPost("dispatch")]
    public async Task<IActionResult> Dispatch(Guid propertyId, Guid droneId, DroneDispatchRequest request)
    {
        int x;
        int y;
        if (request.X != null && request.Y != null)
        {
            x = request.X.Value;
            y = request.Y.Value;
        }
        else
        {
            var drone = await _droneService.GetStatusAsync(CallerId, CallerRole, propertyId, droneId);
            var laser = await _laserService.GetLiveAsync(CallerId, CallerRole, propertyId, drone.LaserGridId);
            if (laser.Points.Count == 0)
            {
                throw new ApiException(409, "The lasers do not see anybody right now. Give x and y.");
            }
            x = laser.Points[0].X;
            y = laser.Points[0].Y;
        }

        var status = await _droneService.DispatchAsync(CallerId, CallerRole, propertyId, droneId, x, y);
        return Ok(status);
    }

    // POST /api/v1/drones/recall?propertyId=...&droneId=...      fly home and land
    [HttpPost("recall")]
    public async Task<IActionResult> Recall(Guid propertyId, Guid droneId)
    {
        var status = await _droneService.RecallAsync(CallerId, CallerRole, propertyId, droneId);
        return Ok(status);
    }

    // GET /api/v1/drones/get-status?propertyId=...&droneId=...
    [HttpGet("get-status")]
    public async Task<IActionResult> GetStatus(Guid propertyId, Guid droneId)
    {
        var status = await _droneService.GetStatusAsync(CallerId, CallerRole, propertyId, droneId);
        return Ok(status);
    }

    // GET /api/v1/drones/list-flight-logs?propertyId=...&droneId=...&take=20      newest first
    [HttpGet("list-flight-logs")]
    public async Task<IActionResult> ListFlightLogs(Guid propertyId, Guid droneId, int take = 20)
    {
        var flights = await _droneService.ListFlightLogsAsync(CallerId, CallerRole, propertyId, droneId, take);
        return Ok(flights);
    }
}
