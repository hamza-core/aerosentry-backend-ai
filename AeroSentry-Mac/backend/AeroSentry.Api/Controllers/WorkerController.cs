using System.Security.Cryptography;
using System.Text;
using AeroSentry.Api.DTOs;
using AeroSentry.Api.Helpers;
using AeroSentry.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroSentry.Api.Controllers;

// For the ingest worker, a separate program that reads the camera streams. It has no user account, so it proves itself
// with a shared key in the X-Worker-Key header (config key Worker:ApiKey). Users' login tokens do not work here, and
// the worker's key works nowhere else.
[Route("api/v1/worker")]
[AllowAnonymous]   // no login token here; the key is checked in every action instead
public class WorkerController : BaseController
{
    private readonly DetectionService _detectionService;
    private readonly PreviewService _previewService;
    private readonly IConfiguration _config;

    public WorkerController(DetectionService detectionService, PreviewService previewService, IConfiguration config)
    {
        _detectionService = detectionService;
        _previewService = previewService;
        _config = config;
    }

    // GET /api/v1/worker/get-jobs  -> the walls to watch right now
    [HttpGet("get-jobs")]
    public async Task<IActionResult> GetJobs()
    {
        CheckWorkerKey();

        var jobs = await _detectionService.ListJobsAsync();
        return Ok(jobs);
    }

    // POST /api/v1/worker/send-frame?wallId=...
    // multipart/form-data: frame (JPEG file), frameIndex, timestampSeconds. Same answer as detection/send-frame.
    [HttpPost("send-frame")]
    public async Task<IActionResult> SendFrame(Guid wallId, [FromForm] DetectionFrameRequest request)
    {
        CheckWorkerKey();

        var jpeg = await UploadReader.ReadBytesAsync(request.Frame);
        var result = await _detectionService.WorkerFrameAsync(wallId, jpeg, request.FrameIndex, request.TimestampSeconds);
        return Ok(result);
    }

    // POST /api/v1/worker/post-preview?wallId=...
    // multipart/form-data: frame (a JPEG file): the camera picture with the people the model found drawn on it.
    // The apps watch it at detection/preview. 204 = stored, 400 = not a JPEG or too big.
    [HttpPost("post-preview")]
    [RequestSizeLimit(3 * 1024 * 1024)]
    public async Task<IActionResult> PostPreview(Guid wallId, [FromForm] DetectionFrameRequest request)
    {
        CheckWorkerKey();

        var jpeg = await UploadReader.ReadBytesAsync(request.Frame);
        if (!_previewService.Publish(wallId, jpeg))
        {
            throw new ApiException(400, "The preview must be a JPEG picture of at most 2 MB");
        }

        return NoContent();
    }

    // Stops the request with 401 when the key is missing or wrong.
    private void CheckWorkerKey()
    {
        var expected = _config["Worker:ApiKey"];
        var given = Request.Headers["X-Worker-Key"].ToString();

        // No key configured (or the example's "CHANGE-ME" text still there) = these functions are closed to everybody.
        var keyIsSet = !string.IsNullOrEmpty(expected) && !expected.StartsWith("CHANGE-ME");

        // FixedTimeEquals takes the same time whether the first or the last character differs.
        if (!keyIsSet || given.Length == 0 ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected!), Encoding.UTF8.GetBytes(given)))
        {
            throw new ApiException(401, "Missing or wrong worker key");
        }
    }
}
