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
    public async Task<AlertResponse> CreateForDetectionAsync(DetectionEvent detection, RecognizedPersonDto? recognized = null, bool autoResponseSkipped = false)
    {
        var alert = new Alert();
        alert.DetectionEvent = detection;   // links by navigation: both rows are saved together below
        alert.AutoResponseSkipped = autoResponseSkipped;

        // Only when the face service recognised an authorized person.
        if (recognized != null)
        {
            alert.RecognizedPersonId = recognized.Id;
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
            await _drones.DispatchForAlertAsync(alert.Id, detection, alert.AutoResponseSkipped);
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

        var current = await _db.Alerts.Where(a => a.Id == alertId)
            .Select(a => a.Actions.OrderByDescending(h => h.Sequence).Select(h => h.Type.ToStatus).FirstOrDefault()
                ?? AlertStatus.New).FirstAsync();
        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"EXEC dbo.RecordAlertAction {alertId}, {userId}, {action}, {current}, {note?.Trim()}");

        var response = await LoadResponseAsync(alertId);
        await PushAsync(response, "AlertUpdated");

        return response;
    }

    public async Task<List<AlertActionResponse>> ListActionsAsync(Guid userId, string role, Guid alertId)
    {
        await CheckCanSeeAlertAsync(userId, role, alertId);

        var actions = await _db.AlertActions
            .Where(a => a.AlertId == alertId)
            .OrderBy(a => a.Sequence)
            .Select(a => new AlertActionResponse
            {
                Id = a.Id,
                AlertId = a.AlertId,
                Action = a.Action,
                ToStatus = a.Type.ToStatus,
                ByUserId = a.ByUserId,
                ByName = a.ByUser.FullName,
                ByRole = a.ByUser.Role,
                Note = a.Note,
                AtUtc = a.AtUtc
            })
            .ToListAsync();
        var previousStatus = AlertStatus.New;
        foreach (var item in actions)
        {
            item.FromStatus = previousStatus;
            previousStatus = item.ToStatus;
        }
        return actions;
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
        var query = _db.Alerts.Where(a => visible.Contains(a.DetectionEvent.Wall.Camera.PropertyId));

        if (propertyId != null)
        {
            query = query.Where(a => a.DetectionEvent.Wall.Camera.PropertyId == propertyId);
        }
        if (status != null)
        {
            query = query.Where(a => (a.Actions.OrderByDescending(h => h.Sequence).Select(h => h.Type.ToStatus).FirstOrDefault() ?? AlertStatus.New) == status);
        }

        var total = await query.CountAsync();
        var page0 = query
            .OrderByDescending(a => a.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize);
        var rows = await ReadRows(page0).ToListAsync();

        var items = new List<AlertResponse>();
        foreach (var row in rows)
        {
            items.Add(CopyToResponse(row));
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
        if (!await _db.Alerts.AnyAsync(a => a.Id == alertId && visible.Contains(a.DetectionEvent.Wall.Camera.PropertyId)))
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

    private async Task<AlertResponse> LoadResponseAsync(Guid alertId)
    {
        var row = await ReadRows(_db.Alerts.Where(a => a.Id == alertId)).FirstAsync();

        return CopyToResponse(row);
    }

    // The join from an alert to where it happened: alert -> detection event -> wall -> property and camera.
    // Only the columns we need are read (not the event's picture, which is big).
    private IQueryable<AlertRow> ReadRows(IQueryable<Alert> alerts)
    {
        return alerts.Select(a => new AlertRow
        {
            Alert = a,
            Status = a.Actions.OrderByDescending(h => h.Sequence).Select(h => h.Type.ToStatus).FirstOrDefault() ?? AlertStatus.New,
            PropertyId = a.DetectionEvent.Wall.Camera.PropertyId,
            PropertyName = a.DetectionEvent.Wall.Camera.Property.Name,
            WallId = a.DetectionEvent.WallId,
            WallName = a.DetectionEvent.Wall.Name,
            CameraId = a.DetectionEvent.Wall.CameraId,
            CameraName = a.DetectionEvent.Wall.Camera.Name,
            CellId = a.DetectionEvent.CellId,
            CellLabel = a.DetectionEvent.CellLabel,
            Probability = a.DetectionEvent.Probability,
            RecognizedPerson = a.RecognizedPerson == null ? null : new RecognizedPersonDto
            {
                Id = a.RecognizedPerson.Id,
                Name = a.RecognizedPerson.Name,
                Category = a.RecognizedPerson.Category,
                Score = a.RecognitionScore ?? 0
            }
        });
    }

    private AlertResponse CopyToResponse(AlertRow row)
    {
        var alert = row.Alert;
        AlertResponse response = new AlertResponse();
        response.Id = alert.Id;
        response.Number = alert.Number;
        response.IncidentCode = "INC-" + alert.Number.ToString("D4");   // for example INC-0007
        response.Status = row.Status;
        response.PropertyId = row.PropertyId;
        response.PropertyName = row.PropertyName;
        response.WallId = row.WallId;
        response.WallName = row.WallName;
        response.CameraId = row.CameraId;
        response.CameraName = row.CameraName;
        response.CellId = row.CellId;
        response.CellLabel = row.CellLabel;
        response.Probability = row.Probability;
        response.RecognizedPerson = row.RecognizedPerson;
        response.AutoResponseSkipped = alert.AutoResponseSkipped;
        response.DetectionEventId = alert.DetectionEventId;
        response.CreatedAtUtc = alert.CreatedAtUtc;
        return response;
    }
}

// One alert together with what is read from the tables it is joined to.
public class AlertRow
{
    public Alert Alert { get; set; } = null!;
    public string Status { get; set; } = AlertStatus.New;
    public Guid PropertyId { get; set; }
    public string PropertyName { get; set; } = string.Empty;
    public Guid WallId { get; set; }
    public string WallName { get; set; } = string.Empty;
    public Guid CameraId { get; set; }
    public string CameraName { get; set; } = string.Empty;
    public Guid? CellId { get; set; }
    public string? CellLabel { get; set; }
    public double Probability { get; set; }
    public RecognizedPersonDto? RecognizedPerson { get; set; }
}
