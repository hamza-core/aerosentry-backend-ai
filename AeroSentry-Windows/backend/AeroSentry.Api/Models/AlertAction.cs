namespace AeroSentry.Api.Models;

// One step in the life of an alert: who did what, when. Together they form the alert's history.
public class AlertAction
{
    public Guid Id { get; set; }

    public Guid AlertId { get; set; }
    public Alert Alert { get; set; } = null!;

    // "Acknowledge", "MarkFalseAlarm", "Close" or "Escalate" (see AlertTransitions)
    public string Action { get; set; } = string.Empty;
    public AlertActionType Type { get; set; } = null!;
    public int Sequence { get; set; }

    // Who did it. The name and role are read from the user (a user who has handled alerts cannot be deleted).
    public Guid ByUserId { get; set; }
    public User ByUser { get; set; } = null!;

    public string? Note { get; set; }
    public DateTime AtUtc { get; set; } = DateTime.UtcNow;
}
