using System;
using System.Collections.Generic;
using System.Linq;

namespace SoundCalcs.Domain
{
    /// <summary>A speaker family type of the model that suggested speakers can become.</summary>
    public class PlaceableType
    {
        /// <summary>Element id of the type.</summary>
        public int TypeId { get; set; }
        public string FamilyName { get; set; } = "";
        public string TypeName { get; set; } = "";
        public string TypeKey => $"{FamilyName} : {TypeName}";

        /// <summary>What the family says about the speaker; null = nothing useful.</summary>
        public SpeakerFamilyData FamilyData { get; set; }

        /// <summary>Why it cannot be placed; null = it can.</summary>
        public string Problem { get; set; }
    }

    /// <summary>What is above a place in the model.</summary>
    public class CeilingAbove
    {
        /// <summary>Elevation of its underside.</summary>
        public double ElevationM { get; set; }

        /// <summary>Its tiles, when the model has them.</summary>
        public TileGrid Tiles { get; set; }
    }

    /// <summary>What placing speakers asks the model. Read by <c>Revit/SpeakerPlacer</c>; a made-up one in the tests.</summary>
    public interface IPlacementModel
    {
        /// <summary>The nearest ceiling, floor or roof over a point that is at least <paramref name="fromM"/> up; null = none.</summary>
        CeilingAbove Above(Vec2 at, double fromM);

        /// <summary>What stands in or on the ceiling at this elevation, inside this rectangle.</summary>
        IEnumerable<CeilingItem> InCeiling(Vec2 min, Vec2 max, double ceilingM);

        /// <summary>
        /// Distance from a point to the wall in this direction (unit vector); below zero when the wall's face is behind the point.
        /// Null = no wall within half a metre.
        /// </summary>
        double? ToWall(Vec3 from, Vec2 direction);
    }

    /// <summary>One suggested speaker and where it goes in the model.</summary>
    public class PlacementSpot
    {
        /// <summary>The key of the suggestion's speaker type.</summary>
        public string SuggestedKey { get; set; } = "";
        public Vec3 Position { get; set; }

        /// <summary>The way it faces: into the room for one on a wall, else down.</summary>
        public Vec3 Facing { get; set; } = new Vec3(0, 0, -1);
        public bool OnWall { get; set; }

        /// <summary>Turn in plan of a ceiling speaker, degrees: that of its ceiling's tiles.</summary>
        public double TurnDeg { get; set; }

        /// <summary>Elevation of the storey the speaker belongs to. In a room half a floor up that is not the room's own floor.</summary>
        public double LevelM { get; set; }
        public string LevelName { get; set; } = "";
        public string AbLine { get; set; } = "";
    }

    /// <summary>Where the speakers go, and what there is to say about it.</summary>
    public class PlacementPlan
    {
        public List<PlacementSpot> Spots { get; } = new List<PlacementSpot>();

        /// <summary>Speakers moved into the middle of a tile.</summary>
        public int InTiles { get; set; }

        /// <summary>Speakers that kept their place: no tiles are known there, or no free tile was near.</summary>
        public int WithoutTiles { get; set; }
        public int NoFreeTile { get; set; }

        /// <summary>Speakers at the height the calculation assumed, because the model has no ceiling there.</summary>
        public int WithoutCeiling { get; set; }

        /// <summary>What did not go as asked, for the status line; empty = nothing.</summary>
        public string Notes
        {
            get
            {
                var notes = new List<string>();
                if (WithoutTiles > 0) notes.Add($"{WithoutTiles} not in tiles: the ceiling's tiles are not known there.");
                if (NoFreeTile > 0) notes.Add($"{NoFreeTile} not in tiles: no free tile was near.");
                if (WithoutCeiling > 0) notes.Add($"No ceiling found in the model over {WithoutCeiling}: placed at the calculated height.");
                return string.Join(" ", notes);
            }
        }
    }

    /// <summary>
    /// Decides how the speakers of a suggested layout go into the model: which family, exactly where, at which height and on which
    /// level, and what the speaker list is afterwards. Revit-free; <c>Revit/SpeakerPlacer</c> carries it out.
    /// </summary>
    public static class SpeakerPlacement
    {
        /// <summary>A ceiling this far from the room's calculated height is still the room's.</summary>
        public const double SameCeilingM = 0.6;

        /// <summary>A level this far from the wanted elevation is that storey's.</summary>
        const double SameLevelM = 0.75;

        // ---- Which family ----

        /// <summary>
        /// The type of the model the suggestion was made with: the same one, or for a library product the family that says it is this
        /// product. Null = the user has to choose.
        /// </summary>
        public static PlaceableType TypeFor(SpeakerTypeGroup suggested, IEnumerable<PlaceableType> types, IEnumerable<SpeakerLibraryEntry> library)
        {
            var can = types.Where(t => t.Problem == null).ToList();
            PlaceableType same = can.FirstOrDefault(t => t.TypeKey == suggested.TypeKey);
            string product = suggested.Mapping?.Product;
            if (same != null || string.IsNullOrEmpty(product)) return same;
            var all = library?.ToList();
            return can.FirstOrDefault(t => string.Equals(SpeakerLibrary.FindForFamily(all, t.FamilyData)?.Name, product, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Said before placing a suggestion as a type that is not the one it was calculated with, when that shows; else empty.
        /// </summary>
        public static string DataNote(SpeakerTypeGroup suggested, PlaceableType type, IEnumerable<SpeakerTypeGroup> list, IEnumerable<SpeakerLibraryEntry> library)
        {
            if (type == null || type.TypeKey == suggested.TypeKey) return "";
            if (OwnData(list, type.TypeKey) != null)
                return "This type has speaker data of its own in this area. The results will follow those.";
            string product = suggested.Mapping?.Product, says = SpeakerLibrary.FindForFamily(library, type.FamilyData)?.Name;
            return says == null || string.IsNullOrEmpty(product) || string.Equals(says, product, StringComparison.OrdinalIgnoreCase) ? ""
                : $"The family says it is {says}, the layout was made with {product}.";
        }

        static SpeakerProfileMapping OwnData(IEnumerable<SpeakerTypeGroup> list, string typeKey) =>
            list.FirstOrDefault(g => g.TypeKey == typeKey && g.Mapping != null && !g.Mapping.IsDefault)?.Mapping;

        // ---- Where ----

        /// <param name="groups">The area's speaker types; the suggested speakers among them are placed.</param>
        /// <param name="rooms">The area's rooms with their heights.</param>
        /// <param name="existing">Speakers of the model by the suggestion's type key: those of the type it becomes. They show how high the family sits.</param>
        /// <param name="inTiles">Move ceiling speakers into the middle of the ceiling's tiles.</param>
        /// <param name="shown">Tiles the user showed: a room's are used instead of what the model says.</param>
        public static PlacementPlan Plan(IEnumerable<SpeakerTypeGroup> groups, IList<RoomPolygon> rooms,
            IDictionary<string, List<SpeakerInstance>> existing, bool inTiles, IList<ShownTiles> shown, IPlacementModel model)
        {
            var plan = new PlacementPlan();
            foreach (SpeakerTypeGroup g in groups)
            {
                var suggested = g.Instances.Where(i => i.IsSuggested).ToList();
                if (suggested.Count == 0) continue;
                bool onWall = JobInputBuilder.IsAimAdjustable(g.Mapping?.ProfileSource ?? ProfileSourceType.SimpleConical);
                double below = onWall ? 0 : BelowCeiling(existing != null && existing.TryGetValue(g.TypeKey, out var same) ? same : null, model);
                foreach (var inRoom in suggested.GroupBy(s => RoomAt(rooms, s.Position)))
                {
                    RoomPolygon room = inRoom.Key < 0 ? null : rooms[inRoom.Key];
                    List<PlacementSpot> spots = inRoom.Select(s => new PlacementSpot
                    {
                        SuggestedKey = g.TypeKey, Position = s.Position, OnWall = onWall, AbLine = s.AbLine ?? "", LevelName = s.LevelName ?? "",
                        Facing = JobInputBuilder.ResolveFacing(g.Mapping?.ProfileSource ?? ProfileSourceType.SimpleConical, s.FacingDirection),
                        LevelM = s.LevelElevationM - (room?.RaisedM ?? 0)
                    }).ToList();
                    if (onWall) foreach (PlacementSpot s in spots) ToWall(s, room, model);
                    else ToCeiling(plan, spots, room, inRoom.First().LevelElevationM, below, inTiles, TilesShownIn(room, shown), model);
                    plan.Spots.AddRange(spots);
                }
            }
            return plan;
        }

        static int RoomAt(IList<RoomPolygon> rooms, Vec3 p)
        {
            for (int i = 0; i < rooms.Count; i++) if (rooms[i].ContainsSpeakerPosition(p)) return i;
            return -1;
        }

        static TileGrid TilesShownIn(RoomPolygon room, IEnumerable<ShownTiles> shown) =>
            room == null ? null : shown?.LastOrDefault(t => t.IsIn(room))?.Tiles;

        static void ToCeiling(PlacementPlan plan, List<PlacementSpot> spots, RoomPolygon room, double floorM, double belowM,
            bool inTiles, TileGrid shown, IPlacementModel model)
        {
            bool assumed = !(room?.CeilingHeightM > 0.5);
            double from = floorM + ModelRoomInfo.MinCeilingM;
            double roomCeiling = floorM + (assumed ? Compute.SPLCalculator.DefaultCeilingHeightM : room.CeilingHeightM);
            // Another storey's floor over a hall, or what is over a gap in the ceiling, is not the room's ceiling
            CeilingAbove Over(Vec2 p)
            {
                CeilingAbove c = model.Above(p, from);
                return c != null && (assumed || Math.Abs(c.ElevationM - roomCeiling) <= SameCeilingM) ? c : null;
            }

            var over = spots.Select(s => Over(Plan2(s.Position))).ToList();
            if (inTiles)
            {
                // Two ceilings in one room have tiles of their own
                var byGrid = Enumerable.Range(0, spots.Count).GroupBy(i => shown ?? over[i]?.Tiles).ToList();
                foreach (var part in byGrid)
                {
                    if (part.Key == null || room == null) { plan.WithoutTiles += part.Count(); continue; }
                    double ceiling = part.Select(i => over[i]?.ElevationM ?? roomCeiling).Average();
                    var edge = new Vec2(1, 1) * (CeilingTiles.MostMoveM + part.Key.SizeAlong + part.Key.SizeAcross);
                    List<CeilingItem> items = model.InCeiling(room.BoundsMin - edge, room.BoundsMax + edge, ceiling).ToList();
                    List<Vec2?> middles = CeilingTiles.Align(part.Select(i => Plan2(spots[i].Position)).ToList(), part.Key, room, items);
                    foreach (var (i, to) in part.Zip(middles, (i, to) => (i, to)))
                    {
                        if (to == null) { plan.NoFreeTile++; continue; }
                        plan.InTiles++;
                        spots[i].TurnDeg = part.Key.TurnDeg;
                        spots[i].Position = new Vec3(to.Value.X, to.Value.Y, spots[i].Position.Z);
                        over[i] = Over(to.Value) ?? over[i];
                    }
                }
            }

            for (int i = 0; i < spots.Count; i++)
            {
                Vec3 p = spots[i].Position;
                // One at a height the user gave hangs there, unless the ceiling is lower than that
                bool atCeiling = p.Z > roomCeiling - 0.01;
                if (over[i] == null) { if (atCeiling) plan.WithoutCeiling++; }
                else if (atCeiling || p.Z > over[i].ElevationM - belowM) spots[i].Position = new Vec3(p.X, p.Y, over[i].ElevationM - belowM);
            }
        }

        static Vec2 Plan2(Vec3 p) => new Vec2(p.X, p.Y);

        /// <summary>
        /// How far under the ceiling this family's insertion point sits (a recessed one is often drawn from its front), from the
        /// speakers of the type that are in the model. 0 when there are none or they do not agree.
        /// </summary>
        public static double BelowCeiling(IEnumerable<SpeakerInstance> existing, IPlacementModel model)
        {
            const double most = 0.35, agree = 0.015;
            var found = new List<double>();
            foreach (SpeakerInstance s in (existing ?? Enumerable.Empty<SpeakerInstance>()).Take(15))
                if (model.Above(Plan2(s.Position), s.Position.Z - 0.05) is CeilingAbove c && c.ElevationM - s.Position.Z <= most)
                    found.Add(c.ElevationM - s.Position.Z);
            if (found.Count == 0) return 0;
            found.Sort();
            double middle = found[(found.Count - 1) / 2];
            return found.Count(d => Math.Abs(d - middle) <= agree) * 2 > found.Count && Math.Abs(middle) > 0.002 ? middle : 0;
        }

        /// <summary>Puts a wall speaker on the face of the model's wall: the suggestion keeps 5 cm from where it takes the wall to be.</summary>
        static void ToWall(PlacementSpot spot, RoomPolygon room, IPlacementModel model)
        {
            var outward = new Vec2(-spot.Facing.X, -spot.Facing.Y).Normalized();
            double? distance = model.ToWall(spot.Position, outward);
            if (distance == null) return;
            // On the outline itself it would belong to no room (the lines can run along the wall's face)
            foreach (double d in new[] { distance.Value, distance.Value - 0.01 })
            {
                Vec2 at = Plan2(spot.Position) + outward * d;
                if (room != null && (!room.ContainsPoint(at) || room.DistanceToOutline(at) < 0.005)) continue;
                spot.Position = new Vec3(at.X, at.Y, spot.Position.Z);
                return;
            }
        }

        /// <summary>
        /// Which of the model's levels a speaker is placed on: the one its suggestion or the model's other speakers are on when it is at
        /// that elevation, else the nearest. Index into <paramref name="levels"/>; −1 without levels.
        /// </summary>
        public static int LevelFor(PlacementSpot spot, IList<(string Name, double ElevationM)> levels, IEnumerable<string> usedBySpeakers)
        {
            var names = new HashSet<string>(usedBySpeakers ?? Enumerable.Empty<string>());
            int Rank(int i) => Math.Abs(levels[i].ElevationM - spot.LevelM) > SameLevelM ? 3
                : levels[i].Name == spot.LevelName && spot.LevelName.Length > 0 ? 0 : names.Contains(levels[i].Name) ? 1 : 2;
            return Enumerable.Range(0, levels.Count).OrderBy(Rank).ThenBy(i => Math.Abs(levels[i].ElevationM - spot.LevelM)).DefaultIfEmpty(-1).First();
        }

        // ---- Which way a wall speaker's family looks ----

        /// <summary>
        /// The way a wall speaker's body stands off its insertion point, in degrees, for a family drawn at turn 0: that way goes into the
        /// room. Null when the point is about in the middle of the body, which says nothing.
        /// </summary>
        public static double? BodyDirectionDeg(double minX, double maxX, double minY, double maxY)
        {
            double Side(double min, double max) => max - min > 1e-6 ? (max + min) / 2 / (max - min) : 0;
            double x = Side(minX, maxX), y = Side(minY, maxY);
            if (Math.Max(Math.Abs(x), Math.Abs(y)) < 0.3) return null;
            return Math.Abs(x) > Math.Abs(y) ? (x > 0 ? 0 : 180) : (y > 0 ? 90 : -90);
        }

        /// <summary>How far a body reaches back from its insertion point against <paramref name="directionDeg"/>: that far the point stands off the wall.</summary>
        public static double BehindM(double minX, double maxX, double minY, double maxY, double directionDeg)
        {
            double a = directionDeg * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a);
            double back = -new[] { minX * c + minY * s, maxX * c + minY * s, minX * c + maxY * s, maxX * c + maxY * s }.Min();
            return back > 0.002 && back < 0.5 ? back : 0;
        }

        // ---- The speakers already there ----

        /// <summary>
        /// The speakers of the model that stand in the rooms the suggestion is for: it was made without them, but they are still there.
        /// </summary>
        public static List<SpeakerInstance> StandingThere(IEnumerable<SpeakerTypeGroup> groups, IList<RoomPolygon> rooms, IEnumerable<SpeakerInstance> inModel)
        {
            var suggested = groups.SelectMany(g => g.Instances).Where(i => i.IsSuggested).Select(i => RoomAt(rooms, i.Position)).Where(i => i >= 0).Distinct().ToList();
            return inModel.Where(s => !s.IsSuggested && suggested.Contains(RoomAt(rooms, s.Position)) && JobInputBuilder.IsOnFloorOf(s, rooms[RoomAt(rooms, s.Position)])).ToList();
        }

        // ---- The list afterwards ----

        /// <summary>
        /// The speaker list with the placed speakers in place of the suggested ones. They keep the data the layout was calculated with,
        /// unless their type has data of its own in the list.
        /// </summary>
        /// <param name="placedAs">The suggestion's type key → the type it became.</param>
        /// <param name="placed">The new speakers as read from the model.</param>
        /// <param name="gone">Element ids of speakers deleted along with it.</param>
        public static List<SpeakerTypeGroup> Swap(IEnumerable<SpeakerTypeGroup> groups, IDictionary<string, string> placedAs,
            IEnumerable<SpeakerInstance> placed, ICollection<int> gone = null)
        {
            List<SpeakerTypeGroup> before = groups.Select(g => g.Clone()).ToList(), after = before.Select(g => g.Clone()).ToList();
            foreach (SpeakerTypeGroup g in after)
                g.Instances.RemoveAll(i => i.IsSuggested && placedAs.ContainsKey(g.TypeKey) || gone != null && gone.Contains(i.ElementId));

            foreach (SpeakerTypeGroup fresh in ModelSync.GroupByType(placed, _ => null))
            {
                SpeakerTypeGroup g = after.FirstOrDefault(x => x.TypeKey == fresh.TypeKey);
                SpeakerProfileMapping own = OwnData(before, fresh.TypeKey);
                if (g == null) after.Add(g = fresh);
                else { g.Instances.AddRange(fresh.Instances); g.FamilyData = fresh.FamilyData ?? g.FamilyData; }
                SpeakerTypeGroup from = before.FirstOrDefault(b => placedAs.TryGetValue(b.TypeKey, out string to) && to == fresh.TypeKey);
                g.Mapping = own ?? from?.Mapping.Clone() ?? g.Mapping;
                g.Mapping.TypeKey = g.TypeKey;
            }
            after.RemoveAll(g => g.Instances.Count == 0);
            return after.OrderBy(g => g.TypeKey, StringComparer.Ordinal).ToList();
        }
    }

    /// <summary>Tiles the user showed by clicking the corners of one.</summary>
    public class ShownTiles
    {
        /// <summary>A point in the room they are for, and the elevation of its floor: another storey has other ceilings.</summary>
        public Vec2 At { get; set; }
        public double FloorM { get; set; }
        public TileGrid Tiles { get; set; }

        public bool IsIn(RoomPolygon room) => Math.Abs(room.FloorElevationM - FloorM) < 0.5 && room.ContainsPoint(At);
    }
}
