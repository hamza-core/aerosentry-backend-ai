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

    // WHERE THE DRONE IS according to the lasers, in cells counted from the drone's corner (cell 0 = home, before the
    // first beam). The backend counts the beams the drone crosses like the drone does: crossing a beam moves it one cell
    // forward, the same beam again moves it one cell back. null = no beam of that axis crossed yet (still cell 0).
    public int? DroneX { get; set; }
    public int? DroneY { get; set; }
    public double? DroneXMeters { get; set; }   // the middle of that cell, from the drone's corner
    public double? DroneYMeters { get; set; }
    public string LastMove { get; set; } = string.Empty;   // for example "x0 crossed back: now in column 0"

    public bool Simulated { get; set; }
    public DateTime AtUtc { get; set; }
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
