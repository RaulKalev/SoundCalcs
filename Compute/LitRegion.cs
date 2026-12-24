using System;
using SoundCalcs.Domain;

namespace SoundCalcs.Compute
{
    /// <summary>
    /// The part of the plan an image source can reach: seen from the image, everything behind its reflecting wall
    /// and within the wall's two ends. Anywhere else the path from the image does not cross the wall, so there is no
    /// reflection. The region is a hair larger than exact (<see cref="SlackM"/>), so it only ever rules out paths that
    /// the calculation would reject itself: results do not change.
    /// </summary>
    internal struct LitRegion
    {
        /// <summary>Slack in metres at the wall: far above rounding errors, far below anything audible.</summary>
        private const double SlackM = 1e-5;

        /// <summary>An image this close to its wall's line (a source on the wall) sees it edge-on: nothing is ruled out.</summary>
        private const double MinDistanceM = 1e-3;

        // A point p is inside when Nx·p.X + Ny·p.Y ≥ C for all three
        private HalfPlane _side1, _side2, _behind;
        private bool _bounded;

        private struct HalfPlane
        {
            public double Nx, Ny, C;

            /// <summary>Through <paramref name="point"/>, with the normal pointing inside.</summary>
            public HalfPlane(double nx, double ny, Vec2 point, double slack)
            {
                Nx = nx;
                Ny = ny;
                C = nx * point.X + ny * point.Y - slack;
            }

            public double Excess(Vec2 p) => Nx * p.X + Ny * p.Y - C;

            public bool Touches(Vec2 min, Vec2 max) =>
                (Nx > 0 ? Nx * max.X : Nx * min.X) + (Ny > 0 ? Ny * max.Y : Ny * min.Y) >= C;
        }

        /// <summary>No limits.</summary>
        public static LitRegion Everywhere => new LitRegion();

        /// <summary>
        /// The region <paramref name="image"/> reaches through the part <paramref name="from"/> … <paramref name="to"/>
        /// (0 … 1 along the wall) of <paramref name="wall"/>.
        /// </summary>
        public static LitRegion Through(Vec2 image, ComputeWall wall, double from = 0, double to = 1)
        {
            Vec2 along = wall.End - wall.Start;
            double length = along.Length;
            if (length < 1e-6) return Everywhere;
            Vec2 u = along * (1.0 / length);
            double distance = Vec2.Cross(u, image - wall.Start);
            if (Math.Abs(distance) < MinDistanceM) return Everywhere;

            Vec2 a = wall.Start + u * (from * length - SlackM);
            Vec2 b = wall.Start + u * (to * length + SlackM);
            Vec2 toA = a - image, toB = b - image;
            // Seen from the image, b lies counterclockwise of a when the image is on the wall's left (distance > 0)
            double side = distance > 0 ? 1 : -1;
            return new LitRegion
            {
                _bounded = true,
                _side1 = new HalfPlane(-toA.Y * side, toA.X * side, image, 0),
                _side2 = new HalfPlane(toB.Y * side, -toB.X * side, image, 0),
                _behind = new HalfPlane(u.Y * side, -u.X * side, wall.Start, SlackM)
            };
        }

        /// <summary>Whether any point of the box may be in the region.</summary>
        public bool Touches(Vec2 min, Vec2 max) =>
            !_bounded || (_side1.Touches(min, max) && _side2.Touches(min, max) && _behind.Touches(min, max));

        /// <summary>
        /// The part of a wall in the region, as fractions 0 … 1 along it. False when the wall is wholly outside.
        /// </summary>
        public bool TryClip(ComputeWall wall, out double from, out double to)
        {
            from = 0;
            to = 1;
            if (!_bounded) return true;
            return Clip(_side1, wall, ref from, ref to) && Clip(_side2, wall, ref from, ref to) && Clip(_behind, wall, ref from, ref to);
        }

        private static bool Clip(HalfPlane plane, ComputeWall wall, ref double from, ref double to)
        {
            double start = plane.Excess(wall.Start), end = plane.Excess(wall.End);
            if (start < 0 && end < 0) return false;
            if (start < 0) from = Math.Max(from, start / (start - end));
            else if (end < 0) to = Math.Min(to, start / (start - end));
            return from <= to;
        }
    }
}
