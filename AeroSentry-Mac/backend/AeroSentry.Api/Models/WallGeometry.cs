namespace AeroSentry.Api.Models;

public class WallPoint
{
    public Guid WallId { get; set; }
    public bool IsTop { get; set; }
    public int Position { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
}

public class WallCellCorner
{
    public Guid WallCellId { get; set; }
    public int Position { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
}

public class GridSquare
{
    public Guid Id { get; set; }
    public Guid LaserGridId { get; set; }
    public int Row { get; set; }
    public int Col { get; set; }
}

public class LaserCutBeam
{
    public Guid LaserCutId { get; set; }
    public bool IsX { get; set; }
    public int BeamIndex { get; set; }
}
