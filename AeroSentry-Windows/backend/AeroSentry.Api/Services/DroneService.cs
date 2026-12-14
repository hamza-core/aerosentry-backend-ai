using AeroSentry.Api.Data;
using AeroSentry.Api.DTOs;
using AeroSentry.Api.Helpers;
using AeroSentry.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace AeroSentry.Api.Services;

// Drones: the registry (add, list, delete), sending a drone to a laser-grid square, calling it back, its live
// status and its flight logs.
//
// The beams cut the grid into cells (4 beams = 5 x 5 cells). The drone knows where it is ONLY by counting the beams it
// crosses: going out each beam adds 1, coming back takes 1 off, so it is always in cell (X beams crossed, Y beams crossed).
// It moves one axis at a time (first X, then Y), so every step crosses exactly one beam.
//
// A drone waits at home: cell (0,0), the drone corner's cell. When a camera raises an ALERT at a wall section (A1, A2 ...),
// the drone of that wall's laser grid is sent to the cells mapped to that section (its laser route, in order). A person
// can also send it to a cell or call it back.
//
// Two kinds of drone (Drone.IsSimulated):
//   - SIMULATED: DroneSimulator calls TickAsync 5 times a second and this class flies it, counting beams as it goes.
//   - REAL (IsSimulated = false): it flies through the laser grid by itself (no GPS). Each beam it cuts reaches the backend
//     through LaserService, which counts the crossings (DronePositionTracker) and calls ApplyLaserPositionAsync here:
//     that moves its marker, and says "Arrived" when it is in the target cell. (An object or a hand cutting the beams
//     stands in for the drone while testing.)
// Every change is pushed to the apps as the SignalR event "DroneStatusChanged".
public class DroneService
{
    public const string LiveEvent = "DroneStatusChanged";

    private readonly AppDbContext _db;
    private readonly AccessService _access;
    private readonly DroneLiveStore _store;
    private readonly AlertNotifier _notifier;
    private readonly IConfiguration _config;

    public DroneService(AppDbContext db, AccessService access, DroneLiveStore store, AlertNotifier notifier, IConfiguration config)
    {
        _db = db;
        _access = access;
        _store = store;
        _notifier = notifier;
        _config = config;
    }

    // ---- settings (appsettings.json, section "Drone") ----

    // How fast the simulated drone flies, in cells per second.
    private double SquaresPerSecond
    {
        get { return _config.GetValue<double>("Drone:SimulatedSquaresPerSecond", 1.0); }
    }

    // How long it keeps hovering after the beams are clear, before it flies home.
    private double HoverSeconds
    {
        get { return _config.GetValue<double>("Drone:HoverSeconds", 20); }
    }

    // ---- the registry ----

    public async Task<List<DroneResponse>> ListAsync(Guid userId, string role, Guid propertyId)
    {
        await CheckCanSeeAsync(userId, role, propertyId);

        var drones = await _db.Drones
            .Include(d => d.LaserGrid)
            .Where(d => d.PropertyId == propertyId)
            .OrderBy(d => d.CreatedAtUtc)
            .ToListAsync();

        var responses = new List<DroneResponse>();
        foreach (var drone in drones)
        {
            responses.Add(CopyToResponse(drone));
        }
        return responses;
    }

    public async Task<DroneResponse> CreateAsync(Guid adminId, Guid propertyId, DroneRequest request)
    {
        await CheckOwnsAsync(adminId, propertyId);

        var name = request.Name.Trim();
        if (name.Length == 0)
        {
            throw new ApiException(400, "Enter a name for the drone");
        }
        if (await _db.Drones.AnyAsync(d => d.PropertyId == propertyId && d.Name == name))
        {
            throw new ApiException(409, "A drone with this name already exists in this property");
        }

        var grid = await _db.LaserGrids.FirstOrDefaultAsync(g => g.Id == request.LaserGridId && g.PropertyId == propertyId);
        if (grid == null)
        {
            throw new ApiException(404, "Laser grid not found");
        }

        var drone = new Drone();
        drone.Id = Guid.NewGuid();
        drone.PropertyId = propertyId;
        drone.Name = name;
        drone.LaserGridId = grid.Id;
        drone.LaserGrid = grid;
        drone.IsSimulated = request.IsSimulated;
        _db.Drones.Add(drone);
        await _db.SaveChangesAsync();

        return CopyToResponse(drone);
    }

    public async Task DeleteAsync(Guid adminId, Guid propertyId, Guid droneId)
    {
        await CheckOwnsAsync(adminId, propertyId);
        var drone = await FindDroneAsync(propertyId, droneId);

        _db.Drones.Remove(drone);          // its flight logs go with it (cascade)
        await _db.SaveChangesAsync();
        _store.Remove(droneId);
    }

    // ---- live status and flight logs ----

    public async Task<DroneStatusResponse> GetStatusAsync(Guid userId, string role, Guid propertyId, Guid droneId)
    {
        await CheckCanSeeAsync(userId, role, propertyId);
        var drone = await FindDroneAsync(propertyId, droneId);

        var state = GetState(drone);
        lock (state)
        {
            return CopyToStatus(state);
        }
    }

    public async Task<List<FlightLogResponse>> ListFlightLogsAsync(Guid userId, string role, Guid propertyId, Guid droneId, int take)
    {
        await CheckCanSeeAsync(userId, role, propertyId);
        await FindDroneAsync(propertyId, droneId);
        take = Math.Clamp(take, 1, 100);

        var flights = await _db.FlightLogs
            .Where(f => f.DroneId == droneId)
            .OrderByDescending(f => f.StartedAtUtc)
            .Take(take)
            .ToListAsync();

        var responses = new List<FlightLogResponse>();
        foreach (var flight in flights)
        {
            responses.Add(CopyToResponse(flight));
        }
        return responses;
    }

    // ---- sending and calling back (admins and the property's guards) ----

    // Sends the drone to cell (x, y) of its grid, in drone coordinates (0 to the number of beams on each axis).
    public async Task<DroneStatusResponse> DispatchAsync(Guid userId, string role, Guid propertyId, Guid droneId, int x, int y)
    {
        await CheckCanSeeAsync(userId, role, propertyId);
        var drone = await FindDroneAsync(propertyId, droneId);

        // 4 beams = cells 0 to 4
        if (x < 0 || x > drone.LaserGrid.Columns || y < 0 || y > drone.LaserGrid.Rows)
        {
            throw new ApiException(400, "The target must be a cell of the grid: x from 0 to " + drone.LaserGrid.Columns +
                                        ", y from 0 to " + drone.LaserGrid.Rows);
        }

        await FlyToAsync(drone, x, y, DroneTriggers.Manual);
        var state = GetState(drone);
        lock (state)
        {
            return CopyToStatus(state);
        }
    }

    // Calls the drone back home.
    public async Task<DroneStatusResponse> RecallAsync(Guid userId, string role, Guid propertyId, Guid droneId)
    {
        await CheckCanSeeAsync(userId, role, propertyId);
        var drone = await FindDroneAsync(propertyId, droneId);

        var state = GetState(drone);
        DroneStatusResponse status;
        lock (state)
        {
            if (state.Status == DroneStatuses.Idle)
            {
                throw new ApiException(409, "The drone is already at home");
            }
            state.Status = DroneStatuses.Returning;
            state.TargetX = null;
            state.TargetY = null;
            state.RouteX.Clear();
            state.RouteY.Clear();
            state.Recalled = true;
            state.ChangedAtUtc = DateTime.UtcNow;
            status = CopyToStatus(state);
        }

        await _notifier.SendToPropertyAsync(state.PropertyId, LiveEvent, status);
        return status;
    }

    // ---- called by AlertService when a camera raises an alert ----

    // A camera saw a person at wall section `alert.CellLabel` (A1, A2 ...). The section is mapped to laser-grid squares
    // (its route, Order 0 first). The drone of that wall's grid flies to the first square, then visits the others in order.
    // Nothing is sent when the alert is for an authorized person, the section has no route, or the grid has no drone.
    public async Task DispatchForAlertAsync(Alert alert)
    {
        if (alert.AutoResponseSkipped || alert.CellId == null)
        {
            return;
        }

        var wall = await _db.Walls.AsNoTracking().FirstOrDefaultAsync(w => w.Id == alert.WallId);
        if (wall == null || wall.LaserGridId == null)
        {
            return;
        }
        var grid = await _db.LaserGrids.AsNoTracking().FirstOrDefaultAsync(g => g.Id == wall.LaserGridId.Value);
        var squares = await _db.WallCellSquares.AsNoTracking()
            .Where(q => q.WallCellId == alert.CellId.Value && q.LaserGridId == wall.LaserGridId.Value)
            .OrderBy(q => q.Order)
            .ToListAsync();
        if (grid == null || squares.Count == 0)
        {
            return;
        }

        // Prefer a drone that is already in the air, then a real drone, then the first one.
        var drones = await _db.Drones.Include(d => d.LaserGrid)
            .Where(d => d.LaserGridId == grid.Id)
            .OrderBy(d => d.IsSimulated).ThenBy(d => d.CreatedAtUtc)
            .ToListAsync();
        if (drones.Count == 0)
        {
            return;
        }
        var chosen = drones[0];
        foreach (var drone in drones)
        {
            if (GetState(drone).Status != DroneStatuses.Idle)
            {
                chosen = drone;
                break;
            }
        }

        // Grid squares are drawn as seen from above (row 0 at the top, column 0 at the left). The drone counts from its own
        // corner, so squares are flipped to drone cells (the same flip the laser numbers use).
        var cellsX = new List<int>();
        var cellsY = new List<int>();
        foreach (var square in squares)
        {
            cellsX.Add(ToDroneCell(grid, square.Col, true));
            cellsY.Add(ToDroneCell(grid, square.Row, false));
        }

        await FlyToAsync(chosen, cellsX[0], cellsY[0], DroneTriggers.Alert);
        var state = GetState(chosen);
        lock (state)
        {
            state.RouteX.Clear();
            state.RouteY.Clear();
            for (var i = 1; i < cellsX.Count; i++)
            {
                state.RouteX.Add(cellsX[i]);
                state.RouteY.Add(cellsY[i]);
            }
        }
    }

    // A square of the picture (column or row, counted from the top-left) -> the drone's cell number.
    private int ToDroneCell(LaserGrid grid, int number, bool isX)
    {
        if (isX && (grid.OriginCorner == LaserCorners.TopRight || grid.OriginCorner == LaserCorners.BottomRight))
        {
            return grid.Columns - number;
        }
        if (!isX && (grid.OriginCorner == LaserCorners.BottomLeft || grid.OriginCorner == LaserCorners.BottomRight))
        {
            return grid.Rows - number;
        }
        return number;
    }

    // ---- called by LaserService when the drone cuts a laser beam ----

    // The drone crossed a beam, and the laser tracker worked out the cell it is in (null = still cell 0 on that axis).
    // Moves the marker of the REAL drone of this grid, and notices when it has reached its target (then it goes on to the
    // next square of the route) or is back home.
    public async Task ApplyLaserPositionAsync(LaserGrid grid, int? x, int? y, string lastBeam)
    {
        var drones = await _db.Drones.Include(d => d.LaserGrid)
            .Where(d => d.LaserGridId == grid.Id && !d.IsSimulated)
            .OrderBy(d => d.CreatedAtUtc)
            .ToListAsync();
        if (drones.Count == 0)
        {
            return;
        }
        var chosen = drones[0];
        foreach (var drone in drones)
        {
            if (GetState(drone).Status != DroneStatuses.Idle)
            {
                chosen = drone;
                break;
            }
        }

        var state = GetState(chosen);
        DroneStatusResponse status;
        Guid? arrivedFlight = null;
        Guid? endedFlight = null;
        var recalled = false;
        lock (state)
        {
            state.X = 0;
            state.Y = 0;
            if (x != null)
            {
                state.X = x.Value;
            }
            if (y != null)
            {
                state.Y = y.Value;
            }
            state.CountX = (int)state.X;
            state.CountY = (int)state.Y;
            if (lastBeam != "")
            {
                state.LastCrossed = lastBeam;
            }

            var atHome = state.X == DroneStatuses.Home && state.Y == DroneStatuses.Home;
            if (state.TargetX != null && state.TargetY != null)
            {
                if (state.X == state.TargetX.Value && state.Y == state.TargetY.Value)
                {
                    if (TryAdvanceRoute(state))
                    {
                        state.Status = DroneStatuses.Navigating;      // on to the next square of the route
                    }
                    else
                    {
                        if (state.Status != DroneStatuses.Arrived)
                        {
                            arrivedFlight = state.FlightId;
                        }
                        state.Status = DroneStatuses.Arrived;
                        state.LastTargetAtUtc = DateTime.UtcNow;
                    }
                }
                else
                {
                    state.Status = DroneStatuses.Navigating;
                }
            }
            else if (atHome)
            {
                if (state.Status != DroneStatuses.Idle)
                {
                    endedFlight = state.FlightId;
                    recalled = state.Recalled;
                }
                state.Status = DroneStatuses.Idle;
                state.FlightId = null;
                state.Recalled = false;
            }
            else if (state.Status != DroneStatuses.Returning)
            {
                state.Status = DroneStatuses.Arrived;     // flying without a target: just report where it is
            }
            state.ChangedAtUtc = DateTime.UtcNow;
            status = CopyToStatus(state);
        }

        if (arrivedFlight != null)
        {
            var flight = await _db.FlightLogs.FirstOrDefaultAsync(f => f.Id == arrivedFlight.Value);
            if (flight != null && flight.ArrivedAtUtc == null)
            {
                flight.ArrivedAtUtc = DateTime.UtcNow;
                await _db.SaveChangesAsync();
            }
        }
        if (endedFlight != null)
        {
            var flight = await _db.FlightLogs.FirstOrDefaultAsync(f => f.Id == endedFlight.Value);
            if (flight != null)
            {
                flight.EndedAtUtc = DateTime.UtcNow;
                flight.Result = "Completed";
                if (recalled)
                {
                    flight.Result = "Recalled";
                }
                await _db.SaveChangesAsync();
            }
        }

        await _notifier.SendToPropertyAsync(state.PropertyId, LiveEvent, status);
    }

    // Takes the next square of the route as the new target. False when the route is finished.
    private bool TryAdvanceRoute(DroneLiveStore.DroneState state)
    {
        if (state.RouteX.Count == 0)
        {
            return false;
        }
        state.TargetX = state.RouteX[0];
        state.TargetY = state.RouteY[0];
        state.RouteX.RemoveAt(0);
        state.RouteY.RemoveAt(0);
        return true;
    }

    // ---- the simulation: DroneSimulator calls this 5 times a second ----

    public async Task TickAsync(double seconds)
    {
        foreach (var state in _store.All())
        {
            if (!state.IsSimulated)
            {
                continue;
            }

            var changed = false;
            var arrived = false;
            var landed = false;
            Guid? flightId = null;
            var recalled = false;
            DroneStatusResponse status;

            lock (state)
            {
                var step = SquaresPerSecond * seconds;

                if (state.Status == DroneStatuses.Navigating && state.TargetX != null && state.TargetY != null)
                {
                    changed = true;
                    if (StepTowards(state, state.TargetX.Value, state.TargetY.Value, step))
                    {
                        if (!TryAdvanceRoute(state))             // the next square of the route, if there is one
                        {
                            state.Status = DroneStatuses.Arrived;
                            state.LastTargetAtUtc = DateTime.UtcNow;     // the hover time starts now
                            arrived = true;
                            flightId = state.FlightId;
                        }
                    }
                }
                else if (state.Status == DroneStatuses.Arrived)
                {
                    var hovered = (DateTime.UtcNow - state.LastTargetAtUtc).TotalSeconds;
                    if (!state.PersonSeen && hovered >= HoverSeconds)
                    {
                        state.Status = DroneStatuses.Returning;
                        state.TargetX = null;
                        state.TargetY = null;
                        changed = true;
                    }
                }
                else if (state.Status == DroneStatuses.Returning)
                {
                    changed = true;
                    if (StepTowards(state, (int)DroneStatuses.Home, (int)DroneStatuses.Home, step))
                    {
                        state.Status = DroneStatuses.Idle;
                        landed = true;
                        flightId = state.FlightId;
                        recalled = state.Recalled;
                        state.FlightId = null;
                        state.Recalled = false;
                        state.PersonSeen = false;
                    }
                }

                if (changed)
                {
                    state.ChangedAtUtc = DateTime.UtcNow;
                }
                status = CopyToStatus(state);
            }

            if (arrived && flightId != null)
            {
                var flight = await _db.FlightLogs.FirstOrDefaultAsync(f => f.Id == flightId.Value);
                if (flight != null && flight.ArrivedAtUtc == null)
                {
                    flight.ArrivedAtUtc = DateTime.UtcNow;
                    await _db.SaveChangesAsync();
                }
            }
            if (landed && flightId != null)
            {
                var flight = await _db.FlightLogs.FirstOrDefaultAsync(f => f.Id == flightId.Value);
                if (flight != null)
                {
                    flight.EndedAtUtc = DateTime.UtcNow;
                    if (recalled)
                    {
                        flight.Result = "Recalled";
                    }
                    else
                    {
                        flight.Result = "Completed";
                    }
                    await _db.SaveChangesAsync();
                }
            }

            if (changed)
            {
                await _notifier.SendToPropertyAsync(state.PropertyId, LiveEvent, status);
            }
        }
    }

    // ---- helpers ----

    // Gives the drone a new target. A parked drone starts a new flight; a flying one just turns (and the flight
    // counts one more "followed move").
    private async Task FlyToAsync(Drone drone, int x, int y, string trigger)
    {
        var state = GetState(drone);
        var startFlight = false;
        var newFlightId = Guid.Empty;
        Guid? followedFlight = null;
        DroneStatusResponse status;

        lock (state)
        {
            if (state.TargetX == x && state.TargetY == y &&
                (state.Status == DroneStatuses.Navigating || state.Status == DroneStatuses.Arrived))
            {
                state.LastTargetAtUtc = DateTime.UtcNow;     // the same square again: just keep hovering there
                return;
            }

            if (state.Status == DroneStatuses.Idle)
            {
                startFlight = true;
                newFlightId = Guid.NewGuid();
                state.FlightId = newFlightId;
            }
            else
            {
                followedFlight = state.FlightId;
            }

            state.Status = DroneStatuses.Navigating;
            state.TargetX = x;
            state.TargetY = y;
            state.RouteX.Clear();
            state.RouteY.Clear();
            state.Recalled = false;
            state.LastTargetAtUtc = DateTime.UtcNow;
            state.ChangedAtUtc = DateTime.UtcNow;
            status = CopyToStatus(state);
        }

        if (startFlight)
        {
            var flight = new FlightLog();
            flight.Id = newFlightId;
            flight.DroneId = drone.Id;
            flight.Trigger = trigger;
            flight.TargetX = x;
            flight.TargetY = y;
            flight.Simulated = drone.IsSimulated;
            _db.FlightLogs.Add(flight);
            await _db.SaveChangesAsync();
        }
        if (followedFlight != null)
        {
            var flight = await _db.FlightLogs.FirstOrDefaultAsync(f => f.Id == followedFlight.Value);
            if (flight != null)
            {
                flight.FollowedMoves = flight.FollowedMoves + 1;
                await _db.SaveChangesAsync();
            }
        }

        await _notifier.SendToPropertyAsync(drone.PropertyId, LiveEvent, status);
    }

    // Moves the drone at most `step` cells towards cell (x, y): first along X, then along Y, so it crosses one beam
    // at a time. Updates the beam counter whenever it crosses a beam. True when it is in the middle of the target cell.
    private bool StepTowards(DroneLiveStore.DroneState state, int x, int y, double step)
    {
        var left = step;
        if (state.X != x)
        {
            state.X = MoveOneAxis(state.X, x, left);
            UpdateCounter(state);
            return false;
        }
        if (state.Y != y)
        {
            state.Y = MoveOneAxis(state.Y, y, left);
            UpdateCounter(state);
            return false;
        }
        return true;
    }

    private double MoveOneAxis(double from, int to, double step)
    {
        if (Math.Abs(to - from) <= step)
        {
            return to;
        }
        if (to > from)
        {
            return from + step;
        }
        return from - step;
    }

    // The counter: beam k lies between cell k and cell k + 1, so the drone is past beam k once its position is over k + 0.5.
    // Crossing a beam going out adds 1, crossing it coming back takes 1 off.
    private void UpdateCounter(DroneLiveStore.DroneState state)
    {
        var countX = (int)Math.Floor(state.X + 0.5);
        var countY = (int)Math.Floor(state.Y + 0.5);
        if (countX != state.CountX)
        {
            // going out it crossed beam (new count - 1); coming back it crossed beam (new count)
            var beam = Math.Min(countX, state.CountX);
            state.LastCrossed = "X" + beam;
            state.CountX = countX;
        }
        if (countY != state.CountY)
        {
            var beam = Math.Min(countY, state.CountY);
            state.LastCrossed = "Y" + beam;
            state.CountY = countY;
        }
    }

    // The drone's live state; a drone seen for the first time is parked at home.
    private DroneLiveStore.DroneState GetState(Drone drone)
    {
        var state = _store.Find(drone.Id);
        if (state != null)
        {
            return state;
        }

        var fresh = new DroneLiveStore.DroneState();
        fresh.DroneId = drone.Id;
        fresh.PropertyId = drone.PropertyId;
        fresh.LaserGridId = drone.LaserGridId;
        fresh.Name = drone.Name;
        fresh.SquareSizeMeters = drone.LaserGrid.SquareSizeMeters;
        fresh.IsSimulated = drone.IsSimulated;
        return _store.Add(fresh);
    }

    private DroneResponse CopyToResponse(Drone drone)
    {
        var response = new DroneResponse();
        response.Id = drone.Id;
        response.PropertyId = drone.PropertyId;
        response.Name = drone.Name;
        response.LaserGridId = drone.LaserGridId;
        response.LaserGridName = drone.LaserGrid.Name;
        response.IsSimulated = drone.IsSimulated;
        response.CreatedAtUtc = drone.CreatedAtUtc;

        var state = GetState(drone);
        lock (state)
        {
            response.Status = CopyToStatus(state);
        }
        return response;
    }

    private DroneStatusResponse CopyToStatus(DroneLiveStore.DroneState state)
    {
        var status = new DroneStatusResponse();
        status.DroneId = state.DroneId;
        status.PropertyId = state.PropertyId;
        status.LaserGridId = state.LaserGridId;
        status.Name = state.Name;
        status.Status = state.Status;
        status.X = Math.Round(state.X, 3);
        status.Y = Math.Round(state.Y, 3);
        status.CountX = state.CountX;
        status.CountY = state.CountY;
        status.LastCrossed = state.LastCrossed;
        // cell c spans c to c + 1 beam spacings from the corner: its middle is c + 0.5 spacings
        status.XMeters = Math.Round((state.X + 0.5) * state.SquareSizeMeters, 2);
        status.YMeters = Math.Round((state.Y + 0.5) * state.SquareSizeMeters, 2);
        status.TargetX = state.TargetX;
        status.TargetY = state.TargetY;
        status.FlightId = state.FlightId;
        status.Simulated = state.IsSimulated;
        status.AtUtc = state.ChangedAtUtc;
        return status;
    }

    private FlightLogResponse CopyToResponse(FlightLog flight)
    {
        var response = new FlightLogResponse();
        response.Id = flight.Id;
        response.DroneId = flight.DroneId;
        response.Trigger = flight.Trigger;
        response.TargetX = flight.TargetX;
        response.TargetY = flight.TargetY;
        response.FollowedMoves = flight.FollowedMoves;
        response.StartedAtUtc = flight.StartedAtUtc;
        response.ArrivedAtUtc = flight.ArrivedAtUtc;
        response.EndedAtUtc = flight.EndedAtUtc;
        response.Result = flight.Result;
        response.Simulated = flight.Simulated;
        return response;
    }

    private async Task CheckCanSeeAsync(Guid userId, string role, Guid propertyId)
    {
        if (!await _access.CanSeePropertyAsync(userId, role, propertyId))
        {
            throw new ApiException(404, "Property not found");
        }
    }

    private async Task CheckOwnsAsync(Guid adminId, Guid propertyId)
    {
        if (!await _access.OwnsPropertyAsync(adminId, propertyId))
        {
            throw new ApiException(404, "Property not found");
        }
    }

    private async Task<Drone> FindDroneAsync(Guid propertyId, Guid droneId)
    {
        var drone = await _db.Drones.Include(d => d.LaserGrid).FirstOrDefaultAsync(d => d.Id == droneId && d.PropertyId == propertyId);
        if (drone == null)
        {
            throw new ApiException(404, "Drone not found");
        }
        return drone;
    }
}
