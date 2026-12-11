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

        public DateTime? LastSeenUtc { get; set; }     // the last message from the ESP32
        public bool Simulated { get; set; }            // the cuts came from the "simulate" button
        public DateTime ChangedAtUtc { get; set; } = DateTime.UtcNow;

        // What was last sent to the apps, so the same state is not sent again 5 times a second.
        public string LastSentCuts { get; set; } = "";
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
