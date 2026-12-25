using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SoundCalcs.Domain
{
    /// <summary>The tiles of a suspended ceiling in plan: a grid of equal rectangles. Metres, host coordinates.</summary>
    public class TileGrid
    {
        /// <summary>Tiles outside this are none: a joint, or a whole panel ceiling.</summary>
        public const double SmallestM = 0.2, LargestM = 3.0;

        // Picked corners are never exact; a tile is made in one of these sizes
        static readonly double[] UsualSizes = { 0.3, 0.6, 0.625, 0.9, 1.2, 1.25, 1.5, 1.8, 2.4 };
        const double PickedWithinM = 0.012;

        /// <summary>A corner of one tile.</summary>
        public Vec2 Corner { get; }

        /// <summary>Unit vector along the tiles' first side; the second side is a quarter turn counter-clockwise from it.</summary>
        public Vec2 Along { get; }
        public Vec2 Across => new Vec2(-Along.Y, Along.X);
        public double SizeAlong { get; }
        public double SizeAcross { get; }

        public TileGrid(Vec2 corner, Vec2 along, double sizeAlong, double sizeAcross)
        {
            Corner = corner;
            Along = along.Normalized();
            SizeAlong = sizeAlong;
            SizeAcross = sizeAcross;
        }

        /// <summary>How far the tiles are turned from the model's axes, −45…45 degrees.</summary>
        public double TurnDeg
        {
            get
            {
                double a = Math.Atan2(Along.Y, Along.X) * 180 / Math.PI;
                return a - 90 * Math.Round(a / 90);
            }
        }

        /// <summary>"0.6 × 0.6 m".</summary>
        public string SizeText => string.Format(CultureInfo.InvariantCulture, "{0:0.###} × {1:0.###} m", SizeAlong, SizeAcross);

        public Vec2 ToGrid(Vec2 p) => new Vec2(Vec2.Dot(p - Corner, Along), Vec2.Dot(p - Corner, Across));
        public Vec2 ToWorld(double along, double across) => Corner + Along * along + Across * across;
        public Vec2 Middle(int i, int j) => ToWorld((i + 0.5) * SizeAlong, (j + 0.5) * SizeAcross);

        /// <summary>
        /// The grid that lines are drawn in (a Revit ceiling's pattern): most neighbouring lines are the same distance apart, in
        /// two directions at a right angle. Null when they are not a grid of tiles.
        /// </summary>
        public static TileGrid FromLines(IEnumerable<(Vec2 A, Vec2 B)> lines)
        {
            var all = lines.Where(l => Vec2.Distance(l.A, l.B) > 0.01).ToList();
            if (all.Count < 4) return null;
            // The longest line gives the direction best
            (Vec2 A, Vec2 B) longest = all.OrderByDescending(l => Vec2.Distance(l.A, l.B)).First();
            Vec2 x = (longest.B - longest.A).Normalized(), y = new Vec2(-x.Y, x.X);
            bool Runs((Vec2 A, Vec2 B) l, Vec2 d) => Math.Abs(Vec2.Cross((l.B - l.A).Normalized(), d)) < 0.01;
            var rows = Spacing(all.Where(l => Runs(l, x)).Select(l => Vec2.Dot(l.A, y)));
            var columns = Spacing(all.Where(l => Runs(l, y)).Select(l => Vec2.Dot(l.A, x)));
            if (rows == null || columns == null) return null;
            return new TileGrid(x * columns.Value.At + y * rows.Value.At, x, columns.Value.Size, rows.Value.Size);
        }

        /// <summary>The distance most neighbours of these places have, and a place such a stretch starts at. Null when there is no such.</summary>
        static (double At, double Size)? Spacing(IEnumerable<double> places)
        {
            var at = new List<double>();
            foreach (double p in places.OrderBy(p => p))
                if (at.Count == 0 || p - at[at.Count - 1] > 0.005) at.Add(p);
            var gaps = Enumerable.Range(0, Math.Max(0, at.Count - 1)).Select(i => (At: at[i], Size: at[i + 1] - at[i])).ToList();
            if (gaps.Count == 0) return null;
            var most = gaps.Select(g => gaps.Where(o => Math.Abs(o.Size - g.Size) < 0.002).ToList()).OrderByDescending(s => s.Count).First();
            double size = most.Average(g => g.Size);
            if (most.Count * 2 <= gaps.Count && gaps.Count > 1 || size < SmallestM || size > LargestM) return null;
            return (most[0].At, size);
        }

        /// <summary>
        /// The grid of a tile whose opposite corners were clicked. Its sides run along the room's walls
        /// (<see cref="SpeakerLayouts.WallDirection"/>). Null (with the reason) when that cannot be a tile.
        /// </summary>
        public static TileGrid FromCorners(Vec2 a, Vec2 b, RoomPolygon room, out string problem)
        {
            Vec2 along = SpeakerLayouts.WallDirection(room), across = new Vec2(-along.Y, along.X);
            double u = Vec2.Dot(b - a, along), v = Vec2.Dot(b - a, across);
            double w = SizeFrom(Math.Abs(u)), h = SizeFrom(Math.Abs(v));
            problem = null;
            if (Math.Min(w, h) < SmallestM || Math.Max(w, h) > LargestM)
            {
                problem = string.Format(CultureInfo.InvariantCulture,
                    "That is no ceiling tile: {0:0.00} × {1:0.00} m along the walls. Click two opposite corners of one tile.", Math.Abs(u), Math.Abs(v));
                return null;
            }
            // The first corner is where the first click was, the size may have been rounded
            return new TileGrid(a - along * (u < 0 ? w : 0) - across * (v < 0 ? h : 0), along, w, h);
        }

        static double SizeFrom(double picked)
        {
            double usual = UsualSizes.OrderBy(s => Math.Abs(s - picked)).First();
            return Math.Abs(usual - picked) <= PickedWithinM ? usual : Math.Round(picked, 3);
        }
    }

    /// <summary>Something that takes up room in a ceiling (a luminaire, an air terminal): its box in plan, metres.</summary>
    public class CeilingItem
    {
        public Vec2 Min { get; set; }
        public Vec2 Max { get; set; }
    }

    /// <summary>Moves speakers into the middle of ceiling tiles.</summary>
    public static class CeilingTiles
    {
        /// <summary>A speaker is moved this far at most, or one and a half tiles where they are large.</summary>
        public const double MostMoveM = 1.0;

        /// <summary>Two things in neighbouring tiles may overlap this much in the model.</summary>
        const double OverlapM = 0.03;

        /// <summary>
        /// The middle of the nearest free tile for each of <paramref name="wanted"/>, or null where there is none near. A tile is free
        /// when it is a whole one inside the room and nothing of <paramref name="items"/> and no other of the speakers is in it.
        /// </summary>
        public static List<Vec2?> Align(IList<Vec2> wanted, TileGrid grid, RoomPolygon room, IEnumerable<CeilingItem> items)
        {
            var taken = new HashSet<(int, int)>();
            foreach (CeilingItem item in items ?? Enumerable.Empty<CeilingItem>()) taken.UnionWith(TilesUnder(item, grid));

            double reach = Math.Max(MostMoveM, 1.5 * Math.Max(grid.SizeAlong, grid.SizeAcross));
            var found = new List<Vec2?>();
            foreach (Vec2 p in wanted)
            {
                Vec2 g = grid.ToGrid(p);
                var near = new List<(int I, int J, double D)>();
                for (int i = (int)Math.Floor((g.X - reach) / grid.SizeAlong); i * grid.SizeAlong <= g.X + reach; i++)
                    for (int j = (int)Math.Floor((g.Y - reach) / grid.SizeAcross); j * grid.SizeAcross <= g.Y + reach; j++)
                    {
                        double d = Vec2.Distance(grid.Middle(i, j), p);
                        // Speakers in one row that stand between two rows of tiles must all go the same way: whole millimetres, then the place
                        if (d <= reach) near.Add((i, j, Math.Round(d, 3)));
                    }
                var free = near.OrderBy(t => t.D).ThenBy(t => t.J).ThenBy(t => t.I)
                    .Where(t => !taken.Contains((t.I, t.J)) && IsWholeTile(grid, t.I, t.J, room)).Take(1).ToList();
                if (free.Count == 0) { found.Add(null); continue; }
                taken.Add((free[0].I, free[0].J));
                found.Add(grid.Middle(free[0].I, free[0].J));
            }
            return found;
        }

        /// <summary>The room's outline runs along the walls' middles: a tile closer to it than half a wall is cut.</summary>
        static bool IsWholeTile(TileGrid grid, int i, int j, RoomPolygon room)
        {
            Vec2 middle = grid.Middle(i, j);
            if (!room.ContainsPoint(middle)) return false;
            if (room.DistanceToOutline(middle) < Math.Min(grid.SizeAlong, grid.SizeAcross) / 2 + 0.1) return false;
            return new[] { (0.02, 0.02), (0.98, 0.02), (0.98, 0.98), (0.02, 0.98) }
                .All(c => room.ContainsPoint(grid.ToWorld((i + c.Item1) * grid.SizeAlong, (j + c.Item2) * grid.SizeAcross)));
        }

        static IEnumerable<(int, int)> TilesUnder(CeilingItem item, TileGrid grid)
        {
            // A box along the model's axes is larger than a thing that is turned with the tiles: take that back
            double w = item.Max.X - item.Min.X, h = item.Max.Y - item.Min.Y;
            double c = Math.Abs(grid.Along.X), s = Math.Abs(grid.Along.Y), det = c * c - s * s;
            double u = Math.Abs(det) > 0.2 ? (w * c - h * s) / det : (w + h) / 2 / (c + s);
            double v = Math.Abs(det) > 0.2 ? (h * c - w * s) / det : (w + h) / 2 / (c + s);
            if (u <= 0 || v <= 0) { u = w; v = h; }      // it is not turned with them
            Vec2 middle = grid.ToGrid((item.Min + item.Max) * 0.5);
            double hu = Math.Max(0, u / 2 - OverlapM), hv = Math.Max(0, v / 2 - OverlapM);
            for (int i = (int)Math.Floor((middle.X - hu) / grid.SizeAlong); i * grid.SizeAlong <= middle.X + hu; i++)
                for (int j = (int)Math.Floor((middle.Y - hv) / grid.SizeAcross); j * grid.SizeAcross <= middle.Y + hv; j++)
                    yield return (i, j);
        }
    }
}
