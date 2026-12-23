namespace AeroSentry.Api.Models;

// One flight of a drone: from take-off to landing at home again.
public class FlightLog
{
    public Guid Id { get; set; }

    public Guid DroneId { get; set; }
    public Drone Drone { get; set; } = null!;

    // Why it flew: "Alert" (a camera alert at a wall section), "Manual" (a person sent it) or "Laser" (old rows).
    public string Trigger { get; set; } = string.Empty;
    public List<FlightAlert> Alerts { get; set; } = new();

    // The first target square (drone coordinates), and how many times it followed the person to a new square.
    public int TargetX { get; set; }
    public int TargetY { get; set; }
    public int FollowedMoves { get; set; }

    public DateTime StartedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ArrivedAtUtc { get; set; }
    public DateTime? EndedAtUtc { get; set; }

    // How it ended: "Completed", "Recalled", or "Interrupted" when a later dispatch supersedes a lost live session.
    public string? Result { get; set; }
}

public static class DroneTriggers
{
    public const string Laser = "Laser";      // old rows: the drone was sent when the lasers saw a person (no longer used)
    public const string Manual = "Manual";    // a person sent it
    public const string Alert = "Alert";      // an alert at a wall section: the drone was sent to its mapped laser cell
}
