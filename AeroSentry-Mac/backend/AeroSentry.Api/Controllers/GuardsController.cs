using AeroSentry.Api.DTOs;
using AeroSentry.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroSentry.Api.Controllers;

[Route("api/v1/guards")]
[Authorize(Roles = "Admin")]
public class GuardsController : BaseController
{
    private readonly GuardService _guardService;

    public GuardsController(GuardService guardService)
    {
        _guardService = guardService;
    }

    // POST /api/v1/guards/create
    [HttpPost("create")]
    public async Task<IActionResult> Create(RegisterRequest request)
    {
        var guard = await _guardService.CreateAsync(CallerId, request);
        return StatusCode(201, guard);
    }

    // GET /api/v1/guards/list                          -> all my guards
    // GET /api/v1/guards/list?status=Active|Suspended  -> only that status
    [HttpGet("list")]
    public async Task<IActionResult> List(string? status = null)
    {
        var guards = await _guardService.ListAsync(CallerId, status);
        return Ok(guards);
    }

    // PATCH /api/v1/guards/set-status?guardId=...   body: { "status": "Suspended" }
    [HttpPatch("set-status")]
    public async Task<IActionResult> SetStatus(Guid guardId, UpdateGuardStatusRequest request)
    {
        var guard = await _guardService.SetStatusAsync(CallerId, guardId, request.Status);
        return Ok(guard);
    }

    // DELETE /api/v1/guards/delete?guardId=...
    [HttpDelete("delete")]
    public async Task<IActionResult> Delete(Guid guardId)
    {
        await _guardService.DeleteAsync(CallerId, guardId);
        return NoContent();
    }
}
