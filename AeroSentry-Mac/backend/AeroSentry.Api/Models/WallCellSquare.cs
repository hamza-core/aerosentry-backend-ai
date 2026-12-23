namespace AeroSentry.Api.Models;

// One laser-grid square in the route of a wall cell. Order is the visiting order of the drone
// (Order 0 is its first target). A square can belong to only one cell: the database enforces it.
public class WallCellSquare
{
    public Guid WallCellId { get; set; }
    public WallCell WallCell { get; set; } = null!;

    public Guid GridSquareId { get; set; }
    public GridSquare GridSquare { get; set; } = null!;

    public int Order { get; set; }
}
