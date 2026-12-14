namespace AeroSentry.Api.Models;

// One flight of a drone: from take-off to landing at home again.
public class FlightLog
{
    public Guid Id { get; set; }

    public Guid DroneId { get; set; }
    public Drone Drone { get; set; } = null!;

    // Why it flew: "Laser" (the lasers saw a person and the drone was sent by itself) or "Manual" (a person sent it).
    public string Trigger { get; set; } = string.Empty;

    // The first target square (drone coordinates), and how many times it followed the person to a new square.
    public int TargetX { get; set; }
    public int TargetY { get; set; }
    public int FollowedMoves { get; set; }

    public DateTime StartedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ArrivedAtUtc { get; set; }
    public DateTime? EndedAtUtc { get; set; }

    // How it ended: "Completed" (came home by itself) or "Recalled" (a person called it back). Empty while flying.
    public string? Result { get; set; }

    public bool Simulated { get; set; }
}

public static class DroneTriggers
{
    public const string Laser = "Laser";      // old rows: the drone was sent when the lasers saw a person (no longer used)
    public const string Manual = "Manual";    // a person sent it
    public const string Alert = "Alert";      // an alert at a wall section: the drone was sent to its mapped laser cell
}
