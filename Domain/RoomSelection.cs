using System.Collections.Generic;
using System.Linq;

namespace SoundCalcs.Domain
{
    /// <summary>Where a calculation room's outline came from.</summary>
    public enum RoomSelectionSource
    {
        /// <summary>A Revit Room element (host or linked model): its finish-face boundary.</summary>
        RevitRoom,

        /// <summary>The room the detected / traced walls enclose around the picked point.</summary>
        Walls
    }

    /// <summary>
    /// The one room of an area the calculation is limited to. The whole layout (boundary, walls, every room's volume
    /// and reverberant field) still goes into the calculation; only the listener points are limited to this room, so
    /// its levels are the same as in a run over the whole boundary. Null on an area = calculate the whole boundary.
    /// </summary>
    public class RoomSelection
    {
        /// <summary>"101 Office" for a Revit room, "Room at (12.3, 4.5)" for a wall room.</summary>
        public string Name { get; set; } = "";

        public RoomSelectionSource Source { get; set; }

        /// <summary>The point picked in the plan (metres, model coordinates): what Refresh looks the room up at again.</summary>
        public double PickX { get; set; }
        public double PickY { get; set; }

        /// <summary>The Revit Room's element id (in the linked model for a linked room); 0 for a wall room.</summary>
        public int ElementId { get; set; }

        /// <summary>The link instance the Revit Room is in; 0 = the host model.</summary>
        public int LinkInstanceId { get; set; }

        /// <summary>The room's outline (with holes) at the time it was picked or last refreshed.</summary>
        public RoomPolygon Polygon { get; set; }

        public Vec2 PickPoint => new Vec2(PickX, PickY);

        public RoomSelection Clone()
        {
            var c = (RoomSelection)MemberwiseClone();
            c.Polygon = Polygon?.Clone();
            return c;
        }

        /// <summary>"101 Office, 24 m²" for the Model page and the Run checklist.</summary>
        public string Summary =>
            Polygon == null ? Name : $"{Name}, {Polygon.Area:F0} m²";

        /// <summary>True when the outline is usable (3+ vertices, some area).</summary>
        public bool IsValid => Polygon != null && Polygon.Vertices != null && Polygon.Vertices.Count >= 3 && Polygon.Area > 0.01;

        /// <summary>
        /// A room polygon from boundary loops as Revit gives them (metres): the loop with the largest area is the
        /// outline, every other loop a hole (a column or shaft inside the room). Null when no loop has 3+ points.
        /// Consecutive duplicate points (curve ends meeting) are dropped.
        /// </summary>
        public static RoomPolygon PolygonFromLoops(IEnumerable<List<Vec2>> loops, double floorElevationM, string name)
        {
            var rings = new List<List<Vec2>>();
            foreach (List<Vec2> loop in loops ?? Enumerable.Empty<List<Vec2>>())
            {
                if (loop == null) continue;
                var ring = new List<Vec2>();
                foreach (Vec2 p in loop)
                    if (ring.Count == 0 || Vec2.Distance(ring[ring.Count - 1], p) > 1e-6) ring.Add(p);
                if (ring.Count > 1 && Vec2.Distance(ring[0], ring[ring.Count - 1]) <= 1e-6) ring.RemoveAt(ring.Count - 1);
                if (ring.Count >= 3) rings.Add(ring);
            }
            if (rings.Count == 0) return null;

            List<Vec2> outer = rings.OrderByDescending(r => System.Math.Abs(new RoomPolygon { Vertices = r }.SignedArea)).First();
            return new RoomPolygon
            {
                Vertices = outer,
                Holes = rings.Where(r => !ReferenceEquals(r, outer)).ToList(),
                FloorElevationM = floorElevationM,
                Name = string.IsNullOrWhiteSpace(name) ? "Room" : name.Trim()
            };
        }
    }
}
