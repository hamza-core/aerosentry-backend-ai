using AeroSentry.Api.DTOs;
using AeroSentry.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroSentry.Api.Controllers;

[Route("api/v1/laser-grids")]
public class LaserGridsController : BaseController
{
    private readonly LaserGridService _laserGridService;
    private readonly LaserService _laserService;

    public LaserGridsController(LaserGridService laserGridService, LaserService laserService)
    {
        _laserGridService = laserGridService;
        _laserService = laserService;
    }

    // POST /api/v1/laser-grids/create?propertyId=...
    [HttpPost("create")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Create(Guid propertyId, LaserGridRequest request)
    {
        var grid = await _laserGridService.CreateAsync(CallerId, propertyId, request);
        return StatusCode(201, grid);
    }

    // GET /api/v1/laser-grids/list?propertyId=...
    [HttpGet("list")]
    public async Task<IActionResult> List(Guid propertyId)
    {
        var grids = await _laserGridService.ListAsync(CallerId, CallerRole, propertyId);
        return Ok(grids);
    }

    // GET /api/v1/laser-grids/get?propertyId=...&gridId=...
    [HttpGet("get")]
    public async Task<IActionResult> Get(Guid propertyId, Guid gridId)
    {
        var grid = await _laserGridService.GetAsync(CallerId, CallerRole, propertyId, gridId);
        return Ok(grid);
    }

    // PUT /api/v1/laser-grids/update?propertyId=...&gridId=...
    [HttpPut("update")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Update(Guid propertyId, Guid gridId, LaserGridRequest request)
    {
        var grid = await _laserGridService.UpdateAsync(CallerId, propertyId, gridId, request);
        return Ok(grid);
    }

    // DELETE /api/v1/laser-grids/delete?propertyId=...&gridId=...
    [HttpDelete("delete")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(Guid propertyId, Guid gridId)
    {
        await _laserGridService.DeleteAsync(CallerId, propertyId, gridId);
        return NoContent();
    }

    // ---- the real lasers ----

    // GET /api/v1/laser-grids/live?propertyId=...&gridId=...
    // The grid right now: cut beams and where someone stands. After this, follow the SignalR event "LaserState".
    [HttpGet("live")]
    public async Task<IActionResult> Live(Guid propertyId, Guid gridId)
    {
        var state = await _laserService.GetLiveAsync(CallerId, CallerRole, propertyId, gridId);
        return Ok(state);
    }

    // GET /api/v1/laser-grids/cuts?propertyId=...&gridId=...&take=50
    // The log of cuts, newest first.
    [HttpGet("cuts")]
    public async Task<IActionResult> Cuts(Guid propertyId, Guid gridId, int take = 50)
    {
        var cuts = await _laserService.ListCutsAsync(CallerId, CallerRole, propertyId, gridId, take);
        return Ok(cuts);
    }

    // POST /api/v1/laser-grids/simulate?propertyId=...&gridId=...    body: { "cutX": [1], "cutY": [2] }
    // Pretend beams are cut (drone coordinates), to test without the real lasers. Empty lists = all clear.
    [HttpPost("simulate")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Simulate(Guid propertyId, Guid gridId, LaserSimulateRequest request)
    {
        var state = await _laserService.SimulateAsync(CallerId, propertyId, gridId, request);
        return Ok(state);
    }
}
