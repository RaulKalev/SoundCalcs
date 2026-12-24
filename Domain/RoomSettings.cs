using System;
using System.Collections.Generic;
using System.Linq;

namespace SoundCalcs.Domain
{
    /// <summary>Where a room's ceiling height came from, most reliable first.</summary>
    public enum CeilingHeightSource
    {
        /// <summary>Nothing known: the 3 m default.</summary>
        Assumed,
        /// <summary>The highest ceiling speaker in the room.</summary>
        Speakers,
        /// <summary>The Revit room's own upper limit.</summary>
        RevitRoom,
        /// <summary>The floor or roof above the room.</summary>
        ModelSlab,
        /// <summary>A ceiling element above the room.</summary>
        ModelCeiling,
        /// <summary>Typed on the Room page.</summary>
        Entered
    }

    /// <summary>
    /// What the user set (or the model gave) for one room of an area. The rooms themselves are found from the walls at
    /// every run, so a room is recognised by a point inside it: walls can move without the values getting lost.
    /// </summary>
    public class RoomSettings
    {
        public double AnchorX { get; set; }
        public double AnchorY { get; set; }

        /// <summary>The Revit room's number and name; empty = the automatic name ("Room 3").</summary>
        public string Name { get; set; } = "";

        /// <summary>Ceiling height typed by the user (metres above the floor); null = automatic.</summary>
        public double? CeilingHeightM { get; set; }

        /// <summary>Ceiling height read from the model; null = not read or nothing found.</summary>
        public double? ModelHeightM { get; set; }

        /// <summary>What <see cref="ModelHeightM"/> was measured to (ModelCeiling, ModelSlab or RevitRoom).</summary>
        public CeilingHeightSource ModelHeightSource { get; set; } = CeilingHeightSource.ModelCeiling;

        /// <summary>The room's own background noise per band; null = the area's.</summary>
        public double[] BackgroundNoiseByBand { get; set; }

        public Vec2 Anchor => new Vec2(AnchorX, AnchorY);

        /// <summary>True when something here changes a calculation.</summary>
        public bool AffectsResults => CeilingHeightM.HasValue || ModelHeightM.HasValue || BackgroundNoiseByBand != null;

        public RoomSettings Clone()
        {
            var c = (RoomSettings)MemberwiseClone();
            c.BackgroundNoiseByBand = (double[])BackgroundNoiseByBand?.Clone();
            return c;
        }

        /// <summary>The settings whose point lies in <paramref name="room"/>, or null. The calculation and the Room page both use this.</summary>
        public static RoomSettings For(RoomPolygon room, IEnumerable<RoomSettings> settings) =>
            settings?.FirstOrDefault(s => s != null && room.ContainsPoint(s.Anchor));
    }

    /// <summary>What the model says about one room: read by RevitDataCollector.ReadRoomsFromModel.</summary>
    public class ModelRoomInfo
    {
        /// <summary>One entry per ray cast upwards that hit something: height above the floor, and whether it was a ceiling element.</summary>
        public List<(double HeightM, bool IsCeiling)> Hits { get; set; } = new List<(double, bool)>();

        /// <summary>Number of rays cast.</summary>
        public int RayCount { get; set; }

        /// <summary>The Revit room at the room's middle: name, area and upper limit above its floor (0 = none).</summary>
        public string RevitRoomName { get; set; } = "";
        public double RevitRoomAreaM2 { get; set; }
        public double RevitRoomHeightM { get; set; }

        /// <summary>Anything lower than this above the floor is not a ceiling (a landing, a raised floor).</summary>
        public const double MinCeilingM = 1.8;

        /// <summary>
        /// The room's height from the rays: the median height of the ceiling elements when at least half of the hits
        /// are ceilings, else the median of everything hit (a slab with a few ceiling islands or a sloped roof). At
        /// least half of the rays must hit something; else the Revit room's upper limit. Null when nothing is known.
        /// </summary>
        public (double HeightM, CeilingHeightSource Source)? Height()
        {
            var hits = Hits.Where(h => h.HeightM >= MinCeilingM).ToList();
            if (hits.Count > 0 && hits.Count * 2 >= RayCount)
            {
                var ceilings = hits.Where(h => h.IsCeiling).ToList();
                return ceilings.Count * 2 >= hits.Count
                    ? (Median(ceilings.Select(h => h.HeightM)), CeilingHeightSource.ModelCeiling)
                    : (Median(hits.Select(h => h.HeightM)), CeilingHeightSource.ModelSlab);
            }
            if (RevitRoomHeightM >= MinCeilingM) return (Math.Round(RevitRoomHeightM, 2), CeilingHeightSource.RevitRoom);
            return null;
        }

        private static double Median(IEnumerable<double> values)
        {
            var v = values.OrderBy(x => x).ToList();
            double m = v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
            return Math.Round(m, 2);
        }

        /// <summary>
        /// Stores this in the room's settings. What the user typed stays. The Revit room's name is only taken when it
        /// is about the same room (an open-plan area can hold several Revit rooms).
        /// </summary>
        public void ApplyTo(RoomSettings settings, RoomPolygon room)
        {
            var h = Height();
            settings.ModelHeightM = h?.HeightM;
            if (h != null) settings.ModelHeightSource = h.Value.Source;
            double a = room.EffectiveAreaM2, b = RevitRoomAreaM2;
            bool same = !string.IsNullOrWhiteSpace(RevitRoomName) && a > 0 && b > 0 && Math.Min(a, b) / Math.Max(a, b) >= 0.6;
            settings.Name = same ? RevitRoomName.Trim() : "";
        }
    }
}
