using System.Collections.Concurrent;

namespace AeroSentry.Api.Services;

// Remembers, in memory, where each drone is RIGHT NOW and what it is doing. One object for the whole app (singleton).
// The database keeps the drones and their flight logs, not this. After a restart every drone is parked at home again.
public class DroneLiveStore
{
    public class DroneState
    {
        // Copied from the database when the state is made, so the simulator does not read the database 5 times a second.
        public Guid DroneId { get; set; }
        public Guid PropertyId { get; set; }
        public Guid LaserGridId { get; set; }
        public string Name { get; set; } = string.Empty;
        public double SquareSizeMeters { get; set; }
        public bool IsSimulated { get; set; } = true;

        public string Status { get; set; } = DroneStatuses.Idle;

        // Position in CELLS, drone coordinates. The beams cut the grid into cells: 4 beams = cells 0 to 4 on each axis.
        // A whole number = the middle of that cell. Home = cell (0, 0), the drone corner's cell.
        public double X { get; set; } = DroneStatuses.Home;
        public double Y { get; set; } = DroneStatuses.Home;

        // The drone's counter: how many X and Y beams it has crossed (cut) from home. Going out adds 1 per beam, coming
        // back takes 1 off. This counter IS the drone's position: it is in cell (CountX, CountY).
        public int CountX { get; set; }
        public int CountY { get; set; }

        // The beam it crossed last, for example "X1" (shown in the apps), and when.
        public string? LastCrossed { get; set; }

        public int? TargetX { get; set; }
        public int? TargetY { get; set; }
        public Guid? FlightId { get; set; }
        public SemaphoreSlim DispatchGate { get; } = new(1, 1);

        // When it last got a target (hovering ends some seconds after this), and whether a person called it back.
        public DateTime LastTargetAtUtc { get; set; } = DateTime.UtcNow;
        public bool Recalled { get; set; }

        // The squares still to visit after the current target, in order (a wall section's laser route). Parallel lists.
        public List<int> RouteX { get; set; } = new List<int>();
        public List<int> RouteY { get; set; } = new List<int>();

        // Not used by laser-tracked drones (their hover is up to the real drone).
        public bool PersonSeen { get; set; }
        public DateTime ChangedAtUtc { get; set; } = DateTime.UtcNow;
    }

    // droneId -> its state
    private readonly ConcurrentDictionary<Guid, DroneState> _drones = new ConcurrentDictionary<Guid, DroneState>();

    // The state of a drone, or null when it has none yet (then it is parked at home).
    public DroneState? Find(Guid droneId)
    {
        DroneState? state;
        if (_drones.TryGetValue(droneId, out state))
        {
            return state;
        }
        return null;
    }

    public DroneState Add(DroneState state)
    {
        return _drones.GetOrAdd(state.DroneId, state);
    }

    public void Remove(Guid droneId)
    {
        _drones.TryRemove(droneId, out _);
    }

    public List<DroneState> All()
    {
        return _drones.Values.ToList();
    }
}

public static class DroneStatuses
{
    public const string Idle = "Idle";
    public const string Navigating = "Navigating";
    public const string Arrived = "Arrived";
    public const string Returning = "Returning";

    // Home is cell (0, 0): the drone corner's cell, before any beam.
    public const double Home = 0;
}
