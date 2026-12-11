namespace AeroSentry.Api.DTOs;

// ---- what the apps receive ----

// The live state of one laser grid. Sent by GET /laser-grids/live, and pushed as the SignalR event "LaserState"
// every time a beam is cut or comes back (and when the ESP32 goes online / offline).
// All numbers are DRONE coordinates: counted from the grid's OriginCorner, which is (0,0).
public class LaserStateResponse
{
    public Guid GridId { get; set; }
    public Guid PropertyId { get; set; }
    public string GridName { get; set; } = string.Empty;
    public int Columns { get; set; }                     // how many X beams (x = 0 .. Columns-1)
    public int Rows { get; set; }                        // how many Y beams (y = 0 .. Rows-1)
    public double SquareSizeMeters { get; set; }         // the distance between two beams
    public string OriginCorner { get; set; } = string.Empty;
    public string? DeviceId { get; set; }

    // Online = the ESP32 sent something in the last few seconds.
    public bool Online { get; set; }
    public DateTime? LastSeenUtc { get; set; }

    public List<int> CutX { get; set; } = new List<int>();   // the cut X beams (columns)
    public List<int> CutY { get; set; } = new List<int>();   // the cut Y beams (rows)

    // Where someone is: for every cut X beam x and cut Y beam y, CELL (x, y) (the cell whose far edges, seen from the
    // drone's corner, are those beams). Empty when only one direction is cut.
    public List<LaserPoint> Points { get; set; } = new List<LaserPoint>();

    public bool Simulated { get; set; }
    public DateTime AtUtc { get; set; }
}

// One position on the grid: a cell, and the metres from the drone's starting corner to the middle of that cell.
public class LaserPoint
{
    public int X { get; set; }
    public int Y { get; set; }
    public double XMeters { get; set; }
    public double YMeters { get; set; }
}

// One line of the cut log (GET /laser-grids/cuts).
public class LaserCutResponse
{
    public Guid Id { get; set; }
    public Guid GridId { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }
    public double? XMeters { get; set; }
    public double? YMeters { get; set; }
    public List<int> CutX { get; set; } = new List<int>();
    public List<int> CutY { get; set; } = new List<int>();
    public bool Simulated { get; set; }
    public DateTime AtUtc { get; set; }
}

// ---- what an admin sends ----

// POST /laser-grids/simulate: pretend these beams are cut, without the real lasers (for testing and the demo).
// In DRONE coordinates, like everything the apps see. Two empty lists = all beams clear.
public class LaserSimulateRequest
{
    public List<int> CutX { get; set; } = new List<int>();
    public List<int> CutY { get; set; } = new List<int>();
}
