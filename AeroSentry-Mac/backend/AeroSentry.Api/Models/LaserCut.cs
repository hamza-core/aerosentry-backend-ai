namespace AeroSentry.Api.Models;

// The log of the drone crossing laser beams: one row per new crossing.
// X and Y are the CELL the drone is in after it (DRONE coordinates, from the grid's OriginCorner); empty when no beam
// of that axis has been crossed yet.
public class LaserCut
{
    public Guid Id { get; set; }

    public Guid LaserGridId { get; set; }
    public LaserGrid LaserGrid { get; set; } = null!;

    public int? X { get; set; }
    public int? Y { get; set; }

    public List<LaserCutBeam> Beams { get; set; } = new();

    // Historical cuts can be simulated. New cuts received from the hardware use false.
    public bool Simulated { get; set; }

    public DateTime AtUtc { get; set; } = DateTime.UtcNow;
}
