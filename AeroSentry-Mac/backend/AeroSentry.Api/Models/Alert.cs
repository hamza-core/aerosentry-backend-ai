namespace AeroSentry.Api.Models;

// One incident shown to the owner and the guards. Created automatically for every alarm
// the detection bridge stores (one DetectionEvent -> one Alert).
public class Alert
{
    public Guid Id { get; set; }

    // Human-friendly incident number (INC-0042). The database counts it up by itself (IDENTITY column).
    public int Number { get; set; }

    public Guid DetectionEventId { get; set; }
    public DetectionEvent DetectionEvent { get; set; } = null!;

    // WHERE it happened (property, wall, cell) and how sure the model was are NOT repeated here: they are read through
    // DetectionEvent (-> Wall -> Property).

    // Set when the person at the wall was recognised as an AUTHORIZED enrolled person (resident, visitor, guard, other).
    // Display details come from the enrollment. The score is recorded for this alert.
    public Guid? RecognizedPersonId { get; set; }
    public AuthorizedPerson? RecognizedPerson { get; set; }
    public double? RecognitionScore { get; set; }

    // True when the automatic response (the drone, Feature 8/10) must NOT be sent for this alert, because every person
    // at the wall was recognised as an authorized person. The alert itself is never suppressed: a guard still sees it
    // and confirms it (see AlertTransitions.ConfirmAuthorized). Whatever sends drones must check this flag.
    public bool AutoResponseSkipped { get; set; }

    public List<AlertAction> Actions { get; set; } = new();

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

// Kept as text in the database so rows are readable.
public static class AlertStatus
{
    public const string New = "New";
    public const string Acknowledged = "Acknowledged";
    public const string FalseAlarm = "FalseAlarm";
    public const string Closed = "Closed";
    public const string Escalated = "Escalated";
    // A guard or admin looked at it and confirmed the person is authorized.
    public const string ConfirmedAuthorized = "ConfirmedAuthorized";

    public static readonly string[] All = { New, Acknowledged, FalseAlarm, Closed, Escalated, ConfirmedAuthorized };
}
