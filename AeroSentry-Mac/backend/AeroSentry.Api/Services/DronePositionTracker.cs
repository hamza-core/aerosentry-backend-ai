namespace AeroSentry.Api.Services;

// Works out WHERE THE DRONE IS from the laser beams it crosses. The drone has no GPS: flying through the laser grid, it
// cuts a beam each time it crosses one, and the lasers tell the backend. Counting those crossings gives its cell, exactly
// like the drone's own beam counter does.
//
// The beams cut the ground into cells counted from the drone's corner: cell 0 lies before the first beam (the drone's
// home). Beam k lies between cell k and cell k + 1. Every time a beam goes from "clear" to "cut" the drone crossed it, and
// the side it was on tells which way:
//   - in cell k or before (on the near side of the beam)   -> it crossed forward and is now in cell k + 1
//   - in cell k + 1 or beyond (on the far side)            -> it crossed back and is now in cell k
// So the same beam again means the drone is moving backward, and a beam it was not seen to reach (a missed crossing)
// simply puts it on the right side of that beam.
// X and Y are counted separately. null = no crossing counted yet on that axis (the drone is still at the start, cell 0).
// A beam that is cut again within Laser:CrossingDebounceMs is the same crossing (a flicker), not a new one.
//
// All numbers here are DRONE coordinates. The caller locks the grid state before calling.
public class DronePositionTracker
{
    private readonly IConfiguration _config;

    public DronePositionTracker(IConfiguration config)
    {
        _config = config;
    }

    private double DebounceMs
    {
        get { return _config.GetValue<double>("Laser:CrossingDebounceMs", 400); }
    }

    // beamsX / beamsY: the beams that were JUST cut (drone numbers). True when at least one crossing was counted.
    public bool RegisterCrossings(LaserLiveStore.GridState state, int columns, int rows, List<int> beamsX, List<int> beamsY, DateTime now)
    {
        var crossed = false;
        if (CrossAxis(state, "X", beamsX, columns, now))
        {
            crossed = true;
        }
        if (CrossAxis(state, "Y", beamsY, rows, now))
        {
            crossed = true;
        }
        return crossed;
    }

    // One axis. lastCell = the number of beams on this axis (the farthest cell).
    private bool CrossAxis(LaserLiveStore.GridState state, string axis, List<int> beams, int lastCell, DateTime now)
    {
        // Several beams of one axis cut in the same message (a fast drone): count them in the order they were crossed.
        // Going forward that is from the lowest beam up; when the drone is already beyond all of them, it is going
        // back, so from the highest beam down.
        var ordered = new List<int>(beams);
        ordered.Sort();
        int? where = state.DroneX;
        if (axis == "Y")
        {
            where = state.DroneY;
        }
        if (ordered.Count > 1 && where != null && where.Value > ordered[ordered.Count - 1])
        {
            ordered.Reverse();
        }

        var crossed = false;
        foreach (var beam in ordered)
        {
            var key = axis + beam;
            DateTime lastAt;
            if (state.BeamCrossedAt.TryGetValue(key, out lastAt) && (now - lastAt).TotalMilliseconds < DebounceMs)
            {
                continue;        // a flicker of the same crossing
            }
            state.BeamCrossedAt[key] = now;

            int? position = state.DroneX;
            if (axis == "Y")
            {
                position = state.DroneY;
            }
            var current = 0;
            if (position != null)
            {
                current = position.Value;
            }

            int next;
            string how;
            if (current <= beam)
            {
                next = beam + 1;
                how = "forward";
                if (current < beam)
                {
                    how = "forward, jumping over beams it missed";
                }
            }
            else
            {
                next = beam;
                how = "back";
                if (current > beam + 1)
                {
                    how = "back, jumping over beams it missed";
                }
            }
            if (next > lastCell)
            {
                next = lastCell;
            }

            if (axis == "X")
            {
                state.DroneX = next;
            }
            else
            {
                state.DroneY = next;
            }
            var place = "row ";
            if (axis == "X")
            {
                place = "column ";
            }
            state.LastBeam = axis + beam;
            state.LastMove = axis.ToLower() + beam + " crossed " + how + ": now in " + place + next;
            crossed = true;
        }
        return crossed;
    }
}
