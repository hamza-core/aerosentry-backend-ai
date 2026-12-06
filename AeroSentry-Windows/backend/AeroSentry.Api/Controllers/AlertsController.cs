using AeroSentry.Api.DTOs;
using AeroSentry.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace AeroSentry.Api.Controllers;

[Route("api/v1/alerts")]
public class AlertsController : BaseController
{
    private readonly AlertService _alertService;

    public AlertsController(AlertService alertService)
    {
        _alertService = alertService;
    }

    // GET /api/v1/alerts/list[?propertyId=...][&status=New][&page=1&pageSize=20]
    // Newest first. Without propertyId: every property the caller can see (admin: own, guard: assigned).
    [HttpGet("list")]
    public async Task<IActionResult> List(Guid? propertyId, string? status, int page = 1, int pageSize = 20)
    {
        var alerts = await _alertService.ListAsync(CallerId, CallerRole, propertyId, status, page, pageSize);
        return Ok(alerts);
    }

    // GET /api/v1/alerts/get?alertId=...
    [HttpGet("get")]
    public async Task<IActionResult> Get(Guid alertId)
    {
        var alert = await _alertService.GetAsync(CallerId, CallerRole, alertId);
        return Ok(alert);
    }

    // ---- alert actions (admins and assigned guards; escalate is admin only) ----
    // Each returns the updated alert and pushes "AlertUpdated" over SignalR. The body is optional: { "note": "..." }.
    // 409 when the alert's status does not allow the action (see AlertRules).

    // POST /api/v1/alerts/acknowledge?alertId=...      New -> Acknowledged
    [HttpPost("acknowledge")]
    public async Task<IActionResult> Acknowledge(Guid alertId, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] AlertActionRequest? request = null)
    {
        return await ChangeStatus(alertId, AlertRules.Acknowledge, request);
    }

    // POST /api/v1/alerts/mark-false-alarm?alertId=... New or Acknowledged -> FalseAlarm
    [HttpPost("mark-false-alarm")]
    public async Task<IActionResult> MarkFalseAlarm(Guid alertId, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] AlertActionRequest? request = null)
    {
        return await ChangeStatus(alertId, AlertRules.MarkFalseAlarm, request);
    }

    // POST /api/v1/alerts/close?alertId=...            New, Acknowledged or Escalated -> Closed
    [HttpPost("close")]
    public async Task<IActionResult> Close(Guid alertId, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] AlertActionRequest? request = null)
    {
        return await ChangeStatus(alertId, AlertRules.Close, request);
    }

    // POST /api/v1/alerts/escalate?alertId=...         New or Acknowledged -> Escalated (admin only)
    [HttpPost("escalate")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Escalate(Guid alertId, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] AlertActionRequest? request = null)
    {
        return await ChangeStatus(alertId, AlertRules.Escalate, request);
    }

    // POST /api/v1/alerts/confirm-authorized?alertId=...   New or Acknowledged -> ConfirmedAuthorized
    // "I looked at the picture and this is an authorized person." Final, and the history records who confirmed it.
    [HttpPost("confirm-authorized")]
    public async Task<IActionResult> ConfirmAuthorized(Guid alertId, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] AlertActionRequest? request = null)
    {
        return await ChangeStatus(alertId, AlertRules.ConfirmAuthorized, request);
    }

    // GET /api/v1/alerts/get-snapshot?alertId=...   the picture taken at the moment of the alarm, to see who it is
    [HttpGet("get-snapshot")]
    public async Task<IActionResult> GetSnapshot(Guid alertId)
    {
        var photo = await _alertService.GetSnapshotAsync(CallerId, CallerRole, alertId);
        return File(photo.Bytes, photo.ContentType);
    }

    // GET /api/v1/alerts/list-actions?alertId=...      who did what, oldest first
    [HttpGet("list-actions")]
    public async Task<IActionResult> ListActions(Guid alertId)
    {
        var actions = await _alertService.ListActionsAsync(CallerId, CallerRole, alertId);
        return Ok(actions);
    }

    // The five buttons above all do this, with a different action.
    private async Task<IActionResult> ChangeStatus(Guid alertId, string action, AlertActionRequest? request)
    {
        string? note = null;
        if (request != null)
        {
            note = request.Note;
        }

        var alert = await _alertService.ChangeStatusAsync(CallerId, CallerRole, alertId, action, note);
        return Ok(alert);
    }
}
