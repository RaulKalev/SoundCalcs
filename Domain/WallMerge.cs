using System;
using System.Collections.Generic;
using System.Linq;

namespace SoundCalcs.Domain
{
    /// <summary>A piece of a wall, door or window on its way into the walls table.</summary>
    internal class PlacedWall
    {
        public ModelWall Wall;
        public WallSourceReport Source;
        public int SourceIndex;
        public string Group;
        public WallPiece Piece;
        /// <summary>A stretch of the wall with nothing in it at ear height.</summary>
        public bool IsOpening;
        /// <summary>What is left of a wall another one covers in part.</summary>
        public bool IsRest;
        /// <summary>It stands on a higher part of the floor (<see cref="FloorPlace.IsHigher"/>).</summary>
        public bool IsHigher;
        /// <summary>The floor it stands on, where it starts (not lower than its floor), and its height from there.</summary>
        public double FloorM, BaseM, HeightM;
        // What decides which of two walls at the same place stays
        public bool Encloses, IsRated;
        public int Rating;

        public PlacedWall With(WallPiece piece)
        {
            var c = (PlacedWall)MemberwiseClone();
            c.Piece = piece;
            return c;
        }
    }

    /// <summary>
    /// Puts the walls of several models together. The architect's, the structural engineer's and the interior designer's
    /// model often hold the same wall, each its own way (the finished wall, its concrete core, its lining); a sound path
    /// through it must pay for one wall, not for each model's.
    /// </summary>
    internal static class WallMerge
    {
        /// <summary>Bodies of two models' walls up to this far apart are the same wall.</summary>
        public const double SameWallGapM = 0.05;

        /// <summary>What is left of an opening beside a door or window up to this wide is the door's frame and fitting gap.</summary>
        public const double FrameM = 0.3;

        /// <summary>Ends this close to another model's wall are moved onto it.</summary>
        public const double SnapM = 0.03;

        /// <summary>How far off a wall's face a door or window still closes the hole behind it.</summary>
        public const double BeforeOpeningM = 0.2;

        private const double MinRestM = 0.1;

        /// <summary>
        /// Keeps one wall where several stand at the same place, and what the others have beside it. Walls of different
        /// models are the same when their bodies touch; walls of one model only when the middle of one runs inside the
        /// other (two walls side by side are modelled so on purpose). The one that stays keeps its own place, thickness and
        /// type: a wall that closes the room before a low one, a wall with a rating given in the model before a guessed one,
        /// then the better insulating one. An opening stays only where no model has a wall. Counts the walls that were
        /// already in another model.
        /// </summary>
        public static List<PlacedWall> KeepOnce(List<PlacedWall> walls)
        {
            double sinOther = Math.Sin(12 * Math.PI / 180), sinSame = Math.Sin(5 * Math.PI / 180);
            var before = new Dictionary<ModelWall, double>();
            var covered = new Dictionary<ModelWall, double>();
            foreach (PlacedWall w in walls.Where(w => !w.IsOpening))
                before[w.Wall] = (before.TryGetValue(w.Wall, out double sum) ? sum : 0) + w.Piece.Length;

            var kept = new List<PlacedWall>();
            foreach (PlacedWall w in walls.OrderBy(w => w.IsOpening).ThenByDescending(w => w.Encloses).ThenByDescending(w => w.IsRated)
                .ThenByDescending(w => w.Rating).ThenByDescending(w => Math.Round(w.Piece.ThicknessM, 3)).ThenBy(w => w.SourceIndex)
                .ThenByDescending(w => w.Piece.Length))
            {
                double length = w.Piece.Length;
                if (length < 1e-6) continue;
                var free = new List<(double Lo, double Hi)> { (0, length) };
                double byOthers = 0;
                foreach (PlacedWall k in kept)
                {
                    if (ReferenceEquals(k.Wall, w.Wall)) continue;
                    bool other = k.SourceIndex != w.SourceIndex;
                    double reach = other ? (k.Piece.ThicknessM + w.Piece.ThicknessM) / 2 + SameWallGapM
                        : Math.Max(k.Piece.ThicknessM, w.Piece.ThicknessM) / 2;
                    if (!Along(w.Piece, k.Piece, reach, other ? sinOther : sinSame, out double lo, out double hi)) continue;
                    double was = free.Sum(f => f.Hi - f.Lo);
                    free = Without(free, lo, hi);
                    if (other) byOthers += was - free.Sum(f => f.Hi - f.Lo);
                }
                if (byOthers > 0 && !w.IsOpening)
                    covered[w.Wall] = (covered.TryGetValue(w.Wall, out double sum) ? sum : 0) + byOthers;
                if (free.Count == 1 && free[0].Lo == 0 && free[0].Hi == length) { kept.Add(w); continue; }
                Vec2 d = w.Piece.Direction;
                foreach (var (lo, hi) in free.Where(f => f.Hi - f.Lo >= (w.IsOpening ? FrameM : MinRestM)))
                {
                    PlacedWall rest = w.With(new WallPiece { Start = w.Piece.Start + d * lo, End = w.Piece.Start + d * hi, ThicknessM = w.Piece.ThicknessM });
                    rest.IsRest = true;
                    kept.Add(rest);
                }
            }
            foreach (var kv in covered)
                if (kv.Value >= 0.9 * before[kv.Key])
                    walls.First(w => ReferenceEquals(w.Wall, kv.Key)).Source.Duplicates++;
            return kept;
        }

        /// <summary>
        /// Marks the low walls that something stands on (the window above a sill wall, a glass partition on a parapet) as
        /// closing the room.
        /// </summary>
        public static void CloseLowWalls(List<PlacedWall> walls, List<PlacedWall> higher)
        {
            foreach (PlacedWall w in walls.Where(w => !w.IsOpening && !w.Encloses))
            {
                var free = new List<(double Lo, double Hi)> { (0, w.Piece.Length) };
                foreach (PlacedWall h in higher)
                    if (!ReferenceEquals(h.Wall, w.Wall) && StandsOn(h, w) && AtTheSamePlace(w.Piece, h.Piece, out double lo, out double hi))
                        free = Without(free, lo, hi);
                if (free.Sum(f => f.Hi - f.Lo) <= 0.5 * w.Piece.Length) w.Encloses = true;
            }
        }

        /// <summary>
        /// Whether a window from above the plan's cut belongs to a wall of the main floor: high up in it, or on top of
        /// it when it is low. That wall already closes the room at ear height.
        /// </summary>
        public static bool IsOverLowerWall(PlacedWall window, List<PlacedWall> walls)
        {
            double held = 0;
            foreach (PlacedWall w in walls.Where(w => !w.IsHigher && !w.IsOpening))
                if ((w.Wall.TopZ >= window.Wall.TopZ || StandsOn(window, w)) && AtTheSamePlace(window.Piece, w.Piece, out double lo, out double hi))
                    held += hi - lo;
            return held >= 0.5 * window.Piece.Length;
        }

        private static bool StandsOn(PlacedWall upper, PlacedWall lower) =>
            upper.Wall.BaseZ >= lower.Wall.TopZ - 0.1 && upper.Wall.BaseZ <= lower.Wall.TopZ + 0.3;

        private static bool AtTheSamePlace(WallPiece piece, WallPiece other, out double lo, out double hi) =>
            Along(piece, other, (piece.ThicknessM + other.ThicknessM) / 2 + SameWallGapM, Math.Sin(12 * Math.PI / 180), out lo, out hi);

        /// <summary>
        /// Whether <paramref name="other"/> runs beside <paramref name="piece"/>, no farther than <paramref name="reachM"/> from
        /// middle to middle, and between which distances from its start.
        /// </summary>
        private static bool Along(WallPiece piece, WallPiece other, double reachM, double sinTol, out double lo, out double hi)
        {
            lo = hi = 0;
            double length = piece.Length;
            if (length < 1e-6 || other.Length < 1e-6) return false;
            Vec2 d = piece.Direction;
            if (Math.Abs(Vec2.Cross(d, other.Direction)) > sinTol) return false;
            Vec2 a = other.Start - piece.Start, b = other.End - piece.Start;
            double ta = Vec2.Dot(d, a), tb = Vec2.Dot(d, b), la = Vec2.Cross(d, a), lb = Vec2.Cross(d, b);
            lo = Math.Max(0, Math.Min(ta, tb));
            hi = Math.Min(length, Math.Max(ta, tb));
            if (hi - lo < 1e-6) return false;
            double Beside(double t) => Math.Abs(la + (lb - la) * (t - ta) / (tb - ta));
            return Beside(lo) <= reachM && Beside(hi) <= reachM;
        }

        private static List<(double Lo, double Hi)> Without(List<(double Lo, double Hi)> free, double lo, double hi)
        {
            var next = new List<(double Lo, double Hi)>();
            foreach (var (a, b) in free)
            {
                if (hi <= a || lo >= b) { next.Add((a, b)); continue; }
                if (lo > a) next.Add((a, lo));
                if (hi < b) next.Add((hi, b));
            }
            return next;
        }

        /// <summary>
        /// Drops pieces of one wall that lie on another piece of the same wall (its layers, once each is moved to the
        /// middle of the whole body). What sticks out stays.
        /// </summary>
        public static List<WallPiece> KeepOnce(List<WallPiece> pieces)
        {
            if (pieces.Count < 2) return pieces;
            var kept = new List<(int Index, WallPiece Piece)>();
            foreach (int i in Enumerable.Range(0, pieces.Count).OrderByDescending(i => pieces[i].Length))
            {
                WallPiece p = pieces[i];
                var free = new List<(double Lo, double Hi)> { (0, p.Length) };
                foreach (var k in kept)
                    if (Along(p, k.Piece, Math.Max(p.ThicknessM, k.Piece.ThicknessM) / 2, Math.Sin(2 * Math.PI / 180), out double lo, out double hi))
                        free = Without(free, lo, hi);
                Vec2 d = p.Direction;
                foreach (var (lo, hi) in free.Where(f => f.Hi - f.Lo >= 0.05))
                    kept.Add((i, new WallPiece { Start = p.Start + d * lo, End = p.Start + d * hi, ThicknessM = p.ThicknessM }));
            }
            return kept.OrderBy(k => k.Index).Select(k => k.Piece).ToList();
        }

        /// <summary>Drops the doors and windows another model has at the same place; the one with a rating, then the wider, stays.</summary>
        public static List<PlacedWall> OpeningsOnce(List<PlacedWall> openings)
        {
            var kept = new List<PlacedWall>();
            foreach (PlacedWall o in openings.OrderByDescending(o => o.IsRated).ThenByDescending(o => Math.Round(o.Piece.Length, 3)).ThenBy(o => o.SourceIndex))
            {
                bool twice = kept.Any(k => k.SourceIndex != o.SourceIndex &&
                    Along(o.Piece, k.Piece, FrameM, Math.Sin(15 * Math.PI / 180), out double lo, out double hi) &&
                    hi - lo >= 0.5 * Math.Min(o.Piece.Length, k.Piece.Length));
                if (twice) o.Source.Duplicates++;
                else kept.Add(o);
            }
            // The order they were read in
            return openings.Where(kept.Contains).ToList();
        }

        /// <summary>
        /// Sets a door or window into the wall it stands in: parallel to it, within both half thicknesses of its middle, along
        /// at least half of the opening; before a hole in the wall it can stand a little off its face (a row of windows hung
        /// before the wall, a sliding door). The opening moves onto the middle of the wall and that stretch of the wall is cut
        /// out, as is that of the walls against it (a lining, the core from another model): a ray through the door pays the
        /// door only. False, with nothing changed, when no wall holds it (curtain panels, glazed partitions).
        /// </summary>
        public static bool SetIntoWall(PlacedWall opening, List<PlacedWall> walls)
        {
            WallPiece o = opening.Piece;
            double lenO = o.Length;
            if (lenO < 1e-6) return false;
            Vec2 mid = (o.Start + o.End) * 0.5;
            double sinTol = Math.Sin(10 * Math.PI / 180);

            var near = new List<(PlacedWall W, double Beside, double Held)>();
            foreach (PlacedWall w in walls)
            {
                WallPiece p = w.Piece;
                double lenP = p.Length;
                if (lenP < 1e-6) continue;
                Vec2 dP = p.Direction;
                if (Math.Abs(Vec2.Cross(dP, o.Direction)) > sinTol) continue;
                double beside = Math.Abs(Vec2.Cross(dP, mid - p.Start));
                if (beside > (p.ThicknessM + o.ThicknessM) / 2 + (w.IsOpening ? BeforeOpeningM : 0.05)) continue;
                Span(p, o, out double lo, out double hi);
                lo = Math.Max(0, lo);
                hi = Math.Min(lenP, hi);
                if (hi - lo > 1e-6) near.Add((w, beside, hi - lo));
            }

            // The nearest line of wall that holds it; a wall with an opening is several pieces on that line
            WallPiece line = null;
            List<PlacedWall> onLine = null;
            foreach (var c in near.OrderBy(c => c.Beside))
            {
                var same = near.Where(x => OnLine(x.W.Piece, c.W.Piece)).ToList();
                if (same.Sum(x => x.Held) < 0.5 * lenO) continue;
                line = c.W.Piece;
                onLine = same.Select(x => x.W).ToList();
                break;
            }
            if (line == null) return false;

            Vec2 d = line.Direction;
            double T(Vec2 p) => Vec2.Dot(d, p - line.Start);
            Span(line, o, out double from, out double to);
            from = Math.Max(from, onLine.Min(w => Math.Min(T(w.Piece.Start), T(w.Piece.End))));
            to = Math.Min(to, onLine.Max(w => Math.Max(T(w.Piece.Start), T(w.Piece.End))));
            // The opening in the wall is a little wider than the door in it
            foreach (PlacedWall w in onLine.Where(w => w.IsOpening))
            {
                double g0 = Math.Min(T(w.Piece.Start), T(w.Piece.End)), g1 = Math.Max(T(w.Piece.Start), T(w.Piece.End));
                if (from > g0 && from - g0 <= FrameM) from = g0;
                if (to < g1 && g1 - to <= FrameM) to = g1;
            }
            var placed = new WallPiece { Start = line.Start + d * from, End = line.Start + d * to, ThicknessM = o.ThicknessM };

            var cut = new HashSet<PlacedWall>(near.Select(x => x.W));
            foreach (PlacedWall w in walls)
                if (Along(placed, w.Piece, (line.ThicknessM + w.Piece.ThicknessM) / 2 + SameWallGapM, sinTol, out _, out _)) cut.Add(w);
            foreach (PlacedWall w in cut)
            {
                WallPiece p = w.Piece;
                Span(p, placed, out double lo, out double hi);
                double min = w.IsOpening ? FrameM : 0.02;
                int at = walls.IndexOf(w);
                walls.RemoveAt(at);
                Vec2 dP = p.Direction;
                if (p.Length - hi > min) walls.Insert(at, w.With(new WallPiece { Start = p.Start + dP * Math.Max(0, hi), End = p.End, ThicknessM = p.ThicknessM }));
                if (lo > min) walls.Insert(at, w.With(new WallPiece { Start = p.Start, End = p.Start + dP * Math.Min(p.Length, lo), ThicknessM = p.ThicknessM }));
            }
            o.Start = placed.Start;
            o.End = placed.End;
            return true;
        }

        private static void Span(WallPiece along, WallPiece other, out double lo, out double hi)
        {
            Vec2 d = along.Direction;
            double a = Vec2.Dot(d, other.Start - along.Start), b = Vec2.Dot(d, other.End - along.Start);
            lo = Math.Min(a, b);
            hi = Math.Max(a, b);
        }

        private static bool OnLine(WallPiece p, WallPiece line)
        {
            Vec2 d = line.Direction;
            return Math.Abs(Vec2.Cross(d, p.Start - line.Start)) < 0.02 && Math.Abs(Vec2.Cross(d, p.End - line.Start)) < 0.02;
        }

        /// <summary>
        /// Closes the step where one model's wall goes on as another's (or a covered wall comes out from behind the one that
        /// stayed): their middles lie beside each other, and sound must not slip through between. A step of up to
        /// <see cref="SnapM"/> is closed by moving the wall over; the short pieces returned go across the wider ones.
        /// </summary>
        public static List<PlacedWall> Ties(IList<PlacedWall> walls)
        {
            var ties = new List<PlacedWall>();
            var shifted = new HashSet<PlacedWall>();
            // What is left of a covered wall gives way to the wall that stayed
            foreach (PlacedWall w in walls.OrderByDescending(w => w.IsRest))
                foreach (bool atEnd in new[] { false, true })
                {
                    Vec2 end = atEnd ? w.Piece.End : w.Piece.Start;
                    double nearest = double.MaxValue;
                    Vec2 to = end;
                    double reach = 0;
                    foreach (PlacedWall o in walls)
                    {
                        if (ReferenceEquals(o, w) || o.Piece.Length < 1e-6) continue;
                        Vec2 q = ModelWallBuilder.ClosestOnSegment(end, o.Piece.Start, o.Piece.End);
                        double dist = Vec2.Distance(end, q);
                        if (dist < 0.002) { nearest = 0; break; }   // it meets a wall
                        if (dist >= nearest || !(w.IsRest || o.SourceIndex != w.SourceIndex)) continue;
                        nearest = dist;
                        to = q;
                        reach = (w.Piece.ThicknessM + o.Piece.ThicknessM) / 2 + SameWallGapM;
                    }
                    if (nearest == 0 || nearest > reach || w.IsOpening) continue;
                    if (nearest <= SnapM)
                    {
                        // Sideways as a whole, so it runs on in line; its other end can need another step
                        Vec2 d = w.Piece.Direction, move = to - end;
                        Vec2 aside = move - d * Vec2.Dot(move, d);
                        if (w.IsRest && shifted.Add(w))
                        {
                            if (atEnd) w.Piece.Start += aside;
                            else w.Piece.End += aside;
                        }
                        if (atEnd) w.Piece.End = to;
                        else w.Piece.Start = to;
                        continue;
                    }
                    if (!ties.Any(t => Vec2.Distance(t.Piece.Start, to) < 0.01 && Vec2.Distance(t.Piece.End, end) < 0.01))
                        ties.Add(w.With(new WallPiece { Start = end, End = to, ThicknessM = 0.02 }));
                }
            return ties;
        }

        /// <summary>
        /// Closes the places where the bodies of two walls touch but their middles don't meet: a concrete wall that stops at
        /// the inner face of the outside wall, where another wall already meets its end. Without the short pieces returned the
        /// two rooms either side of it would be one.
        /// </summary>
        public static List<PlacedWall> CloseTouching(IList<PlacedWall> walls)
        {
            const double jointM = 0.5;
            // A door's shape is as deep as its open leaf or handles
            double Body(PlacedWall w) => w.Wall.Kind == ModelWallKind.Wall ? w.Piece.ThicknessM : Math.Min(w.Piece.ThicknessM, 0.1);
            var ties = new List<PlacedWall>();
            var solid = walls.Where(w => !w.IsOpening && w.Piece.Length > 1e-6).ToList();
            foreach (PlacedWall w in solid)
                foreach (Vec2 end in new[] { w.Piece.Start, w.Piece.End })
                {
                    List<PlacedWall> here = null;
                    foreach (PlacedWall o in solid)
                    {
                        if (ReferenceEquals(o, w)) continue;
                        Vec2 to = ModelWallBuilder.ClosestOnSegment(end, o.Piece.Start, o.Piece.End);
                        double apart = Vec2.Distance(end, to);
                        if (apart < 0.002 || apart > (Body(w) + Body(o)) / 2 + 0.01) continue;
                        // Joined close by already: the wall itself runs over the other, or one that meets it here does
                        here = here ?? solid.Concat(ties).Where(p => ReferenceEquals(p, w) ||
                            Vec2.Distance(end, ModelWallBuilder.ClosestOnSegment(end, p.Piece.Start, p.Piece.End)) < 0.002).ToList();
                        if (here.Any(p => Meet(p.Piece, o.Piece, end, jointM)) ||
                            ties.Any(t => Meet(t.Piece, w.Piece, end, jointM) && Meet(t.Piece, o.Piece, end, jointM))) continue;
                        var tie = w.With(new WallPiece { Start = end, End = to, ThicknessM = 0.02 });
                        ties.Add(tie);
                        here.Add(tie);
                    }
                }
            return ties;
        }

        /// <summary>Whether two pieces touch or cross within <paramref name="reachM"/> of <paramref name="near"/>.</summary>
        private static bool Meet(WallPiece a, WallPiece b, Vec2 near, double reachM)
        {
            bool At(Vec2 p, WallPiece on) => Vec2.Distance(p, near) <= reachM &&
                Vec2.Distance(p, ModelWallBuilder.ClosestOnSegment(p, on.Start, on.End)) < 0.002;
            if (At(a.Start, b) || At(a.End, b) || At(b.Start, a) || At(b.End, a)) return true;
            Vec2 da = a.End - a.Start, db = b.End - b.Start;
            double cross = Vec2.Cross(da, db);
            if (Math.Abs(cross) < 1e-9) return false;
            double t = Vec2.Cross(b.Start - a.Start, db) / cross, u = Vec2.Cross(b.Start - a.Start, da) / cross;
            return t >= 0 && t <= 1 && u >= 0 && u <= 1 && Vec2.Distance(a.Start + da * t, near) <= reachM;
        }
    }
}
