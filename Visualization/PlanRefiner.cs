using System;
using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Domain;

namespace SoundCalcs.Visualization
{
    /// <summary>A wall that values do not blend through on a plan, as its centre line.</summary>
    public sealed class PlanWall
    {
        public Vec2 A { get; private set; }
        public Vec2 B { get; private set; }

        /// <summary>
        /// The walls of a job that stand between points: no openings (rating 0), which let the sound through, and no columns, which it
        /// goes round.
        /// </summary>
        public static List<PlanWall> Partitions(IEnumerable<ComputeWall> walls) =>
            (walls ?? Enumerable.Empty<ComputeWall>()).Where(w => !w.IsObstacle && w.StcRating > 0 && Vec2.Distance(w.Start, w.End) > 0.05)
                .Select(w => new PlanWall { A = w.Start, B = w.End }).ToList();

        /// <summary>Whether some of the wall stands inside a room, away from its outline (a wall along the outline is the room's edge).</summary>
        internal bool StandsIn(List<List<Vec2>> rings)
        {
            int n = (int)Math.Ceiling(Vec2.Distance(A, B) / 0.25);
            return Enumerable.Range(0, n + 1).Select(i => A + (B - A) * ((double)i / n)).Any(p => PlanPicture.Inside(rings, p) && rings.All(r => DistanceTo(r, p) > 0.12));
        }

        internal static double DistanceTo(List<Vec2> ring, Vec2 p)
        {
            double best = double.MaxValue;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
                best = Math.Min(best, HeatmapMath.DistanceToSegment(p.X, p.Y, ring[j].X, ring[j].Y, ring[i].X, ring[i].Y));
            return best;
        }
    }

    /// <summary>
    /// The calculated values with up to twelve points in the place of one, so that lines and colours have smooth edges. The curve
    /// goes through every calculated value and never beyond the two it runs between, so it adds no highs or lows of its own; at
    /// the last calculated point it runs on as it came. Where a wall stands between two points the curve stops on both sides of
    /// it and jumps. Near the free end of a wall the jump fades, as the sound goes round it.
    /// </summary>
    internal sealed class PlanRefiner
    {
        /// <summary>A wall between point i and i + 1 of a row or column: where (0 to 1), and how much of a jump there is (0 to 1).</summary>
        struct Cut
        {
            public double From, To, Strength;
        }

        readonly HeatmapGrid _g;
        readonly bool[] _calculated;
        readonly int _k;

        public HeatmapGrid Values { get; }

        /// <summary>The cells of <see cref="Values"/> (by their lower left point) that a wall goes through: no isoline is drawn in them.</summary>
        public bool[] Crossed { get; }

        /// <param name="outline">The room's outline, which a wall can end at; null when unknown.</param>
        public PlanRefiner(HeatmapGrid filled, bool[] calculated, int k, List<PlanWall> walls, List<List<Vec2>> outline)
        {
            _g = filled;
            _calculated = calculated;
            _k = k;
            int cols = (_g.Cols - 1) * k + 1, rows = (_g.Rows - 1) * k + 1;
            double fine = _g.Spacing / k;
            Crossed = new bool[cols * rows];

            // Where walls cross the rows of points, and the columns of the finer grid
            var rowCuts = new Dictionary<int, Cut>[_g.Rows];
            var colCuts = new Dictionary<int, Cut>[cols];
            foreach (PlanWall w in walls)
            {
                bool freeA = IsFree(w.A, w, walls, outline), freeB = IsFree(w.B, w, walls, outline);
                double Strength(Vec2 p)
                {
                    double d = Math.Min(freeA ? Vec2.Distance(p, w.A) : double.MaxValue, freeB ? Vec2.Distance(p, w.B) : double.MaxValue);
                    return Math.Min(1, d / _g.Spacing);
                }
                Vec2 u = w.B - w.A;
                if (Math.Abs(u.Y) > 1e-9)
                    for (int r = Math.Max(0, (int)Math.Ceiling((Math.Min(w.A.Y, w.B.Y) - _g.YMin) / _g.Spacing)); r < _g.Rows && _g.YMin + r * _g.Spacing <= Math.Max(w.A.Y, w.B.Y); r++)
                    {
                        Vec2 p = w.A + u * ((_g.YMin + r * _g.Spacing - w.A.Y) / u.Y);
                        Add(ref rowCuts[r], (p.X - _g.XMin) / _g.Spacing, _g.Cols, Strength(p));
                    }
                if (Math.Abs(u.X) > 1e-9)
                    for (int c = Math.Max(0, (int)Math.Ceiling((Math.Min(w.A.X, w.B.X) - _g.XMin) / fine)); c < cols && _g.XMin + c * fine <= Math.Max(w.A.X, w.B.X); c++)
                    {
                        Vec2 p = w.A + u * ((_g.XMin + c * fine - w.A.X) / u.X);
                        Add(ref colCuts[c], (p.Y - _g.YMin) / _g.Spacing, _g.Rows, Strength(p));
                    }
                int steps = (int)Math.Ceiling(u.Length / (fine * 0.4));
                for (int i = 0; i <= steps; i++)
                {
                    Vec2 p = w.A + u * ((double)i / steps);
                    double x = (p.X - _g.XMin) / fine, y = (p.Y - _g.YMin) / fine;
                    // Both cells beside a wall that runs along the finer grid: the jump can be in either
                    for (int r = (int)Math.Floor(y - 0.02); r <= (int)Math.Floor(y + 0.02); r++)
                        for (int c = (int)Math.Floor(x - 0.02); c <= (int)Math.Floor(x + 0.02); c++)
                            if (c >= 0 && r >= 0 && c < cols && r < rows) Crossed[r * cols + c] = true;
                }
            }

            var across = new double[cols * _g.Rows];
            for (int r = 0; r < _g.Rows; r++) { int row = r * _g.Cols; Smooth(_g.Values, row, 1, _g.Cols, i => _calculated[row + i], rowCuts[r], across, r * cols, 1); }
            var v = new double[cols * rows];
            for (int c = 0; c < cols; c++)
            {
                int left = c / k, right = Math.Min(_g.Cols - 1, (c + k - 1) / k);
                // Between a calculated and an empty column the nearer one decides
                int near = (c % k) * 2 <= k ? left : right;
                Smooth(across, c, cols, _g.Rows, r => _calculated[r * _g.Cols + near], colCuts[c], v, c, cols);
            }
            Values = new HeatmapGrid { Cols = cols, Rows = rows, XMin = _g.XMin, YMin = _g.YMin, XMax = _g.XMax, YMax = _g.YMax, Spacing = fine, Values = v };
        }

        /// <summary>Whether sound gets round this end of the wall: no other wall and no room edge there.</summary>
        static bool IsFree(Vec2 end, PlanWall wall, List<PlanWall> walls, List<List<Vec2>> outline) =>
            !walls.Any(o => o != wall && HeatmapMath.DistanceToSegment(end.X, end.Y, o.A.X, o.A.Y, o.B.X, o.B.Y) < 0.25)
            && !(outline?.Any(r => PlanWall.DistanceTo(r, end) < 0.25) ?? false);

        static void Add(ref Dictionary<int, Cut> cuts, double at, int count, double strength)
        {
            int i = (int)Math.Floor(at);
            if (i >= 0 && i < count - 1 && strength > 0) Join(ref cuts, i, at - i, strength);
        }

        static void Join(ref Dictionary<int, Cut> cuts, int i, double t, double strength)
        {
            cuts = cuts ?? new Dictionary<int, Cut>();
            cuts[i] = cuts.TryGetValue(i, out Cut c)
                ? new Cut { From = Math.Min(c.From, t), To = Math.Max(c.To, t), Strength = Math.Max(c.Strength, strength) }
                : new Cut { From = t, To = t, Strength = strength };
        }

        /// <summary>
        /// A wall through a point has the point on one of its sides. The value there tells which: the jump goes to where the values
        /// change more.
        /// </summary>
        static Dictionary<int, Cut> Settled(Dictionary<int, Cut> cuts, Func<int, double> at, int count)
        {
            var settled = new Dictionary<int, Cut>();
            foreach (var c in cuts)
            {
                double middle = (c.Value.From + c.Value.To) / 2, own = Math.Abs(at(c.Key + 1) - at(c.Key));
                if (middle < 0.02 && c.Key > 0 && Math.Abs(at(c.Key) - at(c.Key - 1)) > own) Join(ref settled, c.Key - 1, 1, c.Value.Strength);
                else if (middle > 0.98 && c.Key + 2 < count && Math.Abs(at(c.Key + 2) - at(c.Key + 1)) > own) Join(ref settled, c.Key + 1, 0, c.Value.Strength);
                else { Join(ref settled, c.Key, c.Value.From, c.Value.Strength); Join(ref settled, c.Key, c.Value.To, c.Value.Strength); }
            }
            return settled;
        }

        /// <summary>A row of values with k steps between two of them: cubic, monotone between neighbours (Fritsch and Butland).</summary>
        void Smooth(double[] from, int start, int step, int count, Func<int, bool> isCalculated, Dictionary<int, Cut> cuts, double[] to, int toStart, int toStep)
        {
            double At(int i) => from[start + i * step];
            if (cuts != null) cuts = Settled(cuts, At, count);
            Cut CutAt(int i) => cuts != null && cuts.TryGetValue(i, out Cut c) ? c : default(Cut);
            double Slope(int i)
            {
                if (i == 0 || i == count - 1) return 0;
                double a = At(i) - At(i - 1), b = At(i + 1) - At(i);
                double both = a * b > 0 ? 2 * a * b / (a + b) : 0;
                // How much the neighbours count: not at all when a wall stands between or nothing was calculated there
                double before = 1, after = 1;
                if (isCalculated(i)) { before = isCalculated(i - 1) ? 1 : 0; after = isCalculated(i + 1) ? 1 : 0; }
                before *= 1 - CutAt(i - 1).Strength;
                after *= 1 - CutAt(i).Strength;
                return before * after * both + before * (1 - after) * a + (1 - before) * after * b;
            }
            for (int i = 0; i < count; i++)
            {
                to[toStart + i * _k * toStep] = At(i);
                if (i == count - 1) break;
                double p = At(i), q = At(i + 1), m = Slope(i), n = Slope(i + 1);
                Cut cut = CutAt(i);
                double middle = (cut.From + cut.To) / 2;
                for (int j = 1; j < _k; j++)
                {
                    double t = (double)j / _k, u = 1 - t;
                    double rise = t * u * u * m, fall = t * t * u * n;
                    double v = u * u * (1 + 2 * t) * p + t * t * (3 - 2 * t) * q + rise - fall;
                    if (cut.Strength > 0) v += cut.Strength * ((t < middle ? p + rise : q - fall) - v);
                    to[toStart + (i * _k + j) * toStep] = v;
                }
            }
        }
    }
}
