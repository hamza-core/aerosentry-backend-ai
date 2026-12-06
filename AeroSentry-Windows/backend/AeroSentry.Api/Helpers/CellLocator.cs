using System.Text.Json;
using AeroSentry.Api.Models;

namespace AeroSentry.Api.Helpers;

// Decides which wall cell a point is in. The point is a person's foot point:
// the bottom-centre of the bounding box the ML service reports.
public static class CellLocator
{
    // A person box is [left, top, right, bottom]. On the Apple graphics chip the person finder sometimes returns a box that is
    // inside out (left of the right edge or top below the bottom, or no size at all). Its "feet" are then in a wrong place,
    // so such a box must not choose a cell. The model still gets its own input unchanged: it was trained with these boxes.
    public static bool IsUsableBox(double[] box)
    {
        return box != null && box.Length == 4 && box[0] < box[2] && box[1] < box[3];
    }

    // Which cell does a point belong to? Two steps, plain geometry only:
    //   1. The first cell (in wall order) whose DRAWN shape contains the point.
    //   2. Otherwise by WALL SECTION. A cell stands for a stretch of the wall, but it is often drawn only where the laser
    //      grid is (for example above the wall) while the person's feet are lower, on the wall or the ground. So the cell's
    //      left and right sides are extended up and down, and the section the point lies in wins. Nothing extra is drawn or
    //      stored: the apps keep showing the cells exactly as they were drawn.
    // Null = the point is past the ends of every section.
    public static WallCell? Find(IEnumerable<WallCell> cells, double x, double y)
    {
        var ordered = cells.OrderBy(c => c.Position).ToList();

        // Step 1: inside a drawn cell
        foreach (var cell in ordered)
        {
            var c = ReadCorners(cell);
            // Walk around the edge: top-left -> top-right -> bottom-right -> bottom-left.
            double[][] polygon = { c[0], c[2], c[3], c[1] };

            if (OnEdge(polygon, x, y) || Contains(polygon, x, y))
            {
                return cell;
            }
        }

        // Step 2: the best wall section. "Best" = the smallest distance outside it (0 = inside), then the cell drawn nearest
        // in height (cells drawn one above another share a section), then the one whose middle is nearest.
        // On an exact tie the earlier cell wins.
        WallCell? best = null;
        double bestOutside = 0, bestHeightGap = 0, bestFromMiddle = 0;

        foreach (var cell in ordered)
        {
            var c = ReadCorners(cell);
            double left, right;
            if (!TryGetSection(c, y, out left, out right))
            {
                continue;
            }

            var outside = Math.Max(0, Math.Max(left - x, x - right));
            if (outside > SectionGap)
            {
                continue;
            }

            var highest = Math.Min(Math.Min(c[0][1], c[1][1]), Math.Min(c[2][1], c[3][1]));
            var lowest = Math.Max(Math.Max(c[0][1], c[1][1]), Math.Max(c[2][1], c[3][1]));
            var heightGap = Math.Max(0, Math.Max(highest - y, y - lowest));
            var fromMiddle = Math.Abs(x - (left + right) / 2);

            var isBetter = best == null
                || outside < bestOutside
                || (outside == bestOutside && heightGap < bestHeightGap)
                || (outside == bestOutside && heightGap == bestHeightGap && fromMiddle < bestFromMiddle);
            if (isBetter)
            {
                best = cell;
                bestOutside = outside;
                bestHeightGap = heightGap;
                bestFromMiddle = fromMiddle;
            }
        }

        return best;
    }

    // Stored order of the corners: top-left, bottom-left, top-right, bottom-right.
    private static double[][] ReadCorners(WallCell cell)
    {
        return JsonSerializer.Deserialize<double[][]>(cell.CornersJson)!;
    }

    // Cells tapped by hand rarely meet exactly. This much outside a section (2% of the picture's width) still counts.
    private const double SectionGap = 0.02;

    // The left and right limit of a cell's section at height y. False when the cell cannot be extended there
    // (a side cannot be extended, or the two lines have crossed).
    private static bool TryGetSection(double[][] c, double y, out double left, out double right)
    {
        right = 0;
        return TryGetSide(c[0], c[1], y, out left) && TryGetSide(c[2], c[3], y, out right) && left < right;
    }

    // Where the straight line through a side's two corners is at height y. A side that runs more sideways than up and down
    // (a wall going away from the camera can look like that) cannot be extended up and down: false.
    private static bool TryGetSide(double[] top, double[] bottom, double y, out double x)
    {
        var dx = bottom[0] - top[0];
        var dy = bottom[1] - top[1];
        if (Math.Abs(dx) < Math.Abs(dy))
        {
            x = top[0] + dx * (y - top[1]) / dy;
            return true;
        }
        x = 0;
        return false;
    }

    // How close to a cell's edge still counts as inside: half a percent of the picture.
    private const double EdgeTolerance = 0.005;

    // Is the point on the cell's border? This matters: when a person's feet reach the bottom of the picture their box ends at
    // exactly y = 1.0, on the edge of a cell drawn down to the border, and ray casting (below) calls such a point outside.
    // Where two cells share an edge, the first cell in wall order wins.
    private static bool OnEdge(double[][] polygon, double x, double y)
    {
        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
        {
            double ax = polygon[j][0], ay = polygon[j][1];
            double dx = polygon[i][0] - ax, dy = polygon[i][1] - ay;
            var length = dx * dx + dy * dy;
            // The nearest point of this edge, then the distance to it.
            double t = 0;
            if (length != 0)
            {
                t = Math.Clamp(((x - ax) * dx + (y - ay) * dy) / length, 0, 1);
            }
            double px = x - (ax + t * dx), py = y - (ay + t * dy);
            if (px * px + py * py <= EdgeTolerance * EdgeTolerance)
                return true;
        }
        return false;
    }

    // Ray casting: shoot a line to the right of the point and count how many polygon edges it crosses.
    // An odd count means the point is inside.
    private static bool Contains(double[][] polygon, double x, double y)
    {
        var inside = false;
        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
        {
            double xi = polygon[i][0], yi = polygon[i][1];
            double xj = polygon[j][0], yj = polygon[j][1];

            var edgeCrossesRow = (yi > y) != (yj > y);
            if (edgeCrossesRow && x < (xj - xi) * (y - yi) / (yj - yi) + xi)
                inside = !inside;
        }
        return inside;
    }
}
