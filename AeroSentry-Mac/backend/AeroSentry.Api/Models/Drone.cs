namespace AeroSentry.Api.Models;

// A registered drone. It belongs to one property and flies over one laser grid: it waits at the grid's drone corner
// (OriginCorner, coordinate (0,0)) and flies to where the lasers see a person.
// For now every drone is SIMULATED: the backend moves it itself (DroneSimulator). When the Raspberry Pi is ready,
// a real drone gets IsSimulated = false and its position comes from the Pi instead.
public class Drone
{
    public Guid Id { get; set; }

    public Guid PropertyId { get; set; }
    public Property Property { get; set; } = null!;

    public string Name { get; set; } = string.Empty;

    // The laser grid it flies over.
    public Guid LaserGridId { get; set; }
    public LaserGrid LaserGrid { get; set; } = null!;

    public bool IsSimulated { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
