using AeroSentry.Api.DTOs;
using AeroSentry.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroSentry.Api.Controllers;

[Route("api/v1/laser-grids")]
public class LaserGridsController : BaseController
{
    private readonly LaserGridService _laserGridService;

    public LaserGridsController(LaserGridService laserGridService)
    {
        _laserGridService = laserGridService;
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
}
