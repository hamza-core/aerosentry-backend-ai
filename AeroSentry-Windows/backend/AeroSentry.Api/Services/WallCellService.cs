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

        var wall = await _db.Walls
            .Include(w => w.LaserGrid)
            .Include(w => w.Cells).ThenInclude(c => c.Squares)
            .FirstOrDefaultAsync(w => w.Id == wallId && w.PropertyId == propertyId);
        if (wall == null)
        {
            throw new ApiException(404, "Wall not found");
        }

        CheckCells(cells);

        var labelsToKeep = new List<string>();
        for (var i = 0; i < cells.Count; i++)
        {
            var request = cells[i];
            var label = request.Label.Trim();
            labelsToKeep.Add(label);

            var cell = wall.Cells.FirstOrDefault(c => c.Label.Equals(label, StringComparison.OrdinalIgnoreCase));
            if (cell == null)
            {
                // No Id here on purpose: EF would think a cell with an id already exists and try to UPDATE it.
                // Without an id, EF creates one and INSERTs.
                cell = new WallCell { WallId = wall.Id };
                wall.Cells.Add(cell);
            }

            cell.Label = label;
            cell.Position = i;
            cell.LengthMeters = request.LengthMeters;

            // Order of the corners: top-left, bottom-left, top-right, bottom-right.
            double[][] corners = { request.TopLeft, request.BottomLeft, request.TopRight, request.BottomRight };
            cell.CornersJson = JsonSerializer.Serialize(corners);
        }

        var removed = wall.Cells
            .Where(c => !labelsToKeep.Contains(c.Label, StringComparer.OrdinalIgnoreCase))
            .ToList();
        foreach (var cell in removed)
        {
            // Old alerts and detection events keep the cell's label as text, but must not point at a cell that is gone.
            var oldAlerts = await _db.Alerts.Where(a => a.CellId == cell.Id).ToListAsync();
            foreach (var alert in oldAlerts)
            {
                alert.CellId = null;
            }
            var oldEvents = await _db.DetectionEvents.Where(e => e.CellId == cell.Id).ToListAsync();
            foreach (var detection in oldEvents)
            {
                detection.CellId = null;
            }

            wall.Cells.Remove(cell);
            _db.WallCells.Remove(cell);   // its route squares go with it (cascade)
        }

        await _db.SaveChangesAsync();

        double squareSize = 0;
        if (wall.LaserGrid != null)
        {
            squareSize = wall.LaserGrid.SquareSizeMeters;
        }
        return CopyToResponses(wall.Cells, squareSize);
    }

    public async Task<WallCellResponse> SetRouteAsync(
        Guid adminId, Guid propertyId, Guid wallId, Guid cellId, List<GridSquareDto> squares)
    {
        await CheckOwnsAsync(adminId, propertyId);

        var wall = await _db.Walls
            .Include(w => w.LaserGrid)
            .Include(w => w.Cells)
            .FirstOrDefaultAsync(w => w.Id == wallId && w.PropertyId == propertyId);
        if (wall == null)
        {
            throw new ApiException(404, "Wall not found");
        }

        var cell = wall.Cells.FirstOrDefault(c => c.Id == cellId);
        if (cell == null)
        {
            throw new ApiException(404, "Cell not found");
        }

        var grid = wall.LaserGrid;
        if (grid == null)
        {
            throw new ApiException(400, "Select a laser grid for this wall first");
        }

        await CheckRouteAsync(grid, cellId, squares);

        // Replace the old route: delete, then insert, in one transaction (all or nothing). Two steps because a square
        // that stays in the route would otherwise hit the unique index while its old row still exists.
        await using var transaction = await _db.Database.BeginTransactionAsync();
        await _db.WallCellSquares.Where(s => s.WallCellId == cellId).ExecuteDeleteAsync();

        for (var i = 0; i < squares.Count; i++)
        {
            _db.WallCellSquares.Add(new WallCellSquare
            {
                WallCellId = cellId,
                LaserGridId = grid.Id,
                Order = i,
                Row = squares[i].Row,
                Col = squares[i].Col
            });
        }
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();

        await _db.Entry(cell).Collection(c => c.Squares).LoadAsync();
        return CopyToResponses(wall.Cells, grid.SquareSizeMeters).First(r => r.Id == cellId);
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
            .FirstOrDefaultAsync(w => w.Id == wallId && w.PropertyId == propertyId);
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

    private async Task CheckRouteAsync(LaserGrid grid, Guid cellId, List<GridSquareDto> squares)
    {
        // Safety check: an empty item in the list, like [null].
        if (squares.Any(s => s == null))
        {
            throw new ApiException(400, "Every square needs a row and a col");
        }

        foreach (var square in squares)
        {
            if (square.Row >= grid.Rows || square.Col >= grid.Columns)
            {
                throw new ApiException(400,
                    $"Square ({square.Row},{square.Col}) is outside the {grid.Rows} x {grid.Columns} laser grid");
            }
        }

        var seen = new List<string>();
        foreach (var square in squares)
        {
            var key = $"{square.Row},{square.Col}";
            if (seen.Contains(key))
            {
                throw new ApiException(400, "A square appears twice in this route");
            }
            seen.Add(key);
        }

        // A square may belong to only one cell, on any wall that uses this grid.
        var taken = await _db.WallCellSquares
            .Include(s => s.WallCell).ThenInclude(c => c.Wall)
            .AsNoTracking()
            .Where(s => s.LaserGridId == grid.Id && s.WallCellId != cellId)
            .ToListAsync();

        foreach (var other in taken)
        {
            if (squares.Any(s => s.Row == other.Row && s.Col == other.Col))
            {
                throw new ApiException(409,
                    $"Square ({other.Row},{other.Col}) is already linked to cell {other.WallCell.Label} of {other.WallCell.Wall.Name}");
            }
        }
    }

    // Public so WallService can reuse it when it returns a wall with its cells.
    // squareSizeMeters is the size of the wall's laser grid (0 when no grid is chosen yet).
    public List<WallCellResponse> CopyToResponses(IEnumerable<WallCell> cells, double squareSizeMeters)
    {
        var list = new List<WallCellResponse>();
        double start = 0;

        foreach (var c in cells.OrderBy(c => c.Position))
        {
            var corners = JsonSerializer.Deserialize<double[][]>(c.CornersJson)!;
            var route = new List<GridSquareDto>();
            foreach (var square in c.Squares.OrderBy(s => s.Order))
            {
                var routeSquare = new GridSquareDto();
                routeSquare.Row = square.Row;
                routeSquare.Col = square.Col;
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
