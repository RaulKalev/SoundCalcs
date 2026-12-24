using System;
using System.Collections.Generic;
using System.Linq;

namespace SoundCalcs.Domain
{
    /// <summary>A straight edge of a wall's section, in plan (metres).</summary>
    public struct SectionEdge
    {
        public readonly Vec2 A;
        public readonly Vec2 B;

        public SectionEdge(Vec2 a, Vec2 b) { A = a; B = b; }
    }

    /// <summary>What a section says about one wall piece: where the wall's body is, and where there is none.</summary>
    public class SectionFit
    {
        /// <summary>False when no body was found along the piece.</summary>
        public bool HasBody { get; set; }
        /// <summary>Middle of the body beside the piece's line, positive to the left of its direction.</summary>
        public double OffsetM { get; set; }
        public double ThicknessM { get; set; }
        /// <summary>Stretches along the piece (metres from its start) with no body: openings.</summary>
        public List<(double Lo, double Hi)> Gaps { get; } = new List<(double Lo, double Hi)>();
    }

    /// <summary>
    /// A wall cut at the plan's cut height. Its top face gives a wall's length and direction, but not what stands at ear
    /// height: an opening without a door, or the layers of a wall modelled one solid per layer. The section does.
    /// Revit-free: the reader passes triangles.
    /// </summary>
    public static class WallSection
    {
        /// <summary>Solids of one wall this close across it are its layers (with the cavity between them).</summary>
        public const double LayerGapM = 0.25;

        /// <summary>A stretch without a body at least this long is an opening; at a wall's end only if longer than a corner.</summary>
        public const double MinOpeningM = 0.4;
        public const double MinOpeningAtEndM = 0.6;

        private const double StationM = 0.05;

        /// <summary>
        /// Where the horizontal plane at <paramref name="z"/> cuts the triangles of a solid. A corner exactly on the plane
        /// counts as above it, so the edges of a closed solid still close.
        /// </summary>
        public static List<SectionEdge> Slice(IEnumerable<(Vec3 A, Vec3 B, Vec3 C)> triangles, double z)
        {
            var edges = new List<SectionEdge>();
            foreach (var t in triangles)
            {
                bool a = t.A.Z >= z, b = t.B.Z >= z, c = t.C.Z >= z;
                if (a == b && b == c) continue;
                // The corner alone on its side, then the two others
                Vec3 p = a != b && a != c ? t.A : b != a && b != c ? t.B : t.C;
                Vec3 q = a != b && a != c ? t.B : b != a && b != c ? t.C : t.A;
                Vec3 r = a != b && a != c ? t.C : b != a && b != c ? t.A : t.B;
                Vec2 u = Cross(p, q, z), v = Cross(p, r, z);
                if (Vec2.Distance(u, v) > 1e-6) edges.Add(new SectionEdge(u, v));
            }
            return edges;
        }

        // From the lower corner, so a side shared by two triangles gives both the same point
        private static Vec2 Cross(Vec3 p, Vec3 q, double z)
        {
            if (p.Z > q.Z) { Vec3 s = p; p = q; q = s; }
            double t = (z - p.Z) / (q.Z - p.Z);
            return new Vec2(p.X + (q.X - p.X) * t, p.Y + (q.Y - p.Y) * t);
        }

        /// <summary>The closed outlines the edges of one solid's section form.</summary>
        public static List<List<Vec2>> Loops(IList<SectionEdge> edges, double weldM = 0.002)
        {
            var keyOf = new Dictionary<(long, long), int>();
            var verts = new List<Vec2>();
            int Key(Vec2 p)
            {
                long kx = (long)Math.Round(p.X / weldM), ky = (long)Math.Round(p.Y / weldM);
                // The neighbouring cells too: two copies of a point can round apart
                for (long dx = -1; dx <= 1; dx++)
                    for (long dy = -1; dy <= 1; dy++)
                        if (keyOf.TryGetValue((kx + dx, ky + dy), out int known) && Vec2.Distance(verts[known], p) <= weldM) return known;
                verts.Add(p);
                keyOf[(kx, ky)] = verts.Count - 1;
                return verts.Count - 1;
            }

            var next = new Dictionary<int, List<int>>();
            void Link(int p, int q)
            {
                if (!next.TryGetValue(p, out var list)) next[p] = list = new List<int>();
                list.Add(q);
            }
            foreach (SectionEdge e in edges)
            {
                int a = Key(e.A), b = Key(e.B);
                if (a == b) continue;
                Link(a, b);
                Link(b, a);
            }

            var loops = new List<List<Vec2>>();
            foreach (int start in next.Keys.ToList())
                while (next[start].Count > 0)
                {
                    var loop = new List<int> { start };
                    int cur = start;
                    while (next[cur].Count > 0)
                    {
                        int to = next[cur][0];
                        next[cur].RemoveAt(0);
                        next[to].Remove(cur);
                        if (to == start) { cur = to; break; }
                        loop.Add(to);
                        cur = to;
                    }
                    if (cur == start && loop.Count >= 3) loops.Add(loop.Select(i => verts[i]).ToList());
                }
            return loops;
        }

        /// <summary>
        /// Looks at the body of a wall (<paramref name="solids"/>: the section's edges per solid) across
        /// <paramref name="piece"/>, station by station. Solids up to <see cref="LayerGapM"/> apart are one body: the wall's
        /// layers. A body farther from the piece's line than half its thickness (15 cm at least) is another part of the wall.
        /// </summary>
        public static SectionFit Fit(WallPiece piece, IEnumerable<IList<SectionEdge>> solids)
        {
            var fit = new SectionFit();
            double length = piece.Length;
            if (length < 1e-3) return fit;
            Vec2 d = piece.Direction;
            int n = Math.Max(4, Math.Min(4000, (int)Math.Ceiling(length / StationM)));
            double step = length / n;
            double At(int i) => (i + 0.5) * step;

            var bodies = new List<(double Lo, double Hi)>[n];
            var corners = new List<double>();   // where along the piece the body has corners
            foreach (IList<SectionEdge> solid in solids)
            {
                var hits = new List<double>[n];
                foreach (SectionEdge e in solid)
                {
                    Vec2 a = e.A - piece.Start, b = e.B - piece.Start;
                    double ta = Vec2.Dot(d, a), tb = Vec2.Dot(d, b), la = Vec2.Cross(d, a), lb = Vec2.Cross(d, b);
                    corners.Add(ta);
                    corners.Add(tb);
                    double lo = Math.Min(ta, tb), hi = Math.Max(ta, tb);
                    if (hi - lo < 1e-9) continue;
                    // Stations with lo <= t < hi: two edges that share a corner are never both counted there
                    int first = Math.Max(0, (int)Math.Ceiling(lo / step - 0.5)), last = Math.Min(n - 1, (int)Math.Ceiling(hi / step - 0.5) - 1);
                    for (int i = first; i <= last; i++)
                        (hits[i] ?? (hits[i] = new List<double>())).Add(la + (lb - la) * (At(i) - ta) / (tb - ta));
                }
                for (int i = 0; i < n; i++)
                {
                    if (hits[i] == null) continue;
                    hits[i].Sort();
                    if (bodies[i] == null) bodies[i] = new List<(double, double)>();
                    if (hits[i].Count % 2 == 1) bodies[i].Add((hits[i][0], hits[i][hits[i].Count - 1]));   // an unclosed mesh
                    else for (int k = 0; k < hits[i].Count; k += 2) bodies[i].Add((hits[i][k], hits[i][k + 1]));
                }
            }

            double reach = Math.Max(0.15, piece.ThicknessM / 2);
            var sides = new List<(double Lo, double Hi)>();
            var solidAt = new bool[n];
            for (int i = 0; i < n; i++)
            {
                if (bodies[i] == null) continue;
                (double Lo, double Hi)? near = null;
                double best = double.MaxValue;
                foreach (var body in Joined(bodies[i]))
                {
                    double away = body.Lo > 0 ? body.Lo : body.Hi < 0 ? -body.Hi : 0;
                    if (away <= reach && away < best) { best = away; near = body; }
                }
                if (near == null) continue;
                solidAt[i] = true;
                // Where another leg of the wall crosses, the body is as wide as that leg is long
                if (near.Value.Hi - near.Value.Lo <= WallFootprint.MaxThicknessM) sides.Add(near.Value);
            }
            fit.HasBody = solidAt.Any(s => s);
            if (!fit.HasBody) return fit;
            if (sides.Count >= Math.Max(2, n / 10))
            {
                double lo = Median(sides.Select(s => s.Lo)), hi = Median(sides.Select(s => s.Hi));
                fit.OffsetM = (lo + hi) / 2;
                fit.ThicknessM = hi - lo;
            }

            corners.Sort();
            for (int i = 0; i < n; i++)
            {
                if (solidAt[i]) continue;
                int j = i;
                while (j + 1 < n && !solidAt[j + 1]) j++;
                // The opening's edges are corners of the body, between the stations either side
                double lo = i == 0 ? 0 : Nearest(corners, At(i - 1), At(i), true);
                double hi = j == n - 1 ? length : Nearest(corners, At(j), At(j + 1), false);
                if (hi - lo >= (i == 0 || j == n - 1 ? MinOpeningAtEndM : MinOpeningM)) fit.Gaps.Add((lo, hi));
                i = j;
            }
            return fit;
        }

        private static double Nearest(List<double> sorted, double from, double to, bool last)
        {
            var inside = sorted.Where(t => t >= from - 1e-6 && t <= to + 1e-6).ToList();
            if (inside.Count == 0) return (from + to) / 2;
            return last ? inside[inside.Count - 1] : inside[0];
        }

        private static List<(double Lo, double Hi)> Joined(List<(double Lo, double Hi)> bodies)
        {
            var result = new List<(double Lo, double Hi)>();
            foreach (var b in bodies.OrderBy(b => b.Lo))
            {
                int k = result.Count - 1;
                if (k >= 0 && b.Lo - result[k].Hi <= LayerGapM) result[k] = (result[k].Lo, Math.Max(result[k].Hi, b.Hi));
                else result.Add(b);
            }
            return result;
        }

        internal static double Median(IEnumerable<double> values)
        {
            var v = values.OrderBy(x => x).ToList();
            if (v.Count == 0) return 0;
            return v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
        }
    }
}
