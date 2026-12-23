namespace AeroSentry.Api.Models;

// One wall as seen by one camera. The admin draws the wall annotation (top line and bottom line)
// on the camera frame; the ML model needs it to run.
public class Wall
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public Guid CameraId { get; set; }
    public Camera Camera { get; set; } = null!;

    // ---- wall annotation (normalised 0-1 coordinates, same shape the ML service expects) ----
    public int FrameWidth { get; set; }
    public int FrameHeight { get; set; }
    public List<WallPoint> Points { get; set; } = new();

    public double[][] GetLine(bool isTop) => Points.Where(p => p.IsTop == isTop)
        .OrderBy(p => p.Position).Select(p => new[] { p.X, p.Y }).ToArray();

    // ---- laser grid mapping (optional until the admin reaches that step) ----
    public Guid? LaserGridId { get; set; }
    public LaserGrid? LaserGrid { get; set; }
    public int? CameraGridRow { get; set; }
    public int? CameraGridCol { get; set; }

    // ---- is this wall being watched? Saved in the database so it survives a backend restart ----
    public bool DetectionEnabled { get; set; }
    public double? DetectionThreshold { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public List<WallCell> Cells { get; set; } = new List<WallCell>();
}
