using AeroSentry.Api.Data;
using AeroSentry.Api.DTOs;
using AeroSentry.Api.Helpers;
using AeroSentry.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace AeroSentry.Api.Services;

// Admins manage the laser grids of properties they own; guards can read grids of assigned properties.
public class LaserGridService
{
    private readonly AppDbContext _db;
    private readonly AccessService _access;

    public LaserGridService(AppDbContext db, AccessService access)
    {
        _db = db;
        _access = access;
    }

    public async Task<List<LaserGridResponse>> ListAsync(Guid userId, string role, Guid propertyId)
    {
        await CheckCanSeeAsync(userId, role, propertyId);

        var grids = await _db.LaserGrids
            .Where(g => g.PropertyId == propertyId)
            .OrderBy(g => g.Name)
            .ToListAsync();

        var responses = new List<LaserGridResponse>();
        foreach (var item in grids)
        {
            responses.Add(CopyToResponse(item));
        }

        return responses;
    }

    public async Task<LaserGridResponse> GetAsync(Guid userId, string role, Guid propertyId, Guid gridId)
    {
        await CheckCanSeeAsync(userId, role, propertyId);

        var grid = await FindGridAsync(propertyId, gridId);
        return CopyToResponse(grid);
    }

    public async Task<LaserGridResponse> CreateAsync(Guid adminId, Guid propertyId, LaserGridRequest request)
    {
        await CheckOwnsAsync(adminId, propertyId);

        var name = request.Name.Trim();
        if (await _db.LaserGrids.AnyAsync(g => g.PropertyId == propertyId && g.Name == name))
        {
            throw new ApiException(409, "A laser grid with this name already exists in this property");
        }

        var grid = new LaserGrid { Id = Guid.NewGuid(), PropertyId = propertyId };
        await CheckLaserValuesAsync(request, null);
        CopyValues(grid, request);

        _db.LaserGrids.Add(grid);
        await _db.SaveChangesAsync();

        return CopyToResponse(grid);
    }

    public async Task<LaserGridResponse> UpdateAsync(Guid adminId, Guid propertyId, Guid gridId, LaserGridRequest request)
    {
        await CheckOwnsAsync(adminId, propertyId);
        var grid = await FindGridAsync(propertyId, gridId);

        var name = request.Name.Trim();
        if (await _db.LaserGrids.AnyAsync(g => g.PropertyId == propertyId && g.Name == name && g.Id != gridId))
        {
            throw new ApiException(409, "A laser grid with this name already exists in this property");
        }

        // A smaller grid must not leave a linked square or a camera position outside it.
        var squareOutside = await _db.WallCellSquares.AnyAsync(
            s => s.GridSquare.LaserGridId == gridId && (s.GridSquare.Row >= request.Rows || s.GridSquare.Col >= request.Columns));
        var cameraOutside = await _db.Walls.AnyAsync(
            w => w.LaserGridId == gridId && (w.CameraGridRow >= request.Rows || w.CameraGridCol >= request.Columns));
        if (squareOutside || cameraOutside)
        {
            throw new ApiException(409, "A linked square or a camera position would be outside the smaller grid");
        }

        await CheckLaserValuesAsync(request, gridId);
        CopyValues(grid, request);
        await _db.SaveChangesAsync();

        return CopyToResponse(grid);
    }

    public async Task DeleteAsync(Guid adminId, Guid propertyId, Guid gridId)
    {
        await CheckOwnsAsync(adminId, propertyId);
        var grid = await FindGridAsync(propertyId, gridId);

        if (await _db.Walls.AnyAsync(w => w.LaserGridId == gridId))
        {
            throw new ApiException(409, "This laser grid is used by a wall");
        }
        if (await _db.Drones.AnyAsync(d => d.LaserGridId == gridId))
        {
            throw new ApiException(409, "This laser grid is used by a drone");
        }

        _db.LaserGrids.Remove(grid);
        await _db.SaveChangesAsync();
    }

    // ---- helpers ----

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

    private async Task<LaserGrid> FindGridAsync(Guid propertyId, Guid gridId)
    {
        var grid = await _db.LaserGrids.FirstOrDefaultAsync(g => g.Id == gridId && g.PropertyId == propertyId);
        if (grid == null)
        {
            throw new ApiException(404, "Laser grid not found");
        }

        return grid;
    }

    // The ESP32 name must be free, and the corner must be one of the four.
    private async Task CheckLaserValuesAsync(LaserGridRequest request, Guid? gridId)
    {
        if (request.OriginCorner != null && CleanCorner(request.OriginCorner) == null)
        {
            throw new ApiException(400, "Origin corner must be TopLeft, TopRight, BottomLeft or BottomRight");
        }

        var deviceId = CleanDeviceId(request.DeviceId);
        if (deviceId != null && deviceId.Contains(','))
        {
            throw new ApiException(400, "The device id can not contain a comma");
        }
        if (deviceId != null && await _db.LaserGrids.AnyAsync(g => g.DeviceId == deviceId && g.Id != gridId))
        {
            throw new ApiException(409, "Another laser grid already uses this device id");
        }
    }

    // Empty means "no real lasers": stored as null.
    private string? CleanDeviceId(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return null;
        }
        return deviceId.Trim();
    }

    // Nothing sent = TopLeft. Returns null for a value that is not a corner.
    private string? CleanCorner(string? corner)
    {
        if (string.IsNullOrWhiteSpace(corner))
        {
            return LaserCorners.TopLeft;
        }
        foreach (var known in LaserCorners.All)
        {
            if (string.Equals(known, corner.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return known;
            }
        }
        return null;
    }

    // DeviceId and OriginCorner are optional: older apps do not send them. When a field is MISSING (null),
    // the grid keeps what it has; an EMPTY device id ("") removes the ESP32 from the grid.
    private void CopyValues(LaserGrid grid, LaserGridRequest request)
    {
        grid.Name = request.Name.Trim();
        grid.Rows = request.Rows;
        grid.Columns = request.Columns;
        grid.SquareSizeMeters = request.SquareSizeMeters;
        if (request.DeviceId != null)
        {
            grid.DeviceId = CleanDeviceId(request.DeviceId);
        }
        if (request.OriginCorner != null)
        {
            var corner = CleanCorner(request.OriginCorner);
            if (corner != null)
            {
                grid.OriginCorner = corner;
            }
        }
    }

    private LaserGridResponse CopyToResponse(LaserGrid grid)
    {
        LaserGridResponse response = new LaserGridResponse();
        response.Id = grid.Id;
        response.PropertyId = grid.PropertyId;
        response.Name = grid.Name;
        response.Rows = grid.Rows;
        response.Columns = grid.Columns;
        response.SquareSizeMeters = grid.SquareSizeMeters;
        response.DeviceId = grid.DeviceId;
        response.OriginCorner = grid.OriginCorner;
        response.CreatedAtUtc = grid.CreatedAtUtc;
        return response;
    }
}
