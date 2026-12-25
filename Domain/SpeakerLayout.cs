using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SoundCalcs.Domain
{
    /// <summary>How a suggested layout places its speakers.</summary>
    public enum LayoutPattern
    {
        /// <summary>Rows and columns in the ceiling.</summary>
        CeilingGrid,
        /// <summary>One row along a long wall.</summary>
        OneWall,
        /// <summary>Along both long walls, taking turns.</summary>
        Alternating,
        /// <summary>Along both long walls, facing each other.</summary>
        BothWalls
    }

    /// <summary>One rectangular part of a room and the speakers' grid in it.</summary>
    public class LayoutBlock
    {
        public int Columns { get; set; }
        public int Rows { get; set; }

        /// <summary>Distance between neighbouring speakers along each direction, m (the part's size where there is only one).</summary>
        public double SpacingX { get; set; }
        public double SpacingY { get; set; }
    }

    /// <summary>What "Suggest layout" proposed for one room, kept with the area it made.</summary>
    public class SuggestedRoom
    {
        /// <summary>A point in the room (rooms are found from the walls at every run, see <see cref="RoomSettings"/>).</summary>
        public double AnchorX { get; set; }
        public double AnchorY { get; set; }

        public int SpeakerCount { get; set; }

        /// <summary>"3 × 2 speakers, 3.2 × 3.0 m apart"; empty when nothing could be placed.</summary>
        public string Layout { get; set; } = "";

        /// <summary>Whether the room met the criteria when the layout was made.</summary>
        public bool Met { get; set; }

        /// <summary>What is in the way of the targets, or what else would do; empty = nothing to say.</summary>
        public string Note { get; set; } = "";

        public SuggestedRoom Clone() => (SuggestedRoom)MemberwiseClone();
    }

    /// <summary>One way to place speakers in a room: positions, aims and how they are spaced.</summary>
    public class SpeakerLayout
    {
        public LayoutPattern Pattern { get; set; }
        public List<Vec3> Positions { get; set; } = new List<Vec3>();

        /// <summary>Horizontal direction into the room for wall speakers, straight down for ceiling speakers; as <see cref="Positions"/>.</summary>
        public List<Vec3> Facings { get; set; } = new List<Vec3>();
        public List<LayoutBlock> Blocks { get; set; } = new List<LayoutBlock>();

        /// <summary>
        /// False when some grid positions fell outside the room (or no wall was there), or speakers were moved off a wall
        /// or to even out the parts' grids.
        /// </summary>
        public bool IsRegular { get; set; } = true;

        public int Count => Positions.Count;

        /// <summary>"3 × 2 speakers, 3.2 × 3.0 m apart".</summary>
        public string Describe()
        {
            string M(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);
            if (Pattern == LayoutPattern.CeilingGrid)
            {
                if (Count == 1) return "1 speaker in the middle";
                if (Blocks.Count > 1 || !IsRegular)
                    return $"{Count} speakers, up to {M(Positions.Max(p => Positions.Where(q => q != p).Min(q => (p - q).Length)))} m apart";
                LayoutBlock b = Blocks[0];
                if (b.Rows == 1) return $"{Count} speakers in a row, {M(b.SpacingX)} m apart";
                if (b.Columns == 1) return $"{Count} speakers in a row, {M(b.SpacingY)} m apart";
                return $"{b.Columns} × {b.Rows} speakers, {M(b.SpacingX)} × {M(b.SpacingY)} m apart";
            }
            if (Count == 1) return "1 speaker on a wall";
            string apart = Blocks.Count > 1 || !IsRegular || Blocks[0].Columns == 1 ? "" : $", {M(Blocks[0].SpacingX)} m apart";
            switch (Pattern)
            {
                case LayoutPattern.OneWall: return $"{Count} speakers on one long wall{apart}";
                case LayoutPattern.Alternating: return $"{Count} speakers on the two long walls in turn{apart}";
                default: return $"{Count} speakers on the two long walls, facing each other{apart}";
            }
        }
    }

    /// <summary>
    /// The layouts worth trying in a room, from the fewest speakers to the most. A room is cut into rectangles first
    /// (an L-shaped one into two); in each the speakers stand on a grid with half a spacing to the walls, so every
    /// speaker covers an equal piece of the floor.
    /// </summary>
    public static class SpeakerLayouts
    {
        /// <summary>Speakers are not put closer together than this: it brings more sources, not more coverage.</summary>
        public const double MinSpacingM = 1.5;

        /// <summary>
        /// A ceiling speaker whose place in the grid is closer than this to a wall line or a column (free-standing walls,
        /// slanted walls) is moved away from it.
        /// </summary>
        public const double WallClearanceM = 0.5;

        /// <summary>Where moving does not help (a narrow place), this much is enough.</summary>
        public const double LeastClearanceM = 0.3;

        /// <summary>A wall speaker's centre is this far in front of the wall's face.</summary>
        const double InFrontOfWallM = 0.05;

        /// <summary>A part of a room at least this full of floor counts as a rectangle.</summary>
        const double RectangularFill = 0.9;

        /// <param name="wallSegments">The walls, free-standing ones too: ceiling speakers keep away from them, wall speakers are put in front of their face.</param>
        /// <param name="heightM">Height of the speakers above the floor.</param>
        /// <param name="maxCount">Layouts with more speakers are left out.</param>
        public static List<SpeakerLayout> ForRoom(RoomPolygon room, IEnumerable<WallSegment2D> wallSegments, bool onWalls,
            double heightM, int maxCount = 200)
        {
            var frame = new Frame(room);
            List<Part> parts = Split(room, frame);
            if (parts.Count == 0) return new List<SpeakerLayout>();
            double z = room.FloorElevationM + heightM;
            List<WallSegment2D> walls = (wallSegments ?? Enumerable.Empty<WallSegment2D>()).ToList();
            List<(Vec2, Vec2)> edges = Edges(room).Concat(walls.Select(w => (w.Start, w.End))).ToList();
            List<Vec2> floor = onWalls ? new List<Vec2>() : FloorPoints(room, frame);

            var layouts = onWalls
                ? WallLayouts(room, frame, parts, walls, z)
                : Spacings(parts.SelectMany(p => new[] { p.Width, p.Depth })).Select(s => CeilingGrid(room, frame, parts, edges, floor, s, z)).ToList();
            if (!onWalls && layouts.All(l => l.Count != 1)) layouts = new[] { OneInTheMiddle(room, z) }.Concat(layouts);

            var result = new List<SpeakerLayout>();
            var seen = new HashSet<string>();
            foreach (SpeakerLayout l in layouts)
            {
                if (l.Count == 0 || l.Count > maxCount) continue;
                string key = string.Join(";", l.Positions.Select(p => p.X.ToString("F2") + "," + p.Y.ToString("F2")).OrderBy(k => k, StringComparer.Ordinal));
                if (seen.Add(key)) result.Add(l);
            }
            return result.OrderBy(l => l.Count).ToList();
        }

        /// <summary>
        /// Every spacing at which some part gets one more row or column, widest first: between two of these the
        /// layout stays the same.
        /// </summary>
        static List<double> Spacings(IEnumerable<double> lengths)
        {
            var all = new List<double>();
            foreach (double length in lengths)
            {
                all.Add(Math.Max(length, MinSpacingM));
                for (int n = 2; length / n >= MinSpacingM; n++) all.Add(length / n);
            }
            var result = new List<double>();
            foreach (double s in all.OrderByDescending(s => s))
                if (result.Count == 0 || result[result.Count - 1] - s > 1e-3) result.Add(s);
            return result;
        }

        static int CountFor(double length, double spacing) => Math.Max(1, (int)Math.Ceiling(length / spacing - 1e-3));

        static Vec3 At(Vec2 p, double z) => new Vec3(Math.Round(p.X, 2), Math.Round(p.Y, 2), z);

        static SpeakerLayout CeilingGrid(RoomPolygon room, Frame frame, List<Part> parts, List<(Vec2, Vec2)> edges, List<Vec2> floor, double spacing, double z)
        {
            var layout = new SpeakerLayout { Pattern = LayoutPattern.CeilingGrid };
            var places = new List<Vec2>();
            foreach (Part p in parts)
            {
                int nx = CountFor(p.Width, spacing), ny = CountFor(p.Depth, spacing);
                double sx = p.Width / nx, sy = p.Depth / ny;
                layout.Blocks.Add(new LayoutBlock { Columns = nx, Rows = ny, SpacingX = sx, SpacingY = sy });
                for (int j = 0; j < ny; j++)
                    for (int i = 0; i < nx; i++)
                    {
                        Vec2 at = frame.ToWorld(p.X0 + (i + 0.5) * sx, p.Y0 + (j + 0.5) * sy);
                        Vec2? clear = AwayFromWalls(room, edges, at);
                        if (clear == null || Vec2.Distance(clear.Value, at) > 0.05) layout.IsRegular = false;
                        if (clear != null) places.Add(clear.Value);
                    }
            }
            if ((parts.Count > 1 || !layout.IsRegular) && EvenOut(room, edges, floor, places, spacing)) layout.IsRegular = false;
            foreach (Vec2 p in places) { layout.Positions.Add(At(p, z)); layout.Facings.Add(new Vec3(0, 0, -1)); }
            return layout;
        }

        /// <summary>
        /// Each part of a room has a grid of its own, so two speakers can stand side by side where a narrow part meets
        /// a wide one, and a part whose middle is a shaft or a closed room has none. Makes one speaker of the first and
        /// gives the second the one it lacks. True when something changed.
        /// </summary>
        static bool EvenOut(RoomPolygon room, List<(Vec2 A, Vec2 B)> edges, List<Vec2> floor, List<Vec2> places, double spacing)
        {
            bool changed = false;
            int NearestPlace(Vec2 p)
            {
                int best = -1;
                double d = double.MaxValue;
                for (int i = 0; i < places.Count; i++)
                {
                    double x = (places[i] - p).LengthSquared;
                    if (x < d) { d = x; best = i; }
                }
                return best;
            }

            // Within a grid neighbours are always more than half a spacing apart
            var kept = new HashSet<(Vec2, Vec2)>();
            while (true)
            {
                (int I, int J, double D) pair = (-1, -1, spacing * 0.5);
                for (int i = 0; i < places.Count; i++)
                    for (int j = i + 1; j < places.Count; j++)
                    {
                        double d = Vec2.Distance(places[i], places[j]);
                        if (d < pair.D && !kept.Contains((places[i], places[j])) && !edges.Any(e => Cross(places[i], places[j], e.A, e.B))) pair = (i, j, d);
                    }
                if (pair.I < 0) break;
                Vec2 a = places[pair.I], b = places[pair.J];
                var theirs = floor.Where(p => { int n = NearestPlace(p); return n == pair.I || n == pair.J; }).ToList();
                Vec2? middle = theirs.Count == 0 ? null : AwayFromWalls(room, edges, Centre(theirs)) ?? AwayFromWalls(room, edges, (a + b) * 0.5);
                if (middle == null) { kept.Add((a, b)); continue; }
                places.RemoveAt(pair.J);
                places[pair.I] = middle.Value;
                changed = true;
            }

            // The corners of a grid's squares are 0.7 of a spacing away from their speaker
            double reach = spacing * 0.8, share = floor.Count == 0 ? 0 : room.EffectiveAreaM2 / floor.Count;
            List<Vec2> without = floor.Where(p => places.Count == 0 || Vec2.Distance(places[NearestPlace(p)], p) > reach).ToList();
            while (without.Count > 0)
            {
                // Without a place to be far from: the floor point nearest to the middle. The middle itself need not be
                // near any floor (a bent room, or a narrow one of which the middle has been looked at already)
                Vec2 middle = Centre(without);
                Vec2 far = places.Count == 0 ? without.OrderBy(p => Vec2.Distance(p, middle)).First()
                    : without.OrderByDescending(p => Vec2.Distance(places[NearestPlace(p)], p)).First();
                List<Vec2> group = without.Where(p => Vec2.Distance(p, far) <= spacing * 0.7).ToList();
                without = without.Except(group).ToList();
                if (group.Count * share < spacing * spacing / 4 && places.Count > 0) continue;   // a corner
                Vec2 centre = Centre(group);
                Vec2? at = AwayFromWalls(room, edges, centre) ?? AwayFromWalls(room, edges, group.OrderBy(p => Vec2.Distance(p, centre)).First());
                if (at == null || (places.Count > 0 && Vec2.Distance(places[NearestPlace(at.Value)], at.Value) < spacing * 0.5)) continue;
                places.Add(at.Value);
                without = without.Where(p => Vec2.Distance(p, at.Value) > reach).ToList();
                changed = true;
            }
            return changed;
        }

        static Vec2 Centre(List<Vec2> points) => new Vec2(points.Average(p => p.X), points.Average(p => p.Y));

        static bool Cross(Vec2 a, Vec2 b, Vec2 c, Vec2 d)
        {
            double Side(Vec2 p, Vec2 q, Vec2 r) => Vec2.Cross(q - p, r - p);
            return Side(a, b, c) * Side(a, b, d) < 0 && Side(c, d, a) * Side(c, d, b) < 0;
        }

        /// <summary>About 1500 points spread evenly over the floor.</summary>
        static List<Vec2> FloorPoints(RoomPolygon room, Frame frame)
        {
            var local = room.Vertices.Select(frame.ToLocal).ToList();
            var points = new List<Vec2>();
            if (local.Count < 3) return points;
            double step = Math.Max(0.1, Math.Sqrt(room.EffectiveAreaM2 / 1500));
            double x1 = local.Max(p => p.X), y1 = local.Max(p => p.Y);
            for (double x = local.Min(p => p.X) + step / 2; x < x1; x += step)
                for (double y = local.Min(p => p.Y) + step / 2; y < y1; y += step)
                {
                    Vec2 p = frame.ToWorld(x, y);
                    if (room.ContainsPoint(p)) points.Add(p);
                }
            return points;
        }

        /// <summary>The place itself, or one just far enough from the walls; null outside the room and in a column.</summary>
        static Vec2? AwayFromWalls(RoomPolygon room, List<(Vec2 A, Vec2 B)> edges, Vec2 place)
        {
            if (!room.ContainsPoint(place)) return null;
            Vec2 at = place;
            // Moving away from one wall can bring it to another, so a few times
            for (int k = 0; k < 4; k++)
            {
                (Vec2 near, double distance, Vec2 along) = Nearest(edges, at);
                if (distance >= WallClearanceM - 1e-6) return room.ContainsPoint(at) ? at : (Vec2?)null;
                Vec2 away = distance > 1e-6 ? (at - near) * (1 / distance) : new Vec2(-along.Y, along.X);
                at = near + away * WallClearanceM;
            }
            return Nearest(edges, place).Distance >= LeastClearanceM ? place : (Vec2?)null;
        }

        /// <summary>The nearest point on any of the lines, and that line's direction.</summary>
        static (Vec2 Point, double Distance, Vec2 Along) Nearest(List<(Vec2 A, Vec2 B)> edges, Vec2 p)
        {
            var best = (Point: p, Distance: double.MaxValue, Along: new Vec2(1, 0));
            foreach (var (a, b) in edges)
            {
                Vec2 q = NearestOn(p, a, b);
                double d = Vec2.Distance(p, q);
                if (d < best.Distance) best = (q, d, (b - a).Length > 1e-9 ? (b - a) * (1 / (b - a).Length) : new Vec2(1, 0));
            }
            return best;
        }

        static IEnumerable<(Vec2, Vec2)> Edges(RoomPolygon room) =>
            room.Rings().SelectMany(ring => ring.Select((a, i) => (a, ring[(i + 1) % ring.Count])));

        /// <summary>One speaker as far from the walls as it gets: a small L-shaped room does not need one per part.</summary>
        static SpeakerLayout OneInTheMiddle(RoomPolygon room, double z)
        {
            var layout = new SpeakerLayout { Pattern = LayoutPattern.CeilingGrid };
            foreach (Vec2 p in room.InteriorPoints(1)) { layout.Positions.Add(At(p, z)); layout.Facings.Add(new Vec3(0, 0, -1)); }
            return layout;
        }

        static IEnumerable<SpeakerLayout> WallLayouts(RoomPolygon room, Frame frame, List<Part> parts, List<WallSegment2D> walls, double z)
        {
            foreach (double spacing in Spacings(parts.Select(p => Math.Max(p.Width, p.Depth))))
                foreach (LayoutPattern pattern in new[] { LayoutPattern.OneWall, LayoutPattern.Alternating, LayoutPattern.BothWalls })
                {
                    var layout = new SpeakerLayout { Pattern = pattern };
                    foreach (Part p in parts) AddAlongWalls(layout, room, frame, p, walls, spacing, z);
                    yield return layout;
                }
        }

        static void AddAlongWalls(SpeakerLayout layout, RoomPolygon room, Frame frame, Part p, List<WallSegment2D> walls, double spacing, double z)
        {
            bool alongX = p.Width >= p.Depth;
            double length = alongX ? p.Width : p.Depth, across = alongX ? p.Depth : p.Width;
            int n = CountFor(length, spacing);
            double step = length / n;
            layout.Blocks.Add(new LayoutBlock { Columns = n, Rows = 1, SpacingX = step, SpacingY = across });

            (Vec3 At, Vec3 Facing)? Place(int i, int side)
            {
                double along = (alongX ? p.X0 : p.Y0) + (i + 0.5) * step, mid = (alongX ? p.Y0 : p.X0) + across / 2;
                Vec2 from = alongX ? frame.ToWorld(along, mid) : frame.ToWorld(mid, along);
                Vec2 outward = (alongX ? frame.Y : frame.X) * (side == 0 ? -1 : 1);
                return OnWall(room, walls, from, outward, across / 2, z);
            }

            var sides = new[] { 0, 1 }.Select(side => Enumerable.Range(0, n).Select(i => Place(i, side)).ToList()).ToList();
            var chosen = new List<(Vec3 At, Vec3 Facing)?>();
            switch (layout.Pattern)
            {
                case LayoutPattern.OneWall:
                    chosen.AddRange(sides[1].Count(s => s != null) > sides[0].Count(s => s != null) ? sides[1] : sides[0]);
                    break;
                case LayoutPattern.Alternating:
                    for (int i = 0; i < n; i++) chosen.Add(sides[i % 2][i]);
                    break;
                default:
                    chosen.AddRange(sides[0]);
                    chosen.AddRange(sides[1]);
                    break;
            }
            foreach (var s in chosen)
            {
                if (s == null) { layout.IsRegular = false; continue; }
                layout.Positions.Add(s.Value.At);
                layout.Facings.Add(s.Value.Facing);
            }
        }

        /// <summary>The place on the wall reached from <paramref name="from"/>, or null when the room goes on there (an opening into its other part).</summary>
        static (Vec3 At, Vec3 Facing)? OnWall(RoomPolygon room, List<WallSegment2D> walls, Vec2 from, Vec2 outward, double expected, double z)
        {
            if (!room.ContainsPoint(from)) return null;
            double hit = double.MaxValue;
            foreach (List<Vec2> ring in room.Rings())
                for (int i = 0; i < ring.Count; i++)
                {
                    Vec2 a = ring[i], e = ring[(i + 1) % ring.Count] - a;
                    double d = Vec2.Cross(outward, e);
                    if (Math.Abs(d) < 1e-9) continue;
                    double t = Vec2.Cross(a - from, e) / d, u = Vec2.Cross(a - from, outward) / d;
                    if (t > 1e-6 && u >= -1e-9 && u <= 1 + 1e-9) hit = Math.Min(hit, t);
                }
            if (hit > expected + 0.5) return null;

            // The room's outline runs along the wall lines; the speaker hangs in front of the wall's face
            Vec2 onLine = from + outward * hit;
            double half = walls.Where(w => PointSegmentDistance(onLine, w.Start, w.End) < 0.15 + w.ThicknessM / 2)
                .Select(w => Math.Max(w.ThicknessM / 2, 0.05)).DefaultIfEmpty(0.05).Max();
            Vec2 at = from + outward * Math.Max(0, hit - half - InFrontOfWallM);
            return (At(at, z), new Vec3(-outward.X, -outward.Y, 0));
        }

        // ---- Cutting a room into rectangles ----

        /// <summary>The direction most of the room's walls run in (or stand across), as a unit vector.</summary>
        public static Vec2 WallDirection(RoomPolygon room) => new Frame(room).X;

        /// <summary>Axes along the room's walls (the direction most of the outline runs in).</summary>
        class Frame
        {
            public Vec2 X { get; }
            public Vec2 Y { get; }

            public Frame(RoomPolygon room)
            {
                // The outline's directions modulo 90°, weighted by length: the sum of the angles times four
                double c = 0, s = 0;
                for (int i = 0; i < room.Vertices.Count; i++)
                {
                    Vec2 e = room.Vertices[(i + 1) % room.Vertices.Count] - room.Vertices[i];
                    double angle = 4 * Math.Atan2(e.Y, e.X);
                    c += e.Length * Math.Cos(angle);
                    s += e.Length * Math.Sin(angle);
                }
                double a = Math.Abs(c) + Math.Abs(s) < 1e-9 ? 0 : Math.Atan2(s, c) / 4;
                X = new Vec2(Math.Cos(a), Math.Sin(a));
                Y = new Vec2(-Math.Sin(a), Math.Cos(a));
            }

            public Vec2 ToWorld(double x, double y) => X * x + Y * y;
            public Vec2 ToLocal(Vec2 p) => new Vec2(Vec2.Dot(p, X), Vec2.Dot(p, Y));
        }

        class Part
        {
            public double X0, Y0, Width, Depth;
            public double Area => Width * Depth;
        }

        static List<Part> Split(RoomPolygon room, Frame frame)
        {
            var local = room.Vertices.Select(frame.ToLocal).ToList();
            if (local.Count < 3) return new List<Part>();
            double x0 = local.Min(p => p.X), y0 = local.Min(p => p.Y), w = local.Max(p => p.X) - x0, h = local.Max(p => p.Y) - y0;
            if (w < 0.01 || h < 0.01) return new List<Part>();
            int nx = Math.Max(4, Math.Min(400, (int)Math.Ceiling(w / 0.1))), ny = Math.Max(4, Math.Min(400, (int)Math.Ceiling(h / 0.1)));
            double dx = w / nx, dy = h / ny;
            var floor = new bool[nx, ny];
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                    floor[i, j] = room.ContainsPoint(frame.ToWorld(x0 + (i + 0.5) * dx, y0 + (j + 0.5) * dy));

            var cells = new List<Box>();
            Cut(floor, new Box { X0 = 0, Y0 = 0, X1 = nx - 1, Y1 = ny - 1 }, 6, cells);
            var parts = cells.Select(b => new Part
            {
                X0 = x0 + b.X0 * dx, Y0 = y0 + b.Y0 * dy, Width = (b.X1 - b.X0 + 1) * dx, Depth = (b.Y1 - b.Y0 + 1) * dy
            }).OrderByDescending(p => p.Area).ToList();
            // A niche or a door recess needs no speaker of its own
            return parts.Where((p, i) => i == 0 || (Math.Min(p.Width, p.Depth) >= 1.0 && p.Area >= 2.0)).ToList();
        }

        /// <summary>A range of raster cells, ends included.</summary>
        struct Box
        {
            public int X0, Y0, X1, Y1;
            public int Size => (X1 - X0 + 1) * (Y1 - Y0 + 1);
        }

        static void Cut(bool[,] floor, Box box, int depth, List<Box> result)
        {
            if (!Shrink(floor, box, out Box b, out int filled)) return;
            if (depth == 0 || filled >= RectangularFill * b.Size) { result.Add(b); return; }

            // The straight cut that leaves the two halves with the least empty space around their floor
            int best = int.MaxValue;
            Box first = b, second = b;
            void Try(Box p, Box q)
            {
                int size = (Shrink(floor, p, out Box ps, out _) ? ps.Size : 0) + (Shrink(floor, q, out Box qs, out _) ? qs.Size : 0);
                if (size < best) { best = size; first = p; second = q; }
            }
            // Coarse steps on long sides: a cut a few centimetres off changes nothing
            int stepX = Math.Max(1, (b.X1 - b.X0) / 80), stepY = Math.Max(1, (b.Y1 - b.Y0) / 80);
            for (int x = b.X0; x < b.X1; x += stepX)
                Try(new Box { X0 = b.X0, X1 = x, Y0 = b.Y0, Y1 = b.Y1 }, new Box { X0 = x + 1, X1 = b.X1, Y0 = b.Y0, Y1 = b.Y1 });
            for (int y = b.Y0; y < b.Y1; y += stepY)
                Try(new Box { X0 = b.X0, X1 = b.X1, Y0 = b.Y0, Y1 = y }, new Box { X0 = b.X0, X1 = b.X1, Y0 = y + 1, Y1 = b.Y1 });
            if (best > 0.93 * b.Size) { result.Add(b); return; }   // round, slanted, or with columns: no cut helps
            Cut(floor, first, depth - 1, result);
            Cut(floor, second, depth - 1, result);
        }

        /// <summary>The smallest box around the floor inside <paramref name="box"/>; false when there is none.</summary>
        static bool Shrink(bool[,] floor, Box box, out Box tight, out int filled)
        {
            tight = new Box { X0 = int.MaxValue, Y0 = int.MaxValue, X1 = -1, Y1 = -1 };
            filled = 0;
            for (int i = box.X0; i <= box.X1; i++)
                for (int j = box.Y0; j <= box.Y1; j++)
                {
                    if (!floor[i, j]) continue;
                    filled++;
                    if (i < tight.X0) tight.X0 = i;
                    if (i > tight.X1) tight.X1 = i;
                    if (j < tight.Y0) tight.Y0 = j;
                    if (j > tight.Y1) tight.Y1 = j;
                }
            return filled > 0;
        }

        static double PointSegmentDistance(Vec2 p, Vec2 a, Vec2 b) => Vec2.Distance(p, NearestOn(p, a, b));

        static Vec2 NearestOn(Vec2 p, Vec2 a, Vec2 b)
        {
            Vec2 ab = b - a;
            double len2 = ab.LengthSquared;
            double t = len2 > 1e-18 ? Math.Max(0, Math.Min(1, Vec2.Dot(p - a, ab) / len2)) : 0;
            return a + ab * t;
        }
    }
}
