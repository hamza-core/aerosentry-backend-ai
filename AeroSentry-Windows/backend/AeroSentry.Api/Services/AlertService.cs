using AeroSentry.Api.Data;
using AeroSentry.Api.DTOs;
using AeroSentry.Api.Helpers;
using AeroSentry.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace AeroSentry.Api.Services;

// Alerts: create one when the model raises an alarm, list them, change their status, and show their history.
public class AlertService
{
    private readonly AppDbContext _db;
    private readonly AccessService _access;
    private readonly AlertNotifier _notifier;
    private readonly ILogger<AlertService> _logger;
    private readonly DroneService _drones;

    public AlertService(AppDbContext db, AccessService access, AlertNotifier notifier, ILogger<AlertService> logger, DroneService drones)
    {
        _db = db;
        _access = access;
        _notifier = notifier;
        _logger = logger;
        _drones = drones;
    }

    // Called by the detection service for every alarm. `detection` is not saved yet: the event and its alert are
    // saved together, then pushed to the apps.
    public async Task<AlertResponse> CreateForDetectionAsync(DetectionEvent detection, Guid propertyId, RecognizedPersonDto? recognized = null, bool autoResponseSkipped = false)
    {
        var alert = new Alert();
        alert.DetectionEvent = detection;   // links by navigation: both rows are saved together below
        alert.PropertyId = propertyId;
        alert.WallId = detection.WallId;
        alert.CellId = detection.CellId;
        alert.CellLabel = detection.CellLabel;
        alert.Probability = detection.Probability;
        alert.AutoResponseSkipped = autoResponseSkipped;

        // Only when the face service recognised an authorized person.
        if (recognized != null)
        {
            alert.RecognizedPersonId = recognized.Id;
            alert.RecognizedPersonName = recognized.Name;
            alert.RecognizedPersonCategory = recognized.Category;
            alert.RecognitionScore = recognized.Score;
        }

        _db.Alerts.Add(alert);
        await _db.SaveChangesAsync();   // saves the detection event and the alert in one go

        var response = await LoadResponseAsync(alert.Id);

        await PushAsync(response, "AlertRaised");

        // The camera saw a person at a wall section: send the drone to the laser cells mapped to that section. A problem
        // with the drone must never stop the alert itself.
        try
        {
            await _drones.DispatchForAlertAsync(alert);
        }
        catch (Exception error)
        {
            _logger.LogWarning("Could not send the drone for alert {Number}: {Message}", alert.Number, error.Message);
        }

        return response;
    }

    // One of the five buttons (acknowledge, false alarm, close, escalate, confirm authorized). See AlertRules.
    public async Task<AlertResponse> ChangeStatusAsync(Guid userId, string role, Guid alertId, string action, string? note)
    {
        await CheckCanSeeAlertAsync(userId, role, alertId);

        var user = await _db.Users.AsNoTracking().FirstAsync(u => u.Id == userId);

        await using var transaction = await _db.Database.BeginTransactionAsync();

        var current = await _db.Alerts.Where(a => a.Id == alertId).Select(a => a.Status).FirstAsync();
        if (!AlertRules.IsAllowed(action, current))
        {
            throw new ApiException(409, $"This alert is {current}, so it cannot be changed with '{action}'");
        }

        // Change the status only if it is STILL what we just read. If two people press a button at the same
        // moment, exactly one wins and the other gets a 409.
        var newStatus = AlertRules.NewStatus(action);
        var changed = await _db.Alerts
            .Where(a => a.Id == alertId && a.Status == current)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, newStatus));
        if (changed == 0)
        {
            throw new ApiException(409, "Someone else just changed this alert. Reload it and try again");
        }

        // The history: who did what, and when.
        var history = new AlertAction();
        history.AlertId = alertId;
        history.Action = action;
        history.FromStatus = current;
        history.ToStatus = newStatus;
        history.ByUserId = userId;
        history.ByName = user.FullName;
        history.ByRole = user.Role;
        if (!string.IsNullOrWhiteSpace(note))
        {
            history.Note = note.Trim();
        }
        _db.AlertActions.Add(history);
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();

        var response = await LoadResponseAsync(alertId);
        await PushAsync(response, "AlertUpdated");

        return response;
    }

    public async Task<List<AlertActionResponse>> ListActionsAsync(Guid userId, string role, Guid alertId)
    {
        await CheckCanSeeAlertAsync(userId, role, alertId);

        var actions = await _db.AlertActions
            .Where(a => a.AlertId == alertId)
            .OrderBy(a => a.AtUtc)
            .ToListAsync();

        var responses = new List<AlertActionResponse>();
        foreach (var item in actions)
        {
            responses.Add(CopyToActionResponse(item));
        }

        return responses;
    }

    // Newest first. propertyId and status are optional filters.
    public async Task<AlertListResponse> ListAsync(
        Guid userId, string role, Guid? propertyId, string? status, int page, int pageSize)
    {
        if (page < 1 || page > 1_000_000 || pageSize < 1 || pageSize > 100)
        {
            throw new ApiException(400, "page must be 1 or more and pageSize from 1 to 100");
        }

        if (status != null && !AlertStatus.All.Contains(status))
        {
            throw new ApiException(400, $"status must be one of: {string.Join(", ", AlertStatus.All)}");
        }

        if (propertyId != null && !await _access.CanSeePropertyAsync(userId, role, propertyId.Value))
        {
            throw new ApiException(404, "Property not found");
        }

        // Only alerts of properties this user can see.
        var visible = _access.VisibleProperties(userId, role).Select(p => p.Id);
        var query = _db.Alerts.Where(a => visible.Contains(a.PropertyId));

        if (propertyId != null)
        {
            query = query.Where(a => a.PropertyId == propertyId);
        }
        if (status != null)
        {
            query = query.Where(a => a.Status == status);
        }

        var total = await query.CountAsync();
        var alerts = await query
            .Include(a => a.Property)
            .Include(a => a.Wall).ThenInclude(w => w.Camera)
            .OrderByDescending(a => a.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var items = new List<AlertResponse>();
        foreach (var alert in alerts)
        {
            items.Add(CopyToResponse(alert));
        }

        var result = new AlertListResponse();
        result.Items = items;
        result.Page = page;
        result.PageSize = pageSize;
        result.TotalCount = total;
        return result;
    }

    public async Task<AlertResponse> GetAsync(Guid userId, string role, Guid alertId)
    {
        await CheckCanSeeAlertAsync(userId, role, alertId);

        return await LoadResponseAsync(alertId);
    }

    // The picture taken at the moment of the alarm.
    public async Task<PhotoUpload> GetSnapshotAsync(Guid userId, string role, Guid alertId)
    {
        await CheckCanSeeAlertAsync(userId, role, alertId);

        // Only this one column is read: the picture is big.
        var picture = await _db.Alerts
            .Where(a => a.Id == alertId)
            .Select(a => a.DetectionEvent.AlarmSnapshot)
            .FirstOrDefaultAsync();
        if (picture == null)
        {
            throw new ApiException(404, "This alert has no picture");
        }

        return new PhotoUpload { Bytes = picture, ContentType = "image/jpeg" };
    }

    // ---- helpers ----

    // 404 unless the alert belongs to a property this user can see.
    private async Task CheckCanSeeAlertAsync(Guid userId, string role, Guid alertId)
    {
        var visible = _access.VisibleProperties(userId, role).Select(p => p.Id);
        if (!await _db.Alerts.AnyAsync(a => a.Id == alertId && visible.Contains(a.PropertyId)))
        {
            throw new ApiException(404, "Alert not found");
        }
    }

    // Sends the alert to the apps. The alert is already saved, so a failed push must not fail the request.
    private async Task PushAsync(AlertResponse alert, string eventName)
    {
        try
        {
            await _notifier.NotifyAsync(alert, eventName);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not push alert {Code} over SignalR ({Event})", alert.IncidentCode, eventName);
        }
    }

    private AlertActionResponse CopyToActionResponse(AlertAction action)
    {
        AlertActionResponse response = new AlertActionResponse();
        response.Id = action.Id;
        response.AlertId = action.AlertId;
        response.Action = action.Action;
        response.FromStatus = action.FromStatus;
        response.ToStatus = action.ToStatus;
        response.ByUserId = action.ByUserId;
        response.ByName = action.ByName;
        response.ByRole = action.ByRole;
        response.Note = action.Note;
        response.AtUtc = action.AtUtc;
        return response;
    }

    private async Task<AlertResponse> LoadResponseAsync(Guid alertId)
    {
        var alert = await _db.Alerts
            .Include(a => a.Property)
            .Include(a => a.Wall).ThenInclude(w => w.Camera)
            .FirstAsync(a => a.Id == alertId);

        return CopyToResponse(alert);
    }

    private AlertResponse CopyToResponse(Alert alert)
    {
        RecognizedPersonDto? person = null;
        if (alert.RecognizedPersonId != null)
        {
            person = new RecognizedPersonDto();
            person.Id = alert.RecognizedPersonId.Value;
            person.Name = "";
            person.Category = "";
            person.Score = 0;
            if (alert.RecognizedPersonName != null)
            {
                person.Name = alert.RecognizedPersonName;
            }
            if (alert.RecognizedPersonCategory != null)
            {
                person.Category = alert.RecognizedPersonCategory;
            }
            if (alert.RecognitionScore != null)
            {
                person.Score = alert.RecognitionScore.Value;
            }
        }

        AlertResponse response = new AlertResponse();
        response.Id = alert.Id;
        response.Number = alert.Number;
        response.IncidentCode = "INC-" + alert.Number.ToString("D4");   // for example INC-0007
        response.Status = alert.Status;
        response.PropertyId = alert.PropertyId;
        response.PropertyName = alert.Property.Name;
        response.WallId = alert.WallId;
        response.WallName = alert.Wall.Name;
        response.CameraId = alert.Wall.CameraId;
        response.CameraName = alert.Wall.Camera.Name;
        response.CellId = alert.CellId;
        response.CellLabel = alert.CellLabel;
        response.Probability = alert.Probability;
        response.RecognizedPerson = person;
        response.AutoResponseSkipped = alert.AutoResponseSkipped;
        response.DetectionEventId = alert.DetectionEventId;
        response.CreatedAtUtc = alert.CreatedAtUtc;
        return response;
    }
}
