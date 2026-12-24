using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace SoundCalcs.Domain
{
    /// <summary>
    /// Detects closed room polygons from a set of 2D wall segments, as the faces of the planar graph they form:
    ///   1. Merge duplicated (overlapping collinear) walls: shared walls drawn once per room; bridge joints up to
    ///      <see cref="SlotGapM"/> between collinear walls (panel joints)
    ///   2. Close corners and T junctions: a wall end that stops short of (or overshoots) a crossing wall by up
    ///      to <see cref="CornerReachM"/> is moved onto it. Never toward a parallel wall, so door gaps stay open
    ///   3. Split the walls where they cross, merge coincident nodes (exact coordinates are kept)
    ///   4. Drop dangling ends (free-standing wall parts that enclose nothing)
    ///   5. Walk every half-edge once, turning to the next edge clockwise: inner faces come out counter-clockwise
    ///      (rooms), the outer boundary of each connected group of walls clockwise (dropped, or a hole when it
    ///      lies inside a room of another group: a free-standing closet)
    /// </summary>
    public class RoomDetector
    {
        /// <summary>How far a wall end may be moved onto a crossing wall to close a corner or T junction.</summary>
        public const double CornerReachM = 0.3;

        /// <summary>Walls closer than this are the same wall (duplicates); nodes closer than this are one node.</summary>
        private const double MergeToleranceM = 0.005;

        /// <summary>Gaps up to this wide between collinear walls are joints, not openings, and are closed.</summary>
        public const double SlotGapM = 0.1;

        /// <summary>
        /// Gaps bridged when the walls' outline doesn't close by itself, tried smallest first: wall layers whose
        /// centrelines end side by side, a missing panel, an entrance or a glass front that wasn't detected.
        /// </summary>
        private static readonly double[] OutlineGapsM = { 0.5, 1, 2, 4 };

        /// <summary>
        /// Wider gaps (a glass front that wasn't detected), tried after <see cref="OutlineGapsM"/>. These are bridged
        /// from loose wall ends first: a wall that stops shows where the outer wall is missing, while the corners of
        /// a notch or a courtyard are closed and must not be joined across it.
        /// </summary>
        private static readonly double[] WideOutlineGapsM = { 6, 8, 12, 16, 24, 32 };

        /// <summary>A loose wall end is joined to the wall that continues on its line up to this far away.</summary>
        private const double StraightGapM = 32;

        /// <summary>How far beside its line that wall may end (wall layers side by side).</summary>
        private const double StraightOffsetM = 0.5;

        /// <summary>Walls sticking out of the outline up to this far (wing walls) don't widen it.</summary>
        private const double MaxWingWallM = 2.0;

        /// <summary>Wall layers side by side, this far apart at most, have no room between them.</summary>
        private const double MaxWallLayersM = 0.6;

        private const double MinRoomAreaM2 = 1.0;     // Ignore tiny slivers

        /// <summary>Faces narrower than this (2·area/perimeter) are the gap inside a double wall, not a room.</summary>
        private const double MinRoomWidthM = 0.4;

        /// <summary>
        /// Detect room polygons from wall segments.
        /// </summary>
        public static List<RoomPolygon> DetectRooms(List<WallSegment2D> walls, double floorElevationM) =>
            DetectRooms(walls, floorElevationM, out _);

        /// <param name="tooSmall">
        /// What the walls close off that is no room: the inside of a column, the gap in a double wall, a narrow shaft.
        /// </param>
        public static List<RoomPolygon> DetectRooms(List<WallSegment2D> walls, double floorElevationM, out List<RoomPolygon> tooSmall)
        {
            tooSmall = new List<RoomPolygon>();
            if (walls == null || walls.Count < 3)
            {
                Debug.WriteLine("[SoundCalcs] Not enough walls for room detection.");
                return new List<RoomPolygon>();
            }
            Faces(Prepare(walls), out List<List<Vec2>> inner, out List<List<Vec2>> outer, out int nodeCount);

            var rooms = new List<RoomPolygon>();
            foreach (List<Vec2> ring in inner)
            {
                double area = SignedArea(ring);
                double perimeter = 0;
                for (int i = 0; i < ring.Count; i++) perimeter += Vec2.Distance(ring[i], ring[(i + 1) % ring.Count]);
                if (area < MinRoomAreaM2 || 2 * area / perimeter < MinRoomWidthM)
                {
                    tooSmall.Add(new RoomPolygon { Vertices = ring, FloorElevationM = floorElevationM });
                    continue;
                }
                rooms.Add(new RoomPolygon { Vertices = ring, FloorElevationM = floorElevationM });
            }

            // A group of walls standing free inside a room (its outer boundary inside that room's outline) is a
            // hole in it: the smallest room around it
            foreach (List<Vec2> boundary in outer)
            {
                Vec2 probe = boundary[0];
                RoomPolygon host = rooms
                    .Where(r => !r.Vertices.Contains(probe) && r.ContainsPoint(probe))
                    .OrderBy(r => Math.Abs(r.SignedArea))
                    .FirstOrDefault();
                if (host != null && Math.Abs(SignedArea(boundary)) >= MinRoomAreaM2 * 0.25)
                    host.Holes.Add(boundary.AsEnumerable().Reverse().ToList());
            }

            // Smallest first, so a point is found in the innermost room; numbered in that order
            rooms = rooms.OrderBy(r => r.Area).ToList();
            for (int i = 0; i < rooms.Count; i++) rooms[i].Name = $"Room {i + 1}";
            Debug.WriteLine($"[SoundCalcs] Detected {rooms.Count} rooms from {walls.Count} walls ({nodeCount} nodes).");
            return rooms;
        }

        /// <summary>
        /// The outline of the walls when they close around all of themselves (the outer boundary of the closed
        /// wall cycles, counter-clockwise; concave for an L-shaped building), or null when they don't even with
        /// openings of <see cref="WideOutlineGapsM"/> bridged (the caller's convex hull fits better). When the walls
        /// don't close by themselves, the smallest gap that closes them is bridged, and walls that continue on their
        /// own line across an opening are joined however wide it is up to <see cref="StraightGapM"/>. The bridges
        /// shape the outline only: the gaps stay open for the rooms and the sound.
        /// </summary>
        public static List<Vec2> OuterOutline(List<WallSegment2D> walls, double toleranceM = CornerReachM)
        {
            if (walls == null || walls.Count < 3) return null;
            List<Seg> segs = Prepare(walls);
            List<Vec2> outline = ClosedOutline(walls, segs, null, 0, toleranceM);
            if (outline != null) return outline;

            List<Seg> straight = StraightBridges(segs);
            List<Seg> bridges = Bridges(segs, OutlineGapsM.Last(), false);
            for (int i = 0; outline == null && i < OutlineGapsM.Length; i++)
                outline = ClosedOutline(walls, segs.Concat(straight), bridges, OutlineGapsM[i],
                    Math.Max(toleranceM, Math.Min(OutlineGapsM[i], MaxWingWallM)));
            if (outline != null) return outline;

            bridges = Bridges(segs, WideOutlineGapsM.Last(), false);
            List<Seg> fromLooseEnds = Bridges(segs, WideOutlineGapsM.Last(), true);
            for (int i = 0; outline == null && i < WideOutlineGapsM.Length; i++)
                outline = ClosedOutline(walls, segs.Concat(straight), fromLooseEnds, WideOutlineGapsM[i], MaxWingWallM)
                    ?? ClosedOutline(walls, segs.Concat(straight), bridges, WideOutlineGapsM[i], MaxWingWallM);
            return outline;
        }

        /// <summary>
        /// The largest outer boundary of the walls with gaps up to <paramref name="gapM"/> bridged, or null when
        /// a wall end lies more than <paramref name="toleranceM"/> outside it, or the bridged outline leaves out the
        /// rooms behind more than that of an outer wall. Null <paramref name="bridges"/>: the walls as they are.
        /// </summary>
        private static List<Vec2> ClosedOutline(List<WallSegment2D> walls, IEnumerable<Seg> segs, List<Seg> bridges, double gapM,
            double toleranceM)
        {
            if (bridges != null) segs = segs.Concat(bridges.Where(b => b.Length <= gapM));
            Faces(segs.ToList(), out _, out List<List<Vec2>> outer, out _);
            List<Vec2> outline = outer.OrderByDescending(o => Math.Abs(SignedArea(o))).FirstOrDefault();
            if (outline == null || Math.Abs(SignedArea(outline)) < MinRoomAreaM2) return null;
            outline = outline.AsEnumerable().Reverse().ToList();   // counter-clockwise
            var poly = new RoomPolygon { Vertices = outline };
            if (bridges != null && WallOnlyLengthM(poly) > toleranceM) return null;
            foreach (WallSegment2D w in walls)
                foreach (Vec2 p in new[] { w.Start, w.End })
                {
                    if (poly.ContainsPoint(p)) continue;
                    double d = double.MaxValue;
                    for (int i = 0; i < outline.Count; i++)
                        d = Math.Min(d, PointSegmentDistance(p, outline[i], outline[(i + 1) % outline.Count]));
                    if (d > toleranceM) return null;
                }
            return outline;
        }

        /// <summary>
        /// Length of the outer walls (single, or in layers side by side) that <paramref name="outline"/> runs along on
        /// both sides: the rooms behind them were left out because a wider opening let the outline in.
        /// </summary>
        private static double WallOnlyLengthM(RoomPolygon outline)
        {
            const double stepM = 0.5;
            double length = 0;
            for (int i = 0; i < outline.Vertices.Count; i++)
            {
                Vec2 a = outline.Vertices[i], b = outline.Vertices[(i + 1) % outline.Vertices.Count];
                double len = Vec2.Distance(a, b);
                if (len < 1e-6) continue;
                Vec2 d = (b - a) * (1 / len), inward = new Vec2(-d.Y, d.X) * MaxWallLayersM;
                int n = (int)Math.Ceiling(len / stepM);
                for (int k = 0; k < n; k++)
                    if (!outline.ContainsPoint(a + d * ((k + 0.5) * len / n) + inward)) length += len / n;
            }
            return length / 2;
        }

        /// <summary>
        /// The faces of the wall graph: inner faces counter-clockwise (rooms), outer boundaries of each connected
        /// group of walls clockwise.
        /// </summary>
        private static void Faces(List<Seg> segs, out List<List<Vec2>> inner, out List<List<Vec2>> outer, out int nodeCount)
        {
            // Planar graph: split at crossings, merge coincident nodes
            var nodes = new List<Vec2>();
            var nodeGrid = new Dictionary<(long, long), List<int>>();
            int Node(Vec2 p)
            {
                long cx = (long)Math.Floor(p.X / MergeToleranceM), cy = (long)Math.Floor(p.Y / MergeToleranceM);
                for (long dx = -1; dx <= 1; dx++)
                    for (long dy = -1; dy <= 1; dy++)
                        if (nodeGrid.TryGetValue((cx + dx, cy + dy), out var list))
                            foreach (int i in list)
                                if (Vec2.Distance(nodes[i], p) < MergeToleranceM) return i;
                nodes.Add(p);
                if (!nodeGrid.TryGetValue((cx, cy), out var cell)) nodeGrid[(cx, cy)] = cell = new List<int>();
                cell.Add(nodes.Count - 1);
                return nodes.Count - 1;
            }

            var adjacency = new Dictionary<int, HashSet<int>>();
            void Edge(int a, int b)
            {
                if (a == b) return;
                if (!adjacency.TryGetValue(a, out var la)) adjacency[a] = la = new HashSet<int>();
                if (!adjacency.TryGetValue(b, out var lb)) adjacency[b] = lb = new HashSet<int>();
                la.Add(b);
                lb.Add(a);
            }

            foreach (List<Vec2> piece in SplitAtCrossings(segs))
                for (int i = 0; i < piece.Count - 1; i++)
                    Edge(Node(piece[i]), Node(piece[i + 1]));

            // Dangling ends enclose nothing
            var queue = new Queue<int>(adjacency.Where(kv => kv.Value.Count <= 1).Select(kv => kv.Key));
            while (queue.Count > 0)
            {
                int n = queue.Dequeue();
                if (!adjacency.TryGetValue(n, out var nb) || nb.Count > 1) continue;
                foreach (int m in nb)
                {
                    adjacency[m].Remove(n);
                    if (adjacency[m].Count <= 1) queue.Enqueue(m);
                }
                adjacency.Remove(n);
            }

            // Neighbours of each node sorted counter-clockwise by angle
            var sorted = new Dictionary<int, List<int>>();
            foreach (var kv in adjacency)
            {
                Vec2 c = nodes[kv.Key];
                sorted[kv.Key] = kv.Value.OrderBy(m => Math.Atan2(nodes[m].Y - c.Y, nodes[m].X - c.X)).ToList();
            }

            // Faces: each half-edge u→v continues v→w with w the neighbour of v just clockwise of u
            var used = new HashSet<(int, int)>();
            inner = new List<List<Vec2>>();
            outer = new List<List<Vec2>>();
            foreach (var kv in sorted)
                foreach (int to in kv.Value)
                {
                    if (used.Contains((kv.Key, to))) continue;
                    var ring = new List<Vec2>();
                    int u = kv.Key, v = to;
                    for (int guard = 0; guard <= 4 * nodes.Count + 4 && used.Add((u, v)); guard++)
                    {
                        ring.Add(nodes[u]);
                        List<int> around = sorted[v];
                        int at = around.IndexOf(u);
                        int w = around[(at - 1 + around.Count) % around.Count];
                        u = v;
                        v = w;
                    }
                    if (ring.Count < 3) continue;
                    double area = SignedArea(ring);
                    if (area > 0) inner.Add(ring); else outer.Add(ring);
                }
            nodeCount = nodes.Count;
        }

        /// <summary>The walls with duplicates merged and corners closed.</summary>
        private static List<Seg> Prepare(List<WallSegment2D> walls)
        {
            var segs = walls.Where(w => w != null && Vec2.Distance(w.Start, w.End) > 0.01)
                .Select(w => new Seg { A = w.Start, B = w.End }).ToList();
            MergeDuplicates(segs);
            CloseJunctions(segs);
            return segs;
        }

        private class Seg
        {
            public Vec2 A, B;
            public Vec2 Dir => (B - A).Normalized();
            public double Length => Vec2.Distance(A, B);
        }

        private static double SignedArea(List<Vec2> ring)
        {
            double a = 0;
            for (int i = 0; i < ring.Count; i++) a += Vec2.Cross(ring[i], ring[(i + 1) % ring.Count]);
            return a / 2;
        }

        /// <summary>Overlapping collinear walls (a shared wall drawn once for each room) become one.</summary>
        private static void MergeDuplicates(List<Seg> segs)
        {
            double cosTol = Math.Cos(0.5 * Math.PI / 180);
            bool merged = true;
            while (merged)
            {
                merged = false;
                for (int i = 0; i < segs.Count && !merged; i++)
                    for (int j = i + 1; j < segs.Count && !merged; j++)
                    {
                        Seg a = segs[i], b = segs[j];
                        Vec2 d = a.Dir;
                        if (Math.Abs(Vec2.Dot(d, b.Dir)) < cosTol) continue;
                        if (Math.Abs(Vec2.Cross(d, b.A - a.A)) > MergeToleranceM || Math.Abs(Vec2.Cross(d, b.B - a.A)) > MergeToleranceM) continue;
                        double b0 = Vec2.Dot(b.A - a.A, d), b1 = Vec2.Dot(b.B - a.A, d);
                        double lo = Math.Min(b0, b1), hi = Math.Max(b0, b1);
                        // Touching end to end is fine; a joint a few cm wide between collinear pieces (glass panels,
                        // a wall drawn in parts) is bridged: it would join the rooms either side. Door gaps are wider.
                        double gap = Math.Max(lo - a.Length, -hi);
                        if (gap > SlotGapM || (gap > -MergeToleranceM && gap <= MergeToleranceM)) continue;
                        double s0 = Math.Min(0, lo), s1 = Math.Max(a.Length, hi);
                        segs[i] = new Seg { A = a.A + d * s0, B = a.A + d * s1 };
                        segs.RemoveAt(j);
                        merged = true;
                    }
            }
        }

        /// <summary>
        /// Moves wall ends onto crossing walls they stop short of or overshoot by up to <see cref="CornerReachM"/>
        /// (detail lines and IFC centrelines rarely meet exactly). Only toward walls at 20° or more: ends of
        /// collinear walls facing each other across a door gap are left alone.
        /// </summary>
        private static void CloseJunctions(List<Seg> segs)
        {
            double sinMin = Math.Sin(20 * Math.PI / 180);
            var moves = new List<(Seg S, bool AtB, Vec2 To)>();
            foreach (Seg s in segs)
            {
                double len = s.Length;
                Vec2 d = s.Dir;
                foreach (bool atB in new[] { false, true })
                {
                    Vec2 end = atB ? s.B : s.A;
                    // Already on another wall
                    if (segs.Any(o => !ReferenceEquals(o, s) && PointSegmentDistance(end, o.A, o.B) < MergeToleranceM)) continue;
                    double best = double.MaxValue;
                    Vec2 bestPt = end;
                    foreach (Seg t in segs)
                    {
                        if (ReferenceEquals(s, t)) continue;
                        Vec2 dt = t.Dir;
                        double cross = Vec2.Cross(d, dt);
                        if (Math.Abs(cross) < sinMin) continue;
                        Vec2 w = t.A - s.A;
                        double a = Vec2.Cross(w, dt) / cross;          // along s from A
                        double b = Vec2.Cross(w, d) / cross;           // along t from its A
                        double ext = atB ? a - len : -a;               // + beyond the end, − overshoot
                        if (ext < -Math.Min(CornerReachM, len / 2) || ext > CornerReachM) continue;
                        if (b < -CornerReachM || b > t.Length + CornerReachM) continue;
                        if (Math.Abs(ext) < Math.Abs(best)) { best = ext; bestPt = s.A + d * a; }
                    }
                    if (best < double.MaxValue && Math.Abs(best) > 1e-9) moves.Add((s, atB, bestPt));
                }
            }
            foreach (var m in moves)
            {
                if (m.AtB) m.S.B = m.To; else m.S.A = m.To;
            }
        }

        /// <summary>
        /// Straight pieces from each wall end to the walls within <paramref name="maxM"/> of it (their nearest point
        /// and their ends), where no other wall stands in between.
        /// </summary>
        private static List<Seg> Bridges(List<Seg> segs, double maxM, bool looseEndsOnly)
        {
            const double freeM = 0.02;   // left out at each end of a bridge when looking for walls in between
            var ends = new List<Vec2>();
            foreach (Seg s in segs)
                foreach (Vec2 p in new[] { s.A, s.B })
                    if ((!looseEndsOnly || IsLoose(segs, s, p)) && !ends.Any(e => Vec2.Distance(e, p) < MergeToleranceM)) ends.Add(p);

            var bridges = new List<Seg>();
            var done = new HashSet<(Vec2, Vec2)>();   // two ends see each other: one bridge
            foreach (Vec2 end in ends)
            {
                List<Seg> near = segs.Where(t => PointSegmentDistance(end, t.A, t.B) <= maxM).ToList();
                foreach (Seg t in near)
                {
                    Vec2 nearest = NearestOnSegment(end, t.A, t.B);
                    if (Vec2.Distance(end, nearest) < MergeToleranceM) continue;   // they already meet
                    foreach (Vec2 to in new[] { nearest, t.A, t.B })
                    {
                        double len = Vec2.Distance(end, to);
                        if (len > maxM || done.Contains((end, to)) || done.Contains((to, end))) continue;
                        if (len > 2 * freeM)
                        {
                            Vec2 step = (to - end) * (freeM / len);
                            Vec2 a = end + step, b = to - step;
                            if (near.Any(w => SegmentsMeet(a, b, w.A, w.B))) continue;
                        }
                        done.Add((end, to));
                        bridges.Add(new Seg { A = end, B = to });
                    }
                }
            }
            return bridges;
        }

        /// <summary>Whether no other wall touches this end of <paramref name="wall"/>.</summary>
        private static bool IsLoose(List<Seg> segs, Seg wall, Vec2 end) =>
            !segs.Any(o => !ReferenceEquals(o, wall) && PointSegmentDistance(end, o.A, o.B) < MergeToleranceM);

        /// <summary>
        /// From each loose wall end straight on to the first wall on its line: a wall that stops and continues
        /// further on is one wall with an opening, however wide, so the outline runs along it and not around the
        /// rooms behind it. Shortest first: an end that a wall round the corner was joined to is not joined further
        /// on, across a courtyard.
        /// </summary>
        private static List<Seg> StraightBridges(List<Seg> segs)
        {
            double sinMin = Math.Sin(20 * Math.PI / 180);
            var found = new List<Seg>();
            foreach (Seg s in segs)
                foreach (bool atB in new[] { false, true })
                {
                    Vec2 end = atB ? s.B : s.A;
                    if (!IsLoose(segs, s, end)) continue;
                    Vec2 d = atB ? s.Dir : s.Dir * -1.0;
                    double best = StraightGapM;
                    Vec2? to = null;
                    foreach (Seg t in segs)
                    {
                        if (ReferenceEquals(s, t)) continue;
                        foreach (Vec2 p in new[] { t.A, t.B })
                        {
                            double along = Vec2.Dot(p - end, d);
                            if (along <= MergeToleranceM || along >= best || Math.Abs(Vec2.Cross(d, p - end)) > StraightOffsetM) continue;
                            best = along;
                            to = p;
                        }
                        Vec2 dt = t.Dir;
                        double cross = Vec2.Cross(d, dt);
                        if (Math.Abs(cross) < sinMin) continue;
                        double a = Vec2.Cross(t.A - end, dt) / cross, b = Vec2.Cross(t.A - end, d) / cross;
                        if (b < 0 || b > t.Length || a <= MergeToleranceM || a >= best) continue;
                        best = a;
                        to = end + d * a;
                    }
                    if (to.HasValue && !HasWallAlongside(segs, end, to.Value)) found.Add(new Seg { A = end, B = to.Value });
                }

            var bridges = new List<Seg>();
            foreach (Seg b in found.OrderBy(b => b.Length))
                if (!bridges.Any(o => Vec2.Distance(o.B, b.A) < MergeToleranceM && Math.Abs(Vec2.Cross(o.Dir, b.Dir)) > sinMin))
                    bridges.Add(b);
            return bridges;
        }

        /// <summary>
        /// Whether walls run beside at least half of the stretch from a to b, within 1 m: one layer of a double wall
        /// ends there while the other goes on, so there is no opening.
        /// </summary>
        private static bool HasWallAlongside(List<Seg> segs, Vec2 a, Vec2 b)
        {
            const double besideM = 1.0;
            double len = Vec2.Distance(a, b), cosTol = Math.Cos(10 * Math.PI / 180);
            Vec2 d = (b - a).Normalized();
            var covered = new List<(double lo, double hi)>();
            foreach (Seg w in segs)
            {
                if (Math.Abs(Vec2.Dot(w.Dir, d)) < cosTol) continue;
                if (Math.Abs(Vec2.Cross(d, w.A - a)) > besideM || Math.Abs(Vec2.Cross(d, w.B - a)) > besideM) continue;
                double s = Vec2.Dot(w.A - a, d), e = Vec2.Dot(w.B - a, d);
                double lo = Math.Max(0, Math.Min(s, e)), hi = Math.Min(len, Math.Max(s, e));
                if (hi > lo) covered.Add((lo, hi));
            }
            return MergeAndSumIntervals(covered) >= 0.5 * len;
        }

        /// <summary>True when the segments cross or come within <see cref="MergeToleranceM"/> of each other.</summary>
        private static bool SegmentsMeet(Vec2 a, Vec2 b, Vec2 c, Vec2 d)
        {
            if (FarApart(a, b, c, d)) return false;
            double ca = Vec2.Cross(d - c, a - c), cb = Vec2.Cross(d - c, b - c);
            double cc = Vec2.Cross(b - a, c - a), cd = Vec2.Cross(b - a, d - a);
            if (ca * cb < 0 && cc * cd < 0) return true;
            return PointSegmentDistance(a, c, d) < MergeToleranceM || PointSegmentDistance(b, c, d) < MergeToleranceM
                || PointSegmentDistance(c, a, b) < MergeToleranceM || PointSegmentDistance(d, a, b) < MergeToleranceM;
        }

        /// <summary>Whether the segments' bounding boxes don't meet: the usual case, and quick to tell.</summary>
        private static bool FarApart(Vec2 a, Vec2 b, Vec2 c, Vec2 d)
        {
            const double tol = MergeToleranceM;
            return Math.Max(a.X, b.X) < Math.Min(c.X, d.X) - tol || Math.Max(c.X, d.X) < Math.Min(a.X, b.X) - tol ||
                Math.Max(a.Y, b.Y) < Math.Min(c.Y, d.Y) - tol || Math.Max(c.Y, d.Y) < Math.Min(a.Y, b.Y) - tol;
        }

        /// <summary>Each wall as a polyline through the points where other walls cross or touch it.</summary>
        private static List<List<Vec2>> SplitAtCrossings(List<Seg> segs)
        {
            var cuts = segs.Select(s => new List<double> { 0, 1 }).ToList();
            for (int i = 0; i < segs.Count; i++)
                for (int j = i + 1; j < segs.Count; j++)
                {
                    Seg a = segs[i], b = segs[j];
                    if (FarApart(a.A, a.B, b.A, b.B)) continue;
                    Vec2 da = a.B - a.A, db = b.B - b.A;
                    double cross = Vec2.Cross(da, db);
                    if (Math.Abs(cross) < 1e-12)
                    {
                        // Collinear walls touching: an end of one on the other
                        AddCutIfOn(cuts[i], a, b.A); AddCutIfOn(cuts[i], a, b.B);
                        AddCutIfOn(cuts[j], b, a.A); AddCutIfOn(cuts[j], b, a.B);
                        continue;
                    }
                    Vec2 w = b.A - a.A;
                    double t = Vec2.Cross(w, db) / cross, u = Vec2.Cross(w, da) / cross;
                    double ea = MergeToleranceM / Math.Max(da.Length, 1e-9), eb = MergeToleranceM / Math.Max(db.Length, 1e-9);
                    if (t < -ea || t > 1 + ea || u < -eb || u > 1 + eb) continue;
                    cuts[i].Add(Math.Max(0, Math.Min(1, t)));
                    cuts[j].Add(Math.Max(0, Math.Min(1, u)));
                }
            var result = new List<List<Vec2>>();
            for (int i = 0; i < segs.Count; i++)
            {
                Seg s = segs[i];
                result.Add(cuts[i].Distinct().OrderBy(t => t).Select(t => s.A + (s.B - s.A) * t).ToList());
            }
            return result;
        }

        private static double PointSegmentDistance(Vec2 p, Vec2 a, Vec2 b) => Vec2.Distance(p, NearestOnSegment(p, a, b));

        private static Vec2 NearestOnSegment(Vec2 p, Vec2 a, Vec2 b)
        {
            Vec2 ab = b - a;
            double len2 = ab.LengthSquared;
            double t = len2 > 1e-18 ? Math.Max(0, Math.Min(1, Vec2.Dot(p - a, ab) / len2)) : 0;
            return a + ab * t;
        }

        private static void AddCutIfOn(List<double> cuts, Seg s, Vec2 p)
        {
            Vec2 d = s.B - s.A;
            double len2 = d.LengthSquared;
            if (len2 < 1e-18) return;
            double t = Vec2.Dot(p - s.A, d) / len2;
            if (t > 0 && t < 1 && PointSegmentDistance(p, s.A, s.B) < MergeToleranceM) cuts.Add(t);
        }

        // ========================= Speaker Matching =========================

        /// <summary>
        /// Mark rooms that contain at least one speaker position.
        /// </summary>
        public static void MarkRoomsWithSpeakers(
            List<RoomPolygon> rooms,
            List<Vec3> speakerPositions)
        {
            foreach (RoomPolygon room in rooms)
            {
                room.ContainsSpeaker = false;
                foreach (Vec3 pos in speakerPositions)
                {
                    if (room.ContainsSpeakerPosition(pos))
                    {
                        room.ContainsSpeaker = true;
                        break;
                    }
                }
            }

            int count = rooms.Count(r => r.ContainsSpeaker);
            Debug.WriteLine($"[SoundCalcs] {count} of {rooms.Count} rooms contain speakers.");
        }

        // ========================= Enclosure Ratio =========================

        /// <summary>
        /// For each room polygon, compute the fraction of its perimeter that is
        /// backed by actual wall segments. Sets <see cref="RoomPolygon.EnclosureRatio"/>
        /// and <see cref="RoomPolygon.WallCoverageM"/>.
        /// </summary>
        /// <param name="rooms">Detected room polygons.</param>
        /// <param name="walls">Original wall segments (not extended compute walls).</param>
        public static void ComputeEnclosureRatios(
            List<RoomPolygon> rooms,
            List<WallSegment2D> walls)
        {
            if (rooms == null || walls == null) return;

            foreach (var room in rooms)
            {
                if (room.Vertices.Count < 3) { room.EnclosureRatio = 0; continue; }

                List<(Vec2 Start, Vec2 End)> borders = room.Borders();
                double totalPerimeter = borders.Sum(b => Vec2.Distance(b.Start, b.End));
                double coveredLength = CoveredLength(borders, walls);

                room.WallCoverageM = coveredLength;
                room.EnclosureRatio = totalPerimeter > 0
                    ? Math.Min(coveredLength / totalPerimeter, 1.0)
                    : 0;

                // Update room name to reflect enclosure status
                string baseName = room.Name;
                // Strip any previous enclosure suffix
                int parenIdx = baseName.IndexOf(" (");
                if (parenIdx > 0) baseName = baseName.Substring(0, parenIdx);

                if (room.EnclosureRatio >= 0.85)
                    room.Name = $"{baseName} (enclosed)";
                else if (room.EnclosureRatio >= 0.40)
                    room.Name = $"{baseName} (partial {room.EnclosureRatio:P0})";
                else
                    room.Name = $"{baseName} (open)";

                Debug.WriteLine($"[SoundCalcs] {room.Name}: perimeter={totalPerimeter:F1}m, " +
                    $"wallCoverage={coveredLength:F1}m, enclosureRatio={room.EnclosureRatio:P0}");
            }
        }

        /// <summary>How much of a room's outline (<see cref="RoomPolygon.Borders"/>) wall lines run along, in meters.</summary>
        public static double CoveredLength(IEnumerable<(Vec2 Start, Vec2 End)> borders, List<WallSegment2D> walls)
        {
            const double perpTolerance = 0.30;  // Max perpendicular distance to count as "on edge"
            const double overlapTolerance = 0.15; // Tolerance for endpoint overlap
            double cosParallel = Math.Cos(10 * Math.PI / 180);

            double coveredLength = 0;
            foreach (var (edgeStart, edgeEnd) in borders)
            {
                double edgeLen = Vec2.Distance(edgeStart, edgeEnd);
                if (edgeLen < 1e-6) continue;

                Vec2 edgeDir = (edgeEnd - edgeStart).Normalized();
                Vec2 edgeNormal = new Vec2(-edgeDir.Y, edgeDir.X);

                // For this edge, find all wall segments that are collinear and overlapping.
                // Track covered intervals along the edge parameter [0, edgeLen].
                var intervals = new List<(double lo, double hi)>();
                foreach (var wall in walls)
                {
                    // Check perpendicular distance of both wall endpoints to the edge line
                    double perpStart = Math.Abs(Vec2.Dot(wall.Start - edgeStart, edgeNormal));
                    double perpEnd = Math.Abs(Vec2.Dot(wall.End - edgeStart, edgeNormal));

                    // The wall must run along the edge: both ends near its line, and roughly parallel
                    // (a wall crossing the edge, or touching it with one end, doesn't close it)
                    if (perpStart > perpTolerance || perpEnd > perpTolerance) continue;
                    Vec2 wd = wall.End - wall.Start;
                    if (wd.Length < 1e-9 || Math.Abs(Vec2.Dot(wd.Normalized(), edgeDir)) < cosParallel) continue;

                    // Project wall endpoints onto the edge direction
                    double tStart = Vec2.Dot(wall.Start - edgeStart, edgeDir);
                    double tEnd = Vec2.Dot(wall.End - edgeStart, edgeDir);

                    double lo = Math.Min(tStart, tEnd);
                    double hi = Math.Max(tStart, tEnd);

                    // Wall must have meaningful overlap with edge
                    double overlapLo = Math.Max(lo, -overlapTolerance);
                    double overlapHi = Math.Min(hi, edgeLen + overlapTolerance);

                    if (overlapHi - overlapLo > overlapTolerance)
                    {
                        intervals.Add((Math.Max(overlapLo, 0), Math.Min(overlapHi, edgeLen)));
                    }
                }

                // Merge overlapping intervals and sum covered length
                coveredLength += MergeAndSumIntervals(intervals);
            }
            return coveredLength;
        }

        /// <summary>
        /// Merge a list of (lo, hi) intervals and return the total covered length.
        /// </summary>
        private static double MergeAndSumIntervals(List<(double lo, double hi)> intervals)
        {
            if (intervals.Count == 0) return 0;

            intervals.Sort((a, b) => a.lo.CompareTo(b.lo));

            double total = 0;
            double curLo = intervals[0].lo;
            double curHi = intervals[0].hi;

            for (int i = 1; i < intervals.Count; i++)
            {
                if (intervals[i].lo <= curHi)
                {
                    curHi = Math.Max(curHi, intervals[i].hi);
                }
                else
                {
                    total += curHi - curLo;
                    curLo = intervals[i].lo;
                    curHi = intervals[i].hi;
                }
            }
            total += curHi - curLo;
            return total;
        }
    }
}
