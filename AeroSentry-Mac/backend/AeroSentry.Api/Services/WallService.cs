using System.Text.Json;
using AeroSentry.Api.Data;
using AeroSentry.Api.DTOs;
using AeroSentry.Api.Helpers;
using AeroSentry.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace AeroSentry.Api.Services;

// Admins manage the walls of properties they own; guards can read walls of assigned properties.
public class WallService
{
    // A wall edge is a line through 2 or more points, in the order they were drawn: a straight wall needs 2, a wall with
    // corners or steps needs more. The model was trained on such lines (up to 100 points is plenty).
    private const int MaxLinePoints = 100;
    private const string BadTopPoints = "wallTopPoints must be 2 to 100 points [x, y], each value from 0 to 1";
    private const string BadBottomPoints = "wallBottomPoints must be 2 to 100 points [x, y], each value from 0 to 1";

    private readonly AppDbContext _db;
    private readonly AccessService _access;
    private readonly DetectionService _detectionService;
    private readonly WallCellService _wallCellService;

    public WallService(AppDbContext db, AccessService access, DetectionService detectionService, WallCellService wallCellService)
    {
        _db = db;
        _access = access;
        _detectionService = detectionService;
        _wallCellService = wallCellService;
    }

    public async Task<List<WallResponse>> ListAsync(Guid userId, string role, Guid propertyId)
    {
        await CheckCanSeeAsync(userId, role, propertyId);

        var walls = await WallsWithEverything()
            .Where(w => w.Camera.PropertyId == propertyId)
            .OrderBy(w => w.Name)
            .ToListAsync();

        var responses = new List<WallResponse>();
        foreach (var item in walls)
        {
            responses.Add(CopyToResponse(item));
        }

        return responses;
    }

    public async Task<WallResponse> GetAsync(Guid userId, string role, Guid propertyId, Guid wallId)
    {
        await CheckCanSeeAsync(userId, role, propertyId);

        var wall = await FindWallAsync(propertyId, wallId);
        return CopyToResponse(wall);
    }

    public async Task<WallResponse> CreateAsync(Guid adminId, Guid propertyId, WallRequest request)
    {
        await CheckOwnsAsync(adminId, propertyId);
        await CheckRequestAsync(propertyId, request);

        var name = request.Name.Trim();
        if (await _db.Walls.AnyAsync(w => w.Camera.PropertyId == propertyId && w.Name == name))
        {
            throw new ApiException(409, "A wall with this name already exists in this property");
        }

        var wallId = Guid.NewGuid();
        await SaveWallAsync(wallId, propertyId, request, create: true);
        return CopyToResponse(await FindWallAsync(propertyId, wallId));
    }

    public async Task<WallResponse> UpdateAsync(Guid adminId, Guid propertyId, Guid wallId, WallRequest request)
    {
        await CheckOwnsAsync(adminId, propertyId);

        var wall = await FindWallAsync(propertyId, wallId);
        await CheckRequestAsync(propertyId, request);

        var changed = AnnotationChanged(wall, request.FrameWidth, request.FrameHeight,
            request.WallTopPoints, request.WallBottomPoints);

        await SaveWallAsync(wallId, propertyId, request, create: false);
        if (changed)
        {
            await _detectionService.ResetSessionAsync(wallId);
        }

        return CopyToResponse(await FindWallAsync(propertyId, wallId));
    }

    public async Task<WallResponse> SaveAnnotationAsync(
        Guid adminId, Guid propertyId, Guid wallId, WallAnnotationRequest request)
    {
        await CheckOwnsAsync(adminId, propertyId);
        var wall = await FindWallAsync(propertyId, wallId);
        CheckPoints(request.WallTopPoints, request.WallBottomPoints);

        var changed = AnnotationChanged(wall, request.FrameWidth, request.FrameHeight,
            request.WallTopPoints, request.WallBottomPoints);

        var points = JsonSerializer.Serialize(new[] { request.WallTopPoints, request.WallBottomPoints });
        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"EXEC dbo.SaveWallAnnotation {wallId}, {propertyId}, {request.FrameWidth}, {request.FrameHeight}, {points}");

        if (changed)
        {
            await _detectionService.ResetSessionAsync(wallId);
        }

        return CopyToResponse(await FindWallAsync(propertyId, wallId));
    }

    public async Task DeleteAsync(Guid adminId, Guid propertyId, Guid wallId)
    {
        await CheckOwnsAsync(adminId, propertyId);

        var wall = await _db.Walls.FirstOrDefaultAsync(w => w.Id == wallId && w.Camera.PropertyId == propertyId);
        if (wall == null)
        {
            throw new ApiException(404, "Wall not found");
        }

        // The incident history must stay: a wall that has raised alerts can not be deleted.
        if (await _db.Alerts.AnyAsync(a => a.DetectionEvent.WallId == wallId))
        {
            throw new ApiException(409, "This wall has alerts, so it can not be deleted. Stop its detection instead");
        }

        _db.Walls.Remove(wall);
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

    // A wall together with its camera, laser grid, cells and the cells' routes.
    private IQueryable<Wall> WallsWithEverything()
    {
        return _db.Walls.AsNoTracking().AsSplitQuery()
            .Include(w => w.Points)
            .Include(w => w.Camera)
            .Include(w => w.LaserGrid)
            .Include(w => w.Cells).ThenInclude(c => c.Corners)
            .Include(w => w.Cells).ThenInclude(c => c.Squares).ThenInclude(s => s.GridSquare);
    }

    private async Task<Wall> FindWallAsync(Guid propertyId, Guid wallId)
    {
        var wall = await WallsWithEverything().FirstOrDefaultAsync(w => w.Id == wallId && w.Camera.PropertyId == propertyId);
        if (wall == null)
        {
            throw new ApiException(404, "Wall not found");
        }

        return wall;
    }

    // Stops with 400 when something in the request is wrong.
    private async Task CheckRequestAsync(Guid propertyId, WallRequest request)
    {
        CheckPoints(request.WallTopPoints, request.WallBottomPoints);

        if (!await _db.Cameras.AnyAsync(c => c.Id == request.CameraId && c.PropertyId == propertyId))
        {
            throw new ApiException(400, "Camera not found in this property");
        }

        LaserGrid? grid = null;
        if (request.LaserGridId != null)
        {
            grid = await _db.LaserGrids.FirstOrDefaultAsync(
                g => g.Id == request.LaserGridId && g.PropertyId == propertyId);
            if (grid == null)
            {
                throw new ApiException(400, "Laser grid not found in this property");
            }
        }

        var hasRow = request.CameraGridRow != null;
        var hasColumn = request.CameraGridCol != null;
        if (hasRow != hasColumn)
        {
            throw new ApiException(400, "Send both cameraGridRow and cameraGridCol, or neither");
        }

        if (hasRow)
        {
            if (grid == null)
            {
                throw new ApiException(400, "The camera position needs a laserGridId");
            }

            if (request.CameraGridRow < 0 || request.CameraGridRow >= grid.Rows ||
                request.CameraGridCol < 0 || request.CameraGridCol >= grid.Columns)
            {
                throw new ApiException(400, "The camera position is outside the laser grid");
            }
        }
    }

    private void CheckPoints(double[][]? top, double[][]? bottom)
    {
        if (!ValidPoints(top))
        {
            throw new ApiException(400, BadTopPoints);
        }

        if (!ValidPoints(bottom))
        {
            throw new ApiException(400, BadBottomPoints);
        }
    }

    private bool ValidPoints(double[][]? points)
    {
        if (points == null || points.Length < 2 || points.Length > MaxLinePoints)
        {
            return false;
        }

        foreach (var point in points)
        {
            if (point == null || point.Length != 2)
            {
                return false;
            }

            var x = point[0];
            var y = point[1];
            if (!(x >= 0 && x <= 1 && y >= 0 && y <= 1))
            {
                return false;
            }
        }

        return true;
    }

    private static bool AnnotationChanged(Wall wall, int frameWidth, int frameHeight, double[][] top, double[][] bottom)
    {
        return wall.FrameWidth != frameWidth || wall.FrameHeight != frameHeight
            || JsonSerializer.Serialize(wall.GetLine(true)) != JsonSerializer.Serialize(top)
            || JsonSerializer.Serialize(wall.GetLine(false)) != JsonSerializer.Serialize(bottom);
    }

    private Task SaveWallAsync(Guid wallId, Guid propertyId, WallRequest request, bool create)
    {
        var points = JsonSerializer.Serialize(new[] { request.WallTopPoints, request.WallBottomPoints });
        return _db.Database.ExecuteSqlInterpolatedAsync(
            $"EXEC dbo.SaveWall {wallId}, {propertyId}, {create}, {request.Name.Trim()}, {request.CameraId}, {request.FrameWidth}, {request.FrameHeight}, {request.LaserGridId}, {request.CameraGridRow}, {request.CameraGridCol}, {points}");
    }

    private WallResponse CopyToResponse(Wall wall)
    {
        double squareSize = 0;
        if (wall.LaserGrid != null)
        {
            squareSize = wall.LaserGrid.SquareSizeMeters;
        }

        double totalLength = 0;
        foreach (var cell in wall.Cells)
        {
            totalLength += cell.LengthMeters;
        }

        WallResponse response = new WallResponse();
        response.Id = wall.Id;
        response.PropertyId = wall.Camera.PropertyId;
        response.Name = wall.Name;
        response.CameraId = wall.CameraId;
        response.CameraName = wall.Camera.Name;
        response.FrameWidth = wall.FrameWidth;
        response.FrameHeight = wall.FrameHeight;
        response.WallTopPoints = wall.GetLine(true);
        response.WallBottomPoints = wall.GetLine(false);
        response.LaserGridId = wall.LaserGridId;
        response.CameraGridRow = wall.CameraGridRow;
        response.CameraGridCol = wall.CameraGridCol;
        response.CreatedAtUtc = wall.CreatedAtUtc;
        response.DetectionEnabled = wall.DetectionEnabled;
        response.TotalLengthMeters = totalLength;
        response.Cells = _wallCellService.CopyToResponses(wall.Cells, squareSize);
        return response;
    }
}
