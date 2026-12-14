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

    // true (default) = simulated: the backend flies it by itself. false = a REAL drone: it flies through the laser grid and
    // the backend only learns where it is from the beams it cuts (a hand or an object cutting the beams stands in for it).
    public bool IsSimulated { get; set; } = true;
}

// POST /drones/dispatch: the CELL to fly to.
// Cells: the beams cut the grid into cells (4 beams = cells 0 to 4 on each axis); (0,0) is the drone corner's cell.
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

    // Position in cells (drone coordinates): 2.0 = the middle of cell 2. Home is cell (0, 0). Not whole numbers while
    // it flies from one cell to the next.
    public double X { get; set; }
    public double Y { get; set; }

    // The drone's counter: X and Y beams crossed (cut) from home. It is in cell (CountX, CountY).
    public int CountX { get; set; }
    public int CountY { get; set; }

    // The beam it crossed last, for example "X1" (null before the first one).
    public string? LastCrossed { get; set; }

    // The position in metres from the drone corner (the middle of the cell while it hovers).
    public double XMeters { get; set; }
    public double YMeters { get; set; }

    // The cell it flies to (empty when idle). For an intruder it is the intruder's cell: the cell after the beams they cut,
    // which is also where the drone's beam counter ends up when it crosses those same beams.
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
