using System;
using System.Collections.Generic;
using System.Linq;

namespace SoundCalcs.Domain
{
    /// <summary>
    /// A closed 2D polygon representing a detected room boundary.
    /// Vertices are ordered (CW or CCW) and in meters.
    /// </summary>
    public class RoomPolygon
    {
        /// <summary>A copy with its own vertex lists.</summary>
        public RoomPolygon Clone()
        {
            var c = (RoomPolygon)MemberwiseClone();
            c.Vertices = new List<Vec2>(Vertices ?? new List<Vec2>());
            c.Holes = (Holes ?? new List<List<Vec2>>()).Select(h => new List<Vec2>(h)).ToList();
            c.RT60ByBand = (double[])RT60ByBand?.Clone();
            c.BackgroundNoiseByBand = (double[])BackgroundNoiseByBand?.Clone();
            c.CeilingParts = CeilingParts?.Select(p => p.Clone()).ToList();
            return c;
        }


        /// <summary>Ordered vertices of the room boundary (2D, meters).</summary>
        public List<Vec2> Vertices { get; set; } = new List<Vec2>();

        /// <summary>
        /// Areas inside the outline that are not part of the room (a free-standing closet or shaft whose own walls
        /// form another room). Excluded from <see cref="Area"/> and <see cref="ContainsPoint"/>.
        /// </summary>
        public List<List<Vec2>> Holes { get; set; } = new List<List<Vec2>>();

        /// <summary>Floor elevation in meters.</summary>
        public double FloorElevationM { get; set; }

        /// <summary>How much that is above the storey's main floor (a part of the building half a floor up).</summary>
        public double RaisedM { get; set; }

        /// <summary>Auto-generated name (e.g. "Room 1").</summary>
        public string Name { get; set; } = "Virtual Room";

        /// <summary>
        /// Axis-aligned bounding box minimum corner.
        /// </summary>
        public Vec2 BoundsMin
        {
            get
            {
                if (Vertices.Count == 0) return Vec2.Zero;
                double minX = double.MaxValue, minY = double.MaxValue;
                foreach (Vec2 v in Vertices)
                {
                    if (v.X < minX) minX = v.X;
                    if (v.Y < minY) minY = v.Y;
                }
                return new Vec2(minX, minY);
            }
        }

        /// <summary>
        /// Axis-aligned bounding box maximum corner.
        /// </summary>
        public Vec2 BoundsMax
        {
            get
            {
                if (Vertices.Count == 0) return Vec2.Zero;
                double maxX = double.MinValue, maxY = double.MinValue;
                foreach (Vec2 v in Vertices)
                {
                    if (v.X > maxX) maxX = v.X;
                    if (v.Y > maxY) maxY = v.Y;
                }
                return new Vec2(maxX, maxY);
            }
        }

        /// <summary>
        /// Signed area of the polygon. Positive = CCW, Negative = CW.
        /// </summary>
        public double SignedArea
        {
            get
            {
                double area = 0;
                int n = Vertices.Count;
                for (int i = 0; i < n; i++)
                {
                    Vec2 current = Vertices[i];
                    Vec2 next = Vertices[(i + 1) % n];
                    area += Vec2.Cross(current, next);
                }
                return area * 0.5;
            }
        }

        /// <summary>Area in square meters, holes excluded.</summary>
        public double Area
        {
            get
            {
                double a = Math.Abs(SignedArea);
                if (Holes != null)
                    foreach (List<Vec2> h in Holes) a -= Math.Abs(SignedAreaOf(h));
                return Math.Max(0, a);
            }
        }

        private static double SignedAreaOf(List<Vec2> pts)
        {
            double area = 0;
            for (int i = 0; i < pts.Count; i++) area += Vec2.Cross(pts[i], pts[(i + 1) % pts.Count]);
            return area * 0.5;
        }

        /// <summary>
        /// Floor area to use for the room's volume when it differs from the polygon's area —
        /// the "open area" remainder of a boundary after the enclosed rooms are taken out.
        /// </summary>
        public double? AreaOverrideM2 { get; set; }

        /// <summary>Floor area used for volume and reverberation.</summary>
        public double EffectiveAreaM2 => AreaOverrideM2 ?? Area;

        /// <summary>
        /// Per-band RT60 for this room (7 values). Null = use the job's global RT60.
        /// </summary>
        public double[] RT60ByBand { get; set; }

        /// <summary>Total length of the outline the room lies along, in meters (<see cref="Borders"/>).</summary>
        public double Perimeter => Borders().Sum(b => Vec2.Distance(b.Start, b.End));

        /// <summary>
        /// The stretches of the outline and the holes that the room itself lies along. All of them for a room; for the open
        /// area left of a boundary, not where a room cut out of it stands against the boundary or against another room:
        /// that wall faces those rooms only.
        /// </summary>
        public List<(Vec2 Start, Vec2 End)> Borders()
        {
            var all = Rings().SelectMany(ring => ring.Select((v, i) => (Start: v, End: ring[(i + 1) % ring.Count]))).ToList();
            if (Holes == null || Holes.Count == 0) return all;

            const double step = 0.2, aside = 0.1;
            var own = new List<(Vec2 Start, Vec2 End)>();
            foreach (var (start, end) in all)
            {
                double length = Vec2.Distance(start, end);
                if (length < 1e-6) continue;
                Vec2 along = (end - start) * (1.0 / length), side = new Vec2(-along.Y, along.X) * aside;
                int n = Math.Max(1, (int)Math.Ceiling(length / step)), from = -1;
                for (int i = 0; i <= n; i++)
                {
                    Vec2 middle = start + along * (length * (i + 0.5) / n);
                    bool here = i < n && (ContainsPoint(middle + side) || ContainsPoint(middle - side));
                    if (here && from < 0) from = i;
                    if (here || from < 0) continue;
                    own.Add((start + along * (length * from / n), start + along * (length * i / n)));
                    from = -1;
                }
            }
            return own.Count > 0 ? own : all;   // an open area of nothing but narrow slits between rooms
        }

        /// <summary>
        /// Fraction of the polygon perimeter backed by actual wall segments (0.0–1.0).
        /// Set by <see cref="RoomDetector.ComputeEnclosureRatios"/>.
        /// </summary>
        public double EnclosureRatio { get; set; } = 1.0;

        /// <summary>
        /// Total length of perimeter edges matched to wall segments (meters).
        /// Set by <see cref="RoomDetector.ComputeEnclosureRatios"/>.
        /// </summary>
        public double WallCoverageM { get; set; }

        /// <summary>
        /// Test whether a 2D point lies inside this polygon using ray casting.
        /// </summary>
        public bool ContainsPoint(Vec2 point)
        {
            if (!InRing(point, Vertices)) return false;
            if (Holes != null)
                foreach (List<Vec2> h in Holes)
                    if (InRing(point, h)) return false;
            return true;
        }

        /// <summary>The outline followed by the holes' outlines.</summary>
        public IEnumerable<List<Vec2>> Rings()
        {
            yield return Vertices;
            if (Holes != null)
                foreach (List<Vec2> h in Holes) yield return h;
        }

        private static bool InRing(Vec2 point, List<Vec2> ring)
        {
            int n = ring.Count;
            if (n < 3) return false;

            bool inside = false;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                Vec2 vi = ring[i];
                Vec2 vj = ring[j];

                if ((vi.Y > point.Y) != (vj.Y > point.Y) &&
                    point.X < (vj.X - vi.X) * (point.Y - vi.Y) / (vj.Y - vi.Y) + vi.X)
                {
                    inside = !inside;
                }
            }
            return inside;
        }

        public override string ToString() => $"{Name} ({Vertices.Count} vertices, {Area:F1} m²)";

        /// <summary>
        /// Whether this room contains at least one speaker.
        /// Set by <see cref="RoomDetector.MarkRoomsWithSpeakers"/>.
        /// </summary>
        public bool ContainsSpeaker { get; set; }

        /// <summary>
        /// Ceiling height in metres above the floor; 0 = unknown, the calculation uses 3 m. Set by
        /// <see cref="JobInputBuilder.ApplyRoomSettings"/>.
        /// </summary>
        public double CeilingHeightM { get; set; }

        /// <summary>Where <see cref="CeilingHeightM"/> came from; null in jobs from before it was recorded.</summary>
        public CeilingHeightSource? CeilingSource { get; set; }

        /// <summary>
        /// What the room's ceiling is made of, in shares that add up to 1; a part without a material counts as the job's
        /// ceiling. Null = all of it does. Set by <see cref="JobInputBuilder.ApplyRoomSettings"/>.
        /// </summary>
        public List<CeilingPart> CeilingParts { get; set; }

        /// <summary>Where <see cref="CeilingParts"/> came from; null in jobs from before it was recorded.</summary>
        public CeilingSurfaceSource? CeilingSurfaceSource { get; set; }

        /// <summary>
        /// Absorption of the room's ceiling per band, its parts weighted by their shares;
        /// <paramref name="areaCeiling"/> where the material is not known.
        /// </summary>
        public double[] CeilingAbsorption(double[] areaCeiling)
        {
            if (CeilingParts == null || CeilingParts.Count == 0) return areaCeiling;
            double total = CeilingParts.Sum(p => p.Share);
            if (!(total > 0)) return areaCeiling;
            var result = new double[areaCeiling.Length];
            foreach (CeilingPart p in CeilingParts)
            {
                double[] a = p.Surface.HasValue ? OctaveBands.AbsorptionPresets[p.Surface.Value] : areaCeiling;
                for (int k = 0; k < result.Length; k++) result[k] += a[k] * (p.Share / total);
            }
            return result;
        }

        /// <summary>The room's own background noise per band (dB); null = the job's.</summary>
        public double[] BackgroundNoiseByBand { get; set; }

        /// <summary>
        /// Up to <paramref name="count"/> points spread over the room, clear of its walls; the first is the point
        /// farthest from any wall. Empty for a degenerate room.
        /// </summary>
        public List<Vec2> InteriorPoints(int count)
        {
            var inside = new List<(Vec2 P, double D)>();
            Vec2 min = BoundsMin, max = BoundsMax;
            const int n = 24;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    var p = new Vec2(min.X + (max.X - min.X) * (i + 0.5) / n, min.Y + (max.Y - min.Y) * (j + 0.5) / n);
                    if (ContainsPoint(p)) inside.Add((p, DistanceToOutline(p)));
                }
            var result = new List<Vec2>();
            if (inside.Count == 0 || count < 1) return result;

            // Each next point is the one farthest from the points taken so far and from the walls
            var best = inside.OrderByDescending(c => c.D).First();
            result.Add(best.P);
            var score = inside.Select(c => Math.Min(c.D * 2, Vec2.Distance(c.P, best.P))).ToArray();
            while (result.Count < count)
            {
                int k = 0;
                for (int i = 1; i < score.Length; i++) if (score[i] > score[k]) k = i;
                if (score[k] < 0.1) break;
                result.Add(inside[k].P);
                for (int i = 0; i < score.Length; i++) score[i] = Math.Min(score[i], Vec2.Distance(inside[i].P, inside[k].P));
            }
            return result;
        }

        /// <summary>
        /// Up to <paramref name="count"/> points that each stand for a like part of the room's area, unlike
        /// <see cref="InteriorPoints"/>, which keeps clear of the walls: how many of them lie under something tells its share
        /// (within about 0.05 for 36 points). Always the same ones for a room.
        /// </summary>
        public List<Vec2> EvenPoints(int count)
        {
            var result = new List<Vec2>();
            if (Vertices.Count < 3) return result;
            Vec2 min = BoundsMin, max = BoundsMax;
            // The R2 sequence: evenly spread at any count, and in line with no wall
            const double stepX = 0.7548776662466927, stepY = 0.5698402909980532;
            for (int i = 1; result.Count < count && i <= count * 50; i++)
            {
                var p = new Vec2(min.X + (max.X - min.X) * ((0.5 + i * stepX) % 1), min.Y + (max.Y - min.Y) * ((0.5 + i * stepY) % 1));
                if (ContainsPoint(p)) result.Add(p);
            }
            return result;
        }

        /// <summary>Metres to the nearest edge of the outline or of a hole.</summary>
        public double DistanceToOutline(Vec2 p)
        {
            double best = double.MaxValue;
            foreach (List<Vec2> ring in Rings())
                for (int i = 0; i < ring.Count; i++)
                {
                    Vec2 a = ring[i], ab = ring[(i + 1) % ring.Count] - a;
                    double len2 = ab.LengthSquared;
                    double t = len2 > 1e-18 ? Math.Max(0, Math.Min(1, Vec2.Dot(p - a, ab) / len2)) : 0;
                    best = Math.Min(best, Vec2.Distance(p, a + ab * t));
                }
            return best;
        }

        /// <summary>
        /// Test whether a 3D speaker position (projected to XY) lies inside this room.
        /// </summary>
        public bool ContainsSpeakerPosition(Vec3 pos)
        {
            return ContainsPoint(new Vec2(pos.X, pos.Y));
        }
    }
}
