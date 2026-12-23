namespace AeroSentry.Api.Models;

// One marked area of a wall ("A1", "A2", ...). The intruder's foot point is tested against
// the 4 corners to decide which cell the person is in.
public class WallCell
{
    public Guid Id { get; set; }

    public Guid WallId { get; set; }
    public Wall Wall { get; set; } = null!;

    public string Label { get; set; } = string.Empty;

    // Order along the wall. Start/end metres are worked out from this order and the lengths.
    public int Position { get; set; }

    // Real length of this cell along the wall, measured on site.
    public double LengthMeters { get; set; }

    public List<WallCellCorner> Corners { get; set; } = new();

    public double[][] GetCorners() => Corners.OrderBy(c => c.Position)
        .Select(c => new[] { c.X, c.Y }).ToArray();

    // The laser route of this cell (empty until the admin links it).
    public List<WallCellSquare> Squares { get; set; } = new List<WallCellSquare>();
}
