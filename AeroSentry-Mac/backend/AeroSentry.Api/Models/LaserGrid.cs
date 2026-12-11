namespace AeroSentry.Api.Models;

// An installed laser grid: Rows x Columns squares, each SquareSizeMeters wide.
// The size is chosen by the admin, it is not fixed.
//
// With real lasers: one laser beam runs through the middle of every column (the "X beams") and every row
// (the "Y beams"). So a 4 x 4 grid has 4 X beams and 4 Y beams, and SquareSizeMeters is the distance between two beams.
// When X beam 1 and Y beam 2 are cut, someone stands in square (column 1, row 2).
public class LaserGrid
{
    public Guid Id { get; set; }

    public Guid PropertyId { get; set; }
    public Property Property { get; set; } = null!;

    public string Name { get; set; } = string.Empty;
    public int Rows { get; set; }
    public int Columns { get; set; }
    public double SquareSizeMeters { get; set; }

    // The name the ESP32 sends with every message (DEVICE_ID in its code), for example "grid-1".
    // Empty = this grid has no real lasers. Unique: one ESP32 belongs to one grid.
    public string? DeviceId { get; set; }

    // The corner the drone starts from. That corner is coordinate (0,0).
    // One of: TopLeft, TopRight, BottomLeft, BottomRight (seen from above, lasers on the top and left edges).
    public string OriginCorner { get; set; } = LaserCorners.TopLeft;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public static class LaserCorners
{
    public const string TopLeft = "TopLeft";
    public const string TopRight = "TopRight";
    public const string BottomLeft = "BottomLeft";
    public const string BottomRight = "BottomRight";

    public static readonly string[] All = { TopLeft, TopRight, BottomLeft, BottomRight };
}
