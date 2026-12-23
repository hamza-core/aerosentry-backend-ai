using System.Text.Json;
using AeroSentry.Api.Data;
using AeroSentry.Api.DTOs;
using AeroSentry.Api.Helpers;
using AeroSentry.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace AeroSentry.Api.Services;

// The cells of a wall, the laser route of each cell, and "is this wall ready?".
public class WallCellService
{
    private readonly AppDbContext _db;
    private readonly AccessService _access;

    public WallCellService(AppDbContext db, AccessService access)
    {
        _db = db;
        _access = access;
    }

    // The list sent is the full truth: cells in the list are added or updated (matched by label,
    // so a cell keeps its id and its laser route), cells missing from the list are deleted.
    public async Task<List<WallCellResponse>> SaveCellsAsync(
        Guid adminId, Guid propertyId, Guid wallId, List<WallCellRequest> cells)
    {
        await CheckOwnsAsync(adminId, propertyId);

        await CheckWallAsync(propertyId, wallId);
        CheckCells(cells);

        var payload = JsonSerializer.Serialize(cells.Select(cell => new
        {
            Label = cell.Label.Trim(),
            cell.LengthMeters,
            Corners = new[] { cell.TopLeft, cell.BottomLeft, cell.TopRight, cell.BottomRight }
        }));
        await _db.Database.ExecuteSqlInterpolatedAsync($"EXEC dbo.SaveWallCells {wallId}, {propertyId}, {payload}");
        return await LoadCellsAsync(propertyId, wallId);
    }

    public async Task<WallCellResponse> SetRouteAsync(
        Guid adminId, Guid propertyId, Guid wallId, Guid cellId, List<GridSquareDto> squares)
    {
        await CheckOwnsAsync(adminId, propertyId);
        var payload = JsonSerializer.Serialize(squares);
        await _db.Database.ExecuteSqlInterpolatedAsync($"EXEC dbo.SaveWallCellRoute {wallId}, {propertyId}, {cellId}, {payload}");
        return (await LoadCellsAsync(propertyId, wallId)).Single(c => c.Id == cellId);
    }

    private async Task CheckWallAsync(Guid propertyId, Guid wallId)
    {
        if (!await _db.Walls.AnyAsync(w => w.Id == wallId && w.Camera.PropertyId == propertyId))
        {
            throw new ApiException(404, "Wall not found");
        }
    }

    private async Task<List<WallCellResponse>> LoadCellsAsync(Guid propertyId, Guid wallId)
    {
        var wall = await _db.Walls.AsNoTracking().AsSplitQuery()
            .Include(w => w.LaserGrid)
            .Include(w => w.Cells).ThenInclude(c => c.Corners)
            .Include(w => w.Cells).ThenInclude(c => c.Squares).ThenInclude(s => s.GridSquare)
            .FirstOrDefaultAsync(w => w.Id == wallId && w.Camera.PropertyId == propertyId);
        if (wall == null)
        {
            throw new ApiException(404, "Wall not found");
        }
        return CopyToResponses(wall.Cells, wall.LaserGrid?.SquareSizeMeters ?? 0);
    }

    // Is this wall ready to be used? Worked out when asked, nothing is stored.
    public async Task<WallValidationResponse> ValidateAsync(Guid userId, string role, Guid propertyId, Guid wallId)
    {
        if (!await _access.CanSeePropertyAsync(userId, role, propertyId))
        {
            throw new ApiException(404, "Property not found");
        }

        var wall = await _db.Walls
            .Include(w => w.Cells).ThenInclude(c => c.Squares)
            .FirstOrDefaultAsync(w => w.Id == wallId && w.Camera.PropertyId == propertyId);
        if (wall == null)
        {
            throw new ApiException(404, "Wall not found");
        }

        var problems = new List<string>();

        if (wall.Cells.Count == 0)
        {
            problems.Add("The wall has no cells");
        }
        if (wall.LaserGridId == null)
        {
            problems.Add("No laser grid is selected for this wall");
        }
        if (wall.CameraGridRow == null)
        {
            problems.Add("The camera position on the laser grid is not set");
        }

        foreach (var cell in wall.Cells.OrderBy(c => c.Position))
        {
            if (cell.Squares.Count == 0)
            {
                problems.Add($"Cell {cell.Label} has no laser route");
            }
        }

        var result = new WallValidationResponse();
        result.Status = "Invalid";
        if (problems.Count == 0)
        {
            result.Status = "Valid";
        }
        result.Problems = problems;
        return result;
    }

    // ---- helpers ----

    private async Task CheckOwnsAsync(Guid adminId, Guid propertyId)
    {
        if (!await _access.OwnsPropertyAsync(adminId, propertyId))
        {
            throw new ApiException(404, "Property not found");
        }
    }

    private void CheckCells(List<WallCellRequest> cells)
    {
        var labels = new List<string>();
        foreach (var cell in cells)
        {
            if (cell == null || string.IsNullOrWhiteSpace(cell.Label))
            {
                throw new ApiException(400, "Every cell needs a label");
            }

            var label = cell.Label.Trim();
            if (labels.Contains(label, StringComparer.OrdinalIgnoreCase))
            {
                throw new ApiException(400, $"Duplicate cell label '{label}'");
            }
            labels.Add(label);

            if (!ValidPoint(cell.TopLeft) || !ValidPoint(cell.BottomLeft) ||
                !ValidPoint(cell.TopRight) || !ValidPoint(cell.BottomRight))
            {
                throw new ApiException(400, $"Cell '{label}': every corner must be [x, y] with values from 0 to 1");
            }
        }
    }

    private bool ValidPoint(double[]? point)
    {
        return point != null && point.Length == 2
            && point[0] >= 0 && point[0] <= 1
            && point[1] >= 0 && point[1] <= 1;
    }

    // Public so WallService can reuse it when it returns a wall with its cells.
    // squareSizeMeters is the size of the wall's laser grid (0 when no grid is chosen yet).
    public List<WallCellResponse> CopyToResponses(IEnumerable<WallCell> cells, double squareSizeMeters)
    {
        var list = new List<WallCellResponse>();
        double start = 0;

        foreach (var c in cells.OrderBy(c => c.Position))
        {
            var corners = c.GetCorners();
            var route = new List<GridSquareDto>();
            foreach (var square in c.Squares.OrderBy(s => s.Order))
            {
                var routeSquare = new GridSquareDto();
                routeSquare.Row = square.GridSquare.Row;
                routeSquare.Col = square.GridSquare.Col;
                route.Add(routeSquare);
            }

            var response = new WallCellResponse();
            response.Id = c.Id;
            response.Label = c.Label;
            response.Position = c.Position;
            response.LengthMeters = c.LengthMeters;
            response.StartMeters = start;
            response.EndMeters = start + c.LengthMeters;
            response.TopLeft = corners[0];
            response.BottomLeft = corners[1];
            response.TopRight = corners[2];
            response.BottomRight = corners[3];
            response.Route = route;
            response.LaserCoverageMeters = route.Count * squareSizeMeters;
            list.Add(response);
            start += c.LengthMeters;
        }

        return list;
    }
}
