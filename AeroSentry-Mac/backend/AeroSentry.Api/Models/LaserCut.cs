namespace AeroSentry.Api.Models;

// One moment when laser beams of a grid were cut: the log of where someone crossed the grid.
// Saved each time the set of cut beams changes to something new (not when everything is clear again).
// X and Y are in DRONE coordinates (counted from the grid's OriginCorner). They are empty when only one
// direction is cut (for example an X beam but no Y beam): then we know the column but not the row.
public class LaserCut
{
    public Guid Id { get; set; }

    public Guid LaserGridId { get; set; }
    public LaserGrid LaserGrid { get; set; } = null!;

    public int? X { get; set; }
    public int? Y { get; set; }

    // Every cut beam, in drone coordinates, as text: "1,2" (or "" for none).
    public string CutX { get; set; } = string.Empty;
    public string CutY { get; set; } = string.Empty;

    // True when this came from the "simulate" button, not from the real lasers.
    public bool Simulated { get; set; }

    public DateTime AtUtc { get; set; } = DateTime.UtcNow;
}
