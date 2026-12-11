using AeroSentry.Api.Data;
using AeroSentry.Api.DTOs;
using AeroSentry.Api.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace AeroSentry.Api.Services;

// Pushes an alert to everyone who may see it, over SignalR.
// eventName: "AlertRaised" (new alert) or "AlertUpdated" (its status changed).
public class AlertNotifier
{
    private readonly AppDbContext _db;
    private readonly IHubContext<AlertsHub> _hub;

    public AlertNotifier(AppDbContext db, IHubContext<AlertsHub> hub)
    {
        _db = db;
        _hub = hub;
    }

    public async Task NotifyAsync(AlertResponse alert, string eventName)
    {
        await SendToPropertyAsync(alert.PropertyId, eventName, alert);
    }

    // Sends any event to everyone who may see this property (also used for "LaserState").
    public async Task SendToPropertyAsync(Guid propertyId, string eventName, object payload)
    {
        // Who may see this property's alerts: its owner, and every ACTIVE guard assigned to it.
        // Worked out now (not when a client connects), so a guard assigned or suspended a minute ago is handled right.
        var owner = await _db.Properties
            .Where(p => p.Id == propertyId && p.OwnerAdmin.IsActive)
            .Select(p => p.OwnerAdminId)
            .ToListAsync();

        var guards = await _db.PropertyGuards
            .Where(pg => pg.PropertyId == propertyId && pg.Guard.IsActive)
            .Select(pg => pg.GuardId)
            .ToListAsync();

        // Put the owner and the guards in one list of text ids, without the same person twice.
        var recipients = new List<string>();
        foreach (var id in owner)
        {
            if (!recipients.Contains(id.ToString()))
            {
                recipients.Add(id.ToString());
            }
        }
        foreach (var id in guards)
        {
            if (!recipients.Contains(id.ToString()))
            {
                recipients.Add(id.ToString());
            }
        }

        if (recipients.Count == 0)
        {
            return;
        }

        await _hub.Clients.Users(recipients).SendAsync(eventName, payload);
    }
}
