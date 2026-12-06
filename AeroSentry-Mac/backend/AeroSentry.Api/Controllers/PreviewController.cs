using AeroSentry.Api.Helpers;
using AeroSentry.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace AeroSentry.Api.Controllers;

[Route("api/v1/detection")]
public class PreviewController : BaseController
{
    // If no new picture arrives for this long the worker has stopped: end the stream so the app notices and reconnects,
    // instead of showing a frozen picture as if it were live.
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan FirstPictureWait = TimeSpan.FromSeconds(5);

    private readonly PreviewService _preview;

    public PreviewController(PreviewService preview)
    {
        _preview = preview;
    }

    // GET /api/v1/detection/preview?propertyId=...&wallId=...      (any role that can see the property)
    // A never-ending picture stream (multipart/x-mixed-replace, like an IP camera's MJPEG) of the wall with the people the
    // model found drawn on it. 404 when the wall is not yours, or when no picture comes in (wall not watched, worker off).
    [HttpGet("preview")]
    public async Task<IActionResult> Preview(Guid propertyId, Guid wallId, CancellationToken cancel)
    {
        if (!await _preview.CanViewAsync(CallerId, CallerRole, propertyId, wallId))
        {
            throw new ApiException(404, "Wall not found");
        }

        // Wait a moment for the first picture.
        var giveUp = DateTime.UtcNow + FirstPictureWait;
        while (!HasFreshPicture(wallId) && DateTime.UtcNow < giveUp && !cancel.IsCancellationRequested)
        {
            await Task.Delay(100, CancellationToken.None);
        }
        if (!HasFreshPicture(wallId))
        {
            throw new ApiException(404, "No live picture: the wall is not being watched, or the ingest worker is not running");
        }

        Response.ContentType = "multipart/x-mixed-replace; boundary=frame";
        Response.Headers.CacheControl = "no-store";

        long lastSent = -1;
        var lastNew = DateTime.UtcNow;
        try
        {
            while (!cancel.IsCancellationRequested)
            {
                var frame = _preview.Latest(wallId);
                if (frame != null && frame.Sequence != lastSent && DateTime.UtcNow - frame.AtUtc < StaleAfter)
                {
                    lastSent = frame.Sequence;
                    lastNew = DateTime.UtcNow;
                    await Response.WriteAsync($"--frame\r\nContent-Type: image/jpeg\r\nContent-Length: {frame.Jpeg.Length}\r\n\r\n", cancel);
                    await Response.Body.WriteAsync(frame.Jpeg, cancel);
                    await Response.WriteAsync("\r\n", cancel);
                    await Response.Body.FlushAsync(cancel);
                }
                else if (DateTime.UtcNow - lastNew > StaleAfter)
                {
                    break;
                }
                else
                {
                    await Task.Delay(80, cancel);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The app closed the screen: normal.
        }
        return new EmptyResult();
    }

    // A picture older than StaleAfter is from a worker that has stopped: it must not be shown as if it were live.
    private bool HasFreshPicture(Guid wallId)
    {
        var latest = _preview.Latest(wallId);
        return latest != null && DateTime.UtcNow - latest.AtUtc < StaleAfter;
    }
}
