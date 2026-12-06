using AeroSentry.Api.DTOs;
using AeroSentry.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroSentry.Api.Controllers;

// Naming rule for every controller: /api/v1/<feature>/<action>.
// Ids always go in the query string (?propertyId=...), the JSON body holds only data.
[Route("api/v1/properties")]
public class PropertiesController : BaseController
{
    private readonly PropertyService _propertyService;

    public PropertiesController(PropertyService propertyService)
    {
        _propertyService = propertyService;
    }

    // POST /api/v1/properties/create
    [HttpPost("create")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Create(PropertyRequest request)
    {
        var property = await _propertyService.CreateAsync(CallerId, request);
        return StatusCode(201, property);
    }

    // GET /api/v1/properties/list
    [HttpGet("list")]
    public async Task<IActionResult> List(string? search)
    {
        var properties = await _propertyService.ListAsync(CallerId, CallerRole, search);
        return Ok(properties);
    }

    // GET /api/v1/properties/get?propertyId=...
    [HttpGet("get")]
    public async Task<IActionResult> Get(Guid propertyId)
    {
        var property = await _propertyService.GetAsync(CallerId, CallerRole, propertyId);
        return Ok(property);
    }

    // PUT /api/v1/properties/update?propertyId=...
    [HttpPut("update")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Update(Guid propertyId, PropertyRequest request)
    {
        var property = await _propertyService.UpdateAsync(CallerId, propertyId, request);
        return Ok(property);
    }

    // DELETE /api/v1/properties/delete?propertyId=...
    [HttpDelete("delete")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(Guid propertyId)
    {
        await _propertyService.DeleteAsync(CallerId, propertyId);
        return NoContent();
    }

    // ---- which guards work at this property ----

    // GET /api/v1/properties/list-guards?propertyId=...
    [HttpGet("list-guards")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> ListGuards(Guid propertyId)
    {
        var guards = await _propertyService.ListGuardsAsync(CallerId, propertyId);
        return Ok(guards);
    }

    // PUT /api/v1/properties/assign-guard?propertyId=...&guardId=...
    [HttpPut("assign-guard")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> AssignGuard(Guid propertyId, Guid guardId)
    {
        await _propertyService.AssignGuardAsync(CallerId, propertyId, guardId);
        return NoContent();
    }

    // DELETE /api/v1/properties/unassign-guard?propertyId=...&guardId=...
    [HttpDelete("unassign-guard")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> UnassignGuard(Guid propertyId, Guid guardId)
    {
        await _propertyService.UnassignGuardAsync(CallerId, propertyId, guardId);
        return NoContent();
    }
}
