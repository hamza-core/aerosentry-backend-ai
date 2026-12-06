using AeroSentry.Api.DTOs;
using AeroSentry.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroSentry.Api.Controllers;

[Route("api/v1/walls")]
public class WallsController : BaseController
{
    private readonly WallService _wallService;
    private readonly WallCellService _wallCellService;

    public WallsController(WallService wallService, WallCellService wallCellService)
    {
        _wallService = wallService;
        _wallCellService = wallCellService;
    }

    // ---- the wall itself (camera + annotation + laser grid) ----

    // POST /api/v1/walls/create?propertyId=...
    [HttpPost("create")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Create(Guid propertyId, WallRequest request)
    {
        var wall = await _wallService.CreateAsync(CallerId, propertyId, request);
        return StatusCode(201, wall);
    }

    // GET /api/v1/walls/list?propertyId=...
    [HttpGet("list")]
    public async Task<IActionResult> List(Guid propertyId)
    {
        var walls = await _wallService.ListAsync(CallerId, CallerRole, propertyId);
        return Ok(walls);
    }

    // GET /api/v1/walls/get?propertyId=...&wallId=...
    [HttpGet("get")]
    public async Task<IActionResult> Get(Guid propertyId, Guid wallId)
    {
        var wall = await _wallService.GetAsync(CallerId, CallerRole, propertyId, wallId);
        return Ok(wall);
    }

    // PUT /api/v1/walls/update?propertyId=...&wallId=...
    [HttpPut("update")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Update(Guid propertyId, Guid wallId, WallRequest request)
    {
        var wall = await _wallService.UpdateAsync(CallerId, propertyId, wallId, request);
        return Ok(wall);
    }

    // DELETE /api/v1/walls/delete?propertyId=...&wallId=...
    [HttpDelete("delete")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(Guid propertyId, Guid wallId)
    {
        await _wallService.DeleteAsync(CallerId, propertyId, wallId);
        return NoContent();
    }

    // PUT /api/v1/walls/save-annotation?propertyId=...&wallId=...      (Admin)
    // Saves only the wall annotation: the admin draws the top and bottom edge on a camera picture
    // (get one with cameras/get-snapshot, or capture a frame of the playback stream) and sends them here
    // with the picture's size. A running detection picks the new lines up at once.
    [HttpPut("save-annotation")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> SaveAnnotation(Guid propertyId, Guid wallId, WallAnnotationRequest request)
    {
        var wall = await _wallService.SaveAnnotationAsync(CallerId, propertyId, wallId, request);
        return Ok(wall);
    }

    // ---- cells, laser routes and validation of one wall ----

    // PUT /api/v1/walls/save-cells?propertyId=...&wallId=...    body: the full list of cells
    [HttpPut("save-cells")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> SaveCells(Guid propertyId, Guid wallId, List<WallCellRequest> cells)
    {
        var saved = await _wallCellService.SaveCellsAsync(CallerId, propertyId, wallId, cells);
        return Ok(saved);
    }

    // PUT /api/v1/walls/set-cell-route?propertyId=...&wallId=...&cellId=...
    // Body: squares in the order the drone should visit them, e.g. [{"row":0,"col":0},{"row":1,"col":0}]
    [HttpPut("set-cell-route")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> SetCellRoute(Guid propertyId, Guid wallId, Guid cellId, List<GridSquareDto> squares)
    {
        var cell = await _wallCellService.SetRouteAsync(CallerId, propertyId, wallId, cellId, squares);
        return Ok(cell);
    }

    // GET /api/v1/walls/validate?propertyId=...&wallId=...
    [HttpGet("validate")]
    public async Task<IActionResult> Validate(Guid propertyId, Guid wallId)
    {
        var result = await _wallCellService.ValidateAsync(CallerId, CallerRole, propertyId, wallId);
        return Ok(result);
    }
}
