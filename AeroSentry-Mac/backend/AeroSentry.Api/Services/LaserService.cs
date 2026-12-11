using AeroSentry.Api.Data;
using AeroSentry.Api.DTOs;
using AeroSentry.Api.Helpers;
using AeroSentry.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace AeroSentry.Api.Services;

// The live laser grid: takes the beam states the ESP32 reports, works out the position, saves the log
// and pushes "LaserState" to the apps over SignalR.
//
// Flow:  ESP32 --UDP--> LaserListener --> LaserService.HandleDeviceReportAsync --> LaserLiveStore (memory)
//                                                                              --> LaserCuts table (log)
//                                                                              --> AlertNotifier --> apps
//
// Two ways of counting beams:
//   HARDWARE numbers, how the ESP32 counts (seen from above, lasers on the TOP and LEFT edges):
//     X beams X1..X4 from LEFT to right = index 0..3,  Y beams Y1..Y4 from TOP to bottom = index 0..3.
//   DRONE coordinates, what the apps see: counted from the grid's OriginCorner, which is (0,0).
//   Example, 4 x 4 grid, drone starts BottomRight: hardware X index 0 is drone x = 3.
public class LaserService
{
    public const string LiveEvent = "LaserState";

    private readonly AppDbContext _db;
    private readonly AccessService _access;
    private readonly LaserLiveStore _store;
    private readonly AlertNotifier _notifier;
    private readonly IConfiguration _config;
    private readonly DroneService _drones;

    public LaserService(AppDbContext db, AccessService access, LaserLiveStore store, AlertNotifier notifier, IConfiguration config,
        DroneService drones)
    {
        _db = db;
        _access = access;
        _store = store;
        _notifier = notifier;
        _config = config;
        _drones = drones;
    }

    // ---- from the ESP32 ----

    // One message from an ESP32. xBits / yBits: one character per beam, '1' = fine, '0' = cut, "-" = this board
    // does not read that direction (when the X and Y beams are read by two ESP32s with the same DEVICE_ID).
    // Returns false when no grid uses this device id.
    public async Task<bool> HandleDeviceReportAsync(string deviceId, string xBits, string yBits)
    {
        var grid = await _db.LaserGrids.AsNoTracking().FirstOrDefaultAsync(g => g.DeviceId == deviceId);
        if (grid == null)
        {
            return false;
        }

        var state = _store.Get(grid.Id);
        lock (state)
        {
            state.LastSeenUtc = DateTime.UtcNow;
            if (xBits != "-")
            {
                state.CutX = CutBeams(xBits, grid.Columns);
            }
            if (yBits != "-")
            {
                state.CutY = CutBeams(yBits, grid.Rows);
            }
            state.Simulated = false;
        }

        await PublishIfChangedAsync(grid, state);
        return true;
    }

    // Called every second by LaserListener: tells the apps when an ESP32 stopped talking (or started again).
    public async Task CheckOnlineAsync()
    {
        foreach (var gridId in _store.GridIds())
        {
            var state = _store.Get(gridId);
            if (IsOnline(state) == state.LastSentOnline)
            {
                continue;
            }

            var grid = await _db.LaserGrids.AsNoTracking().FirstOrDefaultAsync(g => g.Id == gridId);
            if (grid != null)
            {
                await PublishIfChangedAsync(grid, state);
            }
        }
    }

    // ---- from the apps ----

    // GET /laser-grids/live: the grid as it is now.
    public async Task<LaserStateResponse> GetLiveAsync(Guid userId, string role, Guid propertyId, Guid gridId)
    {
        await CheckCanSeeAsync(userId, role, propertyId);
        var grid = await FindGridAsync(propertyId, gridId);

        var state = _store.Get(grid.Id);
        lock (state)
        {
            return CopyToResponse(grid, state);
        }
    }

    // GET /laser-grids/cuts: the newest cuts first.
    public async Task<List<LaserCutResponse>> ListCutsAsync(Guid userId, string role, Guid propertyId, Guid gridId, int take)
    {
        await CheckCanSeeAsync(userId, role, propertyId);
        var grid = await FindGridAsync(propertyId, gridId);
        take = Math.Clamp(take, 1, 200);

        var cuts = await _db.LaserCuts
            .Where(c => c.LaserGridId == gridId)
            .OrderByDescending(c => c.AtUtc)
            .Take(take)
            .ToListAsync();

        var responses = new List<LaserCutResponse>();
        foreach (var cut in cuts)
        {
            responses.Add(CopyToResponse(grid, cut));
        }
        return responses;
    }

    // POST /laser-grids/simulate (admin): pretend beams are cut, in drone coordinates. Goes through the same
    // path as the real lasers, so the apps see it exactly like a real cut (with "simulated": true).
    public async Task<LaserStateResponse> SimulateAsync(Guid adminId, Guid propertyId, Guid gridId, LaserSimulateRequest request)
    {
        if (!await _access.OwnsPropertyAsync(adminId, propertyId))
        {
            throw new ApiException(404, "Property not found");
        }
        var grid = await FindGridAsync(propertyId, gridId);

        // drone coordinates -> hardware numbers (the same flip works both ways)
        var hardwareX = new List<int>();
        foreach (var x in request.CutX)
        {
            if (x < 0 || x >= grid.Columns)
            {
                throw new ApiException(400, "x must be from 0 to " + (grid.Columns - 1));
            }
            var index = ToDroneX(grid, x);
            if (!hardwareX.Contains(index))
            {
                hardwareX.Add(index);
            }
        }

        var hardwareY = new List<int>();
        foreach (var y in request.CutY)
        {
            if (y < 0 || y >= grid.Rows)
            {
                throw new ApiException(400, "y must be from 0 to " + (grid.Rows - 1));
            }
            var index = ToDroneY(grid, y);
            if (!hardwareY.Contains(index))
            {
                hardwareY.Add(index);
            }
        }
        hardwareX.Sort();
        hardwareY.Sort();

        var state = _store.Get(grid.Id);
        lock (state)
        {
            state.CutX = hardwareX;
            state.CutY = hardwareY;
            state.Simulated = true;
        }

        return await PublishIfChangedAsync(grid, state);
    }

    // ---- sending the state ----

    // Sends the state to the apps (and saves a log line) only when something changed.
    private async Task<LaserStateResponse> PublishIfChangedAsync(LaserGrid grid, LaserLiveStore.GridState state)
    {
        LaserStateResponse response;
        bool cutsChanged;
        bool onlineChanged;
        lock (state)
        {
            var cuts = string.Join(",", state.CutX) + "|" + string.Join(",", state.CutY);
            var online = IsOnline(state);
            cutsChanged = cuts != state.LastSentCuts;
            onlineChanged = online != state.LastSentOnline;
            if (cutsChanged)
            {
                state.ChangedAtUtc = DateTime.UtcNow;
            }
            state.LastSentCuts = cuts;
            state.LastSentOnline = online;
            response = CopyToResponse(grid, state);
        }

        if (!cutsChanged && !onlineChanged)
        {
            return response;
        }

        // The log: only a new cut, not "everything clear again".
        if (cutsChanged && (response.CutX.Count > 0 || response.CutY.Count > 0))
        {
            var cut = new LaserCut();
            cut.Id = Guid.NewGuid();
            cut.LaserGridId = grid.Id;
            if (response.Points.Count > 0)
            {
                // with one person there is exactly one point
                cut.X = response.Points[0].X;
                cut.Y = response.Points[0].Y;
            }
            cut.CutX = string.Join(",", response.CutX);
            cut.CutY = string.Join(",", response.CutY);
            cut.Simulated = response.Simulated;
            cut.AtUtc = response.AtUtc;
            _db.LaserCuts.Add(cut);
            await _db.SaveChangesAsync();
        }

        await _notifier.SendToPropertyAsync(grid.PropertyId, LiveEvent, response);

        // The drones of this grid follow the person (or start their way home when the beams are clear).
        if (cutsChanged)
        {
            if (response.Points.Count > 0)
            {
                await _drones.FollowLaserAsync(grid, response.Points[0].X, response.Points[0].Y);
            }
            else
            {
                _drones.LaserCleared(grid);
            }
        }
        return response;
    }

    private bool IsOnline(LaserLiveStore.GridState state)
    {
        if (state.LastSeenUtc == null)
        {
            return false;
        }
        var offlineAfterSeconds = _config.GetValue<int>("Laser:OfflineAfterSeconds", 3);
        return (DateTime.UtcNow - state.LastSeenUtc.Value).TotalSeconds <= offlineAfterSeconds;
    }

    // ---- the position math ----

    // "1011" -> the CUT beams [1]. '1' = the laser light reaches the receiver, '0' = cut.
    // Beams past the grid's size are ignored (an ESP32 with more pins than the grid has beams).
    private List<int> CutBeams(string bits, int beamCount)
    {
        var cut = new List<int>();
        for (int i = 0; i < bits.Length && i < beamCount; i++)
        {
            if (bits[i] == '0')
            {
                cut.Add(i);
            }
        }
        return cut;
    }

    // Hardware beam index -> drone coordinate. When the drone's corner is on the right, count from the right.
    // The same method also turns a drone coordinate back into a hardware index (flipping twice = no flip).
    private int ToDroneX(LaserGrid grid, int index)
    {
        if (grid.OriginCorner == LaserCorners.TopRight || grid.OriginCorner == LaserCorners.BottomRight)
        {
            return grid.Columns - 1 - index;
        }
        return index;
    }

    // The same for Y: when the drone's corner is at the bottom, count from the bottom.
    private int ToDroneY(LaserGrid grid, int index)
    {
        if (grid.OriginCorner == LaserCorners.BottomLeft || grid.OriginCorner == LaserCorners.BottomRight)
        {
            return grid.Rows - 1 - index;
        }
        return index;
    }

    // The beams cut the grid into equal cells (4 beams = 5 x 5 cells). Someone who cuts X beam x and Y beam y counts as
    // standing in CELL (x, y): the cell whose far edges (seen from the drone's corner) are those two beams. The drone
    // flies to that same cell. This is the distance in metres from the drone's corner to the middle of that cell.
    private double Meters(int coordinate, double squareSize)
    {
        return Math.Round((coordinate + 0.5) * squareSize, 2);
    }

    // ---- copying into responses ----

    private LaserStateResponse CopyToResponse(LaserGrid grid, LaserLiveStore.GridState state)
    {
        var response = new LaserStateResponse();
        response.GridId = grid.Id;
        response.PropertyId = grid.PropertyId;
        response.GridName = grid.Name;
        response.Columns = grid.Columns;
        response.Rows = grid.Rows;
        response.SquareSizeMeters = grid.SquareSizeMeters;
        response.OriginCorner = grid.OriginCorner;
        response.DeviceId = grid.DeviceId;
        response.Online = IsOnline(state);
        response.LastSeenUtc = state.LastSeenUtc;
        response.Simulated = state.Simulated;
        response.AtUtc = state.ChangedAtUtc;

        foreach (var index in state.CutX)
        {
            response.CutX.Add(ToDroneX(grid, index));
        }
        foreach (var index in state.CutY)
        {
            response.CutY.Add(ToDroneY(grid, index));
        }
        response.CutX.Sort();
        response.CutY.Sort();

        // Where someone stands: every crossing of a cut X beam with a cut Y beam.
        foreach (var x in response.CutX)
        {
            foreach (var y in response.CutY)
            {
                var point = new LaserPoint();
                point.X = x;
                point.Y = y;
                point.XMeters = Meters(x, grid.SquareSizeMeters);
                point.YMeters = Meters(y, grid.SquareSizeMeters);
                response.Points.Add(point);
            }
        }
        return response;
    }

    private LaserCutResponse CopyToResponse(LaserGrid grid, LaserCut cut)
    {
        var response = new LaserCutResponse();
        response.Id = cut.Id;
        response.GridId = cut.LaserGridId;
        response.X = cut.X;
        response.Y = cut.Y;
        if (cut.X != null)
        {
            response.XMeters = Meters(cut.X.Value, grid.SquareSizeMeters);
        }
        if (cut.Y != null)
        {
            response.YMeters = Meters(cut.Y.Value, grid.SquareSizeMeters);
        }
        response.CutX = ReadNumbers(cut.CutX);
        response.CutY = ReadNumbers(cut.CutY);
        response.Simulated = cut.Simulated;
        response.AtUtc = cut.AtUtc;
        return response;
    }

    // "1,2" -> [1, 2]
    private List<int> ReadNumbers(string text)
    {
        var numbers = new List<int>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (int.TryParse(part, out var value))
            {
                numbers.Add(value);
            }
        }
        return numbers;
    }

    // ---- access ----

    private async Task CheckCanSeeAsync(Guid userId, string role, Guid propertyId)
    {
        if (!await _access.CanSeePropertyAsync(userId, role, propertyId))
        {
            throw new ApiException(404, "Property not found");
        }
    }

    private async Task<LaserGrid> FindGridAsync(Guid propertyId, Guid gridId)
    {
        var grid = await _db.LaserGrids.AsNoTracking().FirstOrDefaultAsync(g => g.Id == gridId && g.PropertyId == propertyId);
        if (grid == null)
        {
            throw new ApiException(404, "Laser grid not found");
        }
        return grid;
    }
}
