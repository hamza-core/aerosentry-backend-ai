using System.Collections.Concurrent;

namespace AeroSentry.Api.Services;

// Remembers, in memory, what each laser grid looks like RIGHT NOW: which beams are cut and when its ESP32 last spoke.
// One object for the whole app (singleton). The database only keeps the log of cuts (LaserCuts), not this.
public class LaserLiveStore
{
    public class GridState
    {
        // Cut beams in HARDWARE numbers (see LaserGeometry).
        public List<int> CutX { get; set; } = new List<int>();
        public List<int> CutY { get; set; } = new List<int>();

        // The beams as they were at the previous message (hardware numbers): a beam that is cut now but was not then has
        // JUST been crossed. HasBaselineX / Y is false until the first message after the ESP32 (re)appears: that message
        // only sets the starting state, so beams that are cut at start-up (or unwired) are not counted as crossings.
        // X and Y each have their own flag, because they may come from two different ESP32s.
        public List<int> PreviousCutX { get; set; } = new List<int>();
        public List<int> PreviousCutY { get; set; } = new List<int>();
        public bool HasBaselineX { get; set; }
        public bool HasBaselineY { get; set; }

        // WHERE THE DRONE IS, counted from the beams it crossed (drone coordinates, in CELLS; see DronePositionTracker).
        // null = no crossing counted yet on that axis (still at the start, cell 0).
        public int? DroneX { get; set; }
        public int? DroneY { get; set; }
        public string LastBeam { get; set; } = "";     // the beam crossed last, for example "X1"
        public string LastMove { get; set; } = "";
        public Dictionary<string, DateTime> BeamCrossedAt { get; set; } = new Dictionary<string, DateTime>();

        public DateTime? LastSeenUtc { get; set; }     // the last message from the ESP32
        public bool Simulated { get; set; }            // always false now: the cuts come from the real lasers
        public DateTime ChangedAtUtc { get; set; } = DateTime.UtcNow;

        // What was last sent to the apps, so the same state is not sent again 5 times a second.
        public string LastSentCuts { get; set; } = "";
        public string LastSentDrone { get; set; } = "";
        public bool LastSentOnline { get; set; }
    }

    // gridId -> its state
    private readonly ConcurrentDictionary<Guid, GridState> _grids = new ConcurrentDictionary<Guid, GridState>();

    // The state of one grid; a grid not seen before starts empty.
    public GridState Get(Guid gridId)
    {
        GridState? state;
        if (_grids.TryGetValue(gridId, out state))
        {
            return state;
        }
        return _grids.GetOrAdd(gridId, new GridState());
    }

    public List<Guid> GridIds()
    {
        return _grids.Keys.ToList();
    }
}
