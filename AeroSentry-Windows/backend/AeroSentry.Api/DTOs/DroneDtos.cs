using System.ComponentModel.DataAnnotations;

namespace AeroSentry.Api.DTOs;

// ---- what an admin sends ----

// POST /drones/create
public class DroneRequest
{
    [Required, StringLength(100)]
    public string Name { get; set; } = string.Empty;

    // The laser grid the drone flies over.
    [Required]
    public Guid LaserGridId { get; set; }
}

// POST /drones/dispatch. Both empty = fly to where the lasers see a person right now.
// Drone coordinates: (0,0) is the grid's drone corner.
public class DroneDispatchRequest
{
    public int? X { get; set; }
    public int? Y { get; set; }
}

// ---- what the apps receive ----

public class DroneResponse
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public Guid LaserGridId { get; set; }
    public string LaserGridName { get; set; } = string.Empty;
    public bool IsSimulated { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DroneStatusResponse Status { get; set; } = new DroneStatusResponse();
}

// Where a drone is and what it does. Sent by GET /drones/get-status and pushed as the SignalR event
// "DroneStatusChanged" (about 5 times a second while it flies).
public class DroneStatusResponse
{
    public Guid DroneId { get; set; }
    public Guid PropertyId { get; set; }
    public Guid LaserGridId { get; set; }
    public string Name { get; set; } = string.Empty;

    // "Idle" (parked at home), "Navigating" (flying to the target), "Arrived" (hovering over the target),
    // "Returning" (flying home).
    public string Status { get; set; } = string.Empty;

    // Position in squares (drone coordinates): 2.0 = over square 2. Home (the drone corner) is -0.5, -0.5,
    // half a square outside square (0,0). Not whole numbers while flying.
    public double X { get; set; }
    public double Y { get; set; }

    // The same position in metres from the drone corner.
    public double XMeters { get; set; }
    public double YMeters { get; set; }

    // The square it flies to (empty when idle).
    public int? TargetX { get; set; }
    public int? TargetY { get; set; }

    public Guid? FlightId { get; set; }
    public bool Simulated { get; set; }
    public DateTime AtUtc { get; set; }
}

public class FlightLogResponse
{
    public Guid Id { get; set; }
    public Guid DroneId { get; set; }
    public string Trigger { get; set; } = string.Empty;
    public int TargetX { get; set; }
    public int TargetY { get; set; }
    public int FollowedMoves { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public DateTime? ArrivedAtUtc { get; set; }
    public DateTime? EndedAtUtc { get; set; }
    public string? Result { get; set; }
    public bool Simulated { get; set; }
}
