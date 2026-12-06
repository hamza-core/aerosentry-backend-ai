using AeroSentry.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroSentry.Api.Controllers;

[Route("api/v1/ml")]
public class MlController : BaseController
{
    private readonly MlClient _mlClient;

    public MlController(MlClient mlClient)
    {
        _mlClient = mlClient;
    }

    // Is the ML service running and are its models loaded? Handy before a demo. Always 200.
    [HttpGet("health")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Health()
    {
        var health = await _mlClient.HealthAsync();
        return Ok(health);
    }
}
