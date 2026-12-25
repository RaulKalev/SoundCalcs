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

        /// <summary>The ceiling's material chosen for this room; null = automatic.</summary>
        public WallAbsorptionPreset? CeilingSurface { get; set; }

        /// <summary>The ceilings read from the model above the room; null = not read or nothing found.</summary>
        public List<CeilingPart> ModelCeiling { get; set; }

        /// <summary>What <see cref="ModelCeiling"/> was read from (ModelCeiling, RoomFinish or ModelSlab).</summary>
        public CeilingSurfaceSource ModelCeilingSource { get; set; } = CeilingSurfaceSource.ModelCeiling;

        /// <summary>The room's own background noise per band; null = the area's.</summary>
        public double[] BackgroundNoiseByBand { get; set; }

        public Vec2 Anchor => new Vec2(AnchorX, AnchorY);

        /// <summary>True when something here changes a calculation.</summary>
        public bool AffectsResults => CeilingHeightM.HasValue || ModelHeightM.HasValue || BackgroundNoiseByBand != null ||
            CeilingSurface.HasValue || ModelCeiling != null;

        /// <summary>A ceiling this much (m) under the floor or roof above is a suspended one.</summary>
        public const double SuspendedM = 0.3;

        /// <summary>
        /// Whether what was read above the room is its ceiling. The floor or roof above only is when the ceiling was not found
        /// or typed lower: then a suspended ceiling is missing from the model, and nobody in the room sees the concrete above it.
        /// </summary>
        public bool ModelCeilingCounts(double ceilingHeightM) => ModelCeiling != null && ModelCeiling.Count > 0 &&
            !(ModelCeilingSource == CeilingSurfaceSource.ModelSlab && ModelHeightM - ceilingHeightM > SuspendedM);

        public RoomSettings Clone()
        {
            var c = (RoomSettings)MemberwiseClone();
            c.BackgroundNoiseByBand = (double[])BackgroundNoiseByBand?.Clone();
            c.ModelCeiling = ModelCeiling?.Select(p => p.Clone()).ToList();
            return c;
        }

        /// <summary>The settings whose point lies in <paramref name="room"/>, or null. The calculation and the Room page both use this.</summary>
        public static RoomSettings For(RoomPolygon room, IEnumerable<RoomSettings> settings) =>
            settings?.FirstOrDefault(s => s != null && room.ContainsPoint(s.Anchor));
    }

    /// <summary>What the model says about one room: read by RevitDataCollector.ReadRoomsFromModel.</summary>
    public class ModelRoomInfo
    {
        /// <summary>One entry per ray cast upwards that hit something, see <see cref="Add"/>.</summary>
        public List<CeilingHit> Hits { get; set; } = new List<CeilingHit>();

        /// <summary>Number of rays cast.</summary>
        public int RayCount { get; set; }

        /// <summary>The Revit room at the room's middle: name, area and upper limit above its floor (0 = none).</summary>
        public string RevitRoomName { get; set; } = "";
        public double RevitRoomAreaM2 { get; set; }
        public double RevitRoomHeightM { get; set; }

        /// <summary>The Revit room's "Ceiling Finish", as the architect wrote it.</summary>
        public string RevitRoomCeilingFinish { get; set; } = "";

        /// <summary>The same ceiling drawn in two models lies within this height of itself.</summary>
        public const double SameCeilingM = 0.05;

        // What the rays well inside the room met, when many more told the shares, see LookUp
        private ModelRoomInfo _inside;

        /// <summary>
        /// Looks up from points spread over the room: a few well inside it, and where they meet several kinds, many that each
        /// stand for a like part of the room, so that the shares are right. The height stays that of the few: near its walls a
        /// room can lie under a shaft or a landing beside it, and a small opening must not make it a hall.
        /// </summary>
        /// <param name="ray">What a ray from a point meets, see <see cref="Add"/>; empty for nothing.</param>
        public void LookUp(RoomPolygon room, Func<Vec2, IEnumerable<CeilingHit>> ray)
        {
            _inside = null;
            // More in a large room: its ceiling can be made up of several kinds
            Look(room.InteriorPoints(Math.Max(7, Math.Min(19, (int)(5 + room.EffectiveAreaM2 / 50)))), ray);
            if (Hits.Select(h => (h.IsCeiling, CeilingMaterialEstimator.CleanName(h.TypeName).ToLowerInvariant())).Distinct().Count() < 2) return;
            _inside = new ModelRoomInfo { Hits = Hits, RayCount = RayCount };
            Look(room.EvenPoints(MixedRays), ray);
        }

        private const int MixedRays = 36;

        private void Look(List<Vec2> points, Func<Vec2, IEnumerable<CeilingHit>> ray)
        {
            Hits = new List<CeilingHit>();
            RayCount = points.Count;
            foreach (Vec2 p in points) Add(ray(p));
        }

        /// <summary>
        /// Adds what one ray met, lowest first: the lowest counts. When its material is unknown, another of the same kind
        /// at the same height tells it (the architect's model has the shape, the interior designer's the finish).
        /// </summary>
        public void Add(IEnumerable<CeilingHit> met)
        {
            List<CeilingHit> all = met.Where(h => h.HeightM >= MinCeilingM).OrderBy(h => h.HeightM).ToList();
            if (all.Count == 0) return;
            CeilingHit lowest = all[0];
            CeilingHit told = all.FirstOrDefault(h => h.IsCeiling == lowest.IsCeiling && h.HeightM <= lowest.HeightM + SameCeilingM &&
                CeilingMaterialEstimator.Estimate(h) != null) ?? lowest;
            told.HeightM = lowest.HeightM;
            Hits.Add(told);
        }

        /// <summary>Anything lower than this above the floor is not a ceiling (a landing, a raised floor).</summary>
        public const double MinCeilingM = 1.8;

        /// <summary>
        /// The room's height from the rays: the median height of the ceiling elements when at least half of the hits
        /// are ceilings, else the median of everything hit (a slab with a few ceiling islands or a sloped roof). At
        /// least half of the rays must hit something; else the Revit room's upper limit. Null when nothing is known.
        /// </summary>
        public (double HeightM, CeilingHeightSource Source)? Height()
        {
            var hits = (_inside ?? this).Hits.Where(h => h.HeightM >= MinCeilingM).ToList();
            if (hits.Count > 0 && hits.Count * 2 >= (_inside ?? this).RayCount)
            {
                var ceilings = hits.Where(h => h.IsCeiling).ToList();
                return ceilings.Count * 2 >= hits.Count
                    ? (Median(ceilings.Select(h => h.HeightM)), CeilingHeightSource.ModelCeiling)
                    : (Median(hits.Select(h => h.HeightM)), CeilingHeightSource.ModelSlab);
            }
            if (RevitRoomHeightM >= MinCeilingM) return (Math.Round(RevitRoomHeightM, 2), CeilingHeightSource.RevitRoom);
            return null;
        }

        /// <summary>
        /// What the room's ceiling is made of: the ceiling elements, when the height was measured to them; else the Revit
        /// room's finish, when that names a material; else the floor or roof above. A finish also tells what a ceiling
        /// element of unknown material is. Null when nothing is known.
        /// </summary>
        /// <param name="sameRoom">The Revit room is about this room, not one of several in it.</param>
        public (List<CeilingPart> Parts, CeilingSurfaceSource Source)? Ceiling(bool sameRoom)
        {
            CeilingHeightSource? height = Height()?.Source;
            string finish = sameRoom ? (RevitRoomCeilingFinish ?? "").Trim() : "";
            WallAbsorptionPreset? finished = CeilingMaterialEstimator.FromText(finish);

            List<CeilingPart> parts = null;
            if (height == CeilingHeightSource.ModelCeiling || height == CeilingHeightSource.ModelSlab)
            {
                List<CeilingHit> Counting(ModelRoomInfo of) => of.Hits.Where(h => h.HeightM >= MinCeilingM && (h.IsCeiling || height == CeilingHeightSource.ModelSlab)).ToList();
                List<CeilingHit> counting = Counting(this);
                parts = Parts(counting.Count == 0 && _inside != null ? Counting(_inside) : counting);
            }
            bool known = parts != null && parts.Any(p => p.Surface.HasValue);
            if (finished.HasValue && !(known && height == CeilingHeightSource.ModelCeiling))
                return (new List<CeilingPart> { new CeilingPart { Name = finish, Surface = finished } }, CeilingSurfaceSource.RoomFinish);
            if (parts == null)   // the finish names something, though not what it is made of: the user can say
                return finish.Length == 0 ? ((List<CeilingPart>, CeilingSurfaceSource)?)null
                    : (new List<CeilingPart> { new CeilingPart { Name = finish } }, CeilingSurfaceSource.RoomFinish);
            return (parts, height == CeilingHeightSource.ModelCeiling ? CeilingSurfaceSource.ModelCeiling : CeilingSurfaceSource.ModelSlab);
        }

        private static List<CeilingPart> Parts(List<CeilingHit> hits) =>
            hits.Select(h => (Name: CeilingMaterialEstimator.CleanName(h.TypeName), Surface: CeilingMaterialEstimator.Estimate(h)))
                .GroupBy(h => (h.Name.ToLowerInvariant(), h.Surface))
                .Select(g => new CeilingPart { Name = g.First().Name, Surface = g.Key.Surface, Share = Math.Round((double)g.Count() / hits.Count, 4) })
                .OrderByDescending(p => p.Share).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();

        private static double Median(IEnumerable<double> values)
        {
            var v = values.OrderBy(x => x).ToList();
            double m = v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
            return Math.Round(m, 2);
        }

        /// <summary>
        /// Stores this in the room's settings. What the user typed or chose stays. The Revit room's name is only taken when it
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
            var c = Ceiling(same);
            settings.ModelCeiling = c?.Parts;
            if (c != null) settings.ModelCeilingSource = c.Value.Source;
        }
    }
}
