using System;
using System.Collections.Generic;
using System.Linq;

namespace SoundCalcs.Domain
{
    /// <summary>
    /// Revit-free steps used to turn picked speakers, detail-line walls and the
    /// boundary polygon into an <see cref="AcousticJobInput"/>. Shared by
    /// <c>MainViewModel</c> and the headless harness so both build identical jobs.
    /// </summary>
    public static class JobInputBuilder
    {
        /// <summary>
        /// Detail-line walls are extended by this much at each end to bridge small
        /// gaps at corners and T-junctions where endpoints don't connect perfectly.
        /// </summary>
        public const double WallEndExtensionM = 0.10;

        /// <summary>
        /// Facing direction sent to the compute engine. Wall-mounted speakers aim
        /// along their per-instance drag line, tilted down by <paramref name="tiltDownDeg"/>; omni / conical speakers
        /// are ceiling-mounted and always aim straight down.
        /// </summary>
        public static Vec3 ResolveFacing(ProfileSourceType profileSource, Vec3 instanceFacing, double tiltDownDeg = 0)
        {
            if (IsAimAdjustable(profileSource))
            {
                double hx = instanceFacing.X;
                double hy = instanceFacing.Y;
                double hLen = Math.Sqrt(hx * hx + hy * hy);
                if (hLen < 1e-6) { hx = 1.0; hy = 0.0; hLen = 1.0; }
                if (tiltDownDeg == 0) return new Vec3(hx / hLen, hy / hLen, 0);
                // 89° at most: straight down would lose the direction the speaker faces
                double tilt = Math.Max(-89, Math.Min(89, tiltDownDeg)) * Math.PI / 180;
                return new Vec3(hx / hLen * Math.Cos(tilt), hy / hLen * Math.Cos(tilt), -Math.Sin(tilt));
            }

            return new Vec3(0, 0, -1);
        }

        /// <summary>
        /// Whether the user's horizontal aim (drag in the viewer, stored in Revit) affects
        /// the calculation. Only wall-mounted speakers aim horizontally; omni and ceiling
        /// cone speakers always point straight down, so rotating them has no effect.
        /// </summary>
        public static bool IsAimAdjustable(ProfileSourceType profileSource) =>
            profileSource == ProfileSourceType.WallMounted;

        /// <summary>
        /// The whole job for an area: its speakers (on the chosen line), rooms, listener points, walls and room settings.
        /// The caller fills in the ids. The input shares no speaker data, room or wall with the area.
        /// </summary>
        public static AcousticJobInput BuildForArea(AnalysisArea area, CalculationQuality quality)
        {
            AnalysisSettings settings = area.Settings.Clone();

            var sources = new List<ComputeSource>();
            foreach (SpeakerTypeGroup g in area.SpeakerGroups)
            {
                SpeakerProfileMapping mapping = (g.Mapping ?? new SpeakerProfileMapping()).Clone();
                foreach (SpeakerInstance inst in g.Instances.Where(i => IsIncluded(i, area.SpeakerLineFilter)))
                    sources.Add(new ComputeSource
                    {
                        Position = inst.Position,
                        FacingDirection = ResolveFacing(mapping.ProfileSource, inst.FacingDirection, mapping.TiltDownDeg),
                        Profile = mapping,
                        ElementId = inst.ElementId,
                        TypeName = $"{g.FamilyName} : {g.TypeName}"
                    });
            }

            // Openings ("Open (No Wall)") and low screens don't enclose a room.
            List<WallSegment2D> enclosing = EnclosingSegments(area.WallGroups);

            // The boundary is split into the rooms its walls form (plus the open remainder), each with its own volume and
            // reverberant field. With a picked room the whole layout is still calculated as one acoustic system, but only
            // at that room's listener points: the slow part, so a room of a large floor takes a fraction of the time.
            var (rooms, receivers) = BuildRoomsAndReceivers(area.BoundaryRooms, enclosing, settings, area.SelectedRoom);
            RoomDetector.ComputeEnclosureRatios(rooms, enclosing);
            ApplyRoomSettings(rooms, CeilingSpeakers(area.SpeakerGroups), area.RoomSettings, area.CeilingTypes);

            var environment = new EnvironmentSettings
            {
                BackgroundNoiseDb = settings.BackgroundNoiseDb,
                RT60ByBand = settings.RT60ByBand,
                BackgroundNoiseByBand = settings.BackgroundNoiseByBand,
                RelativeHumidityPct = settings.RelativeHumidityPct,
                FloorSurface = settings.FloorSurface,
                CeilingSurface = settings.CeilingSurface
            };
            if (settings.AutoRt60PerRoom)
                EstimateRoomRt60s(rooms, area.WallGroups.Select(g => new WallLines
                    {
                        Segments = g.Segments,
                        Absorption = (g.WallType ?? WallTypeCatalog.Default).AbsorptionByBand,
                        Enclosing = IsEnclosing(g)
                    }).ToList(),
                    SurfaceMaterialCatalog.Find(SurfaceMaterialCatalog.FloorOptions, settings.FloorSurface).AbsorptionByBand,
                    SurfaceMaterialCatalog.Find(SurfaceMaterialCatalog.CeilingOptions, settings.CeilingSurface).AbsorptionByBand,
                    settings.Occupants, environment.TemperatureC, settings.RelativeHumidityPct);

            return new AcousticJobInput
            {
                AreaId = area.Id,
                AreaName = area.Name,
                Settings = settings,
                SpeakerLineFilter = area.SpeakerLineFilter,
                Sources = sources,
                Receivers = receivers,
                Rooms = rooms,
                Walls = BuildWalls(area.WallGroups),
                Quality = quality,
                Environment = environment
            };
        }

        /// <summary>Whether a run with this A/B filter includes the speaker.</summary>
        public static bool IsIncluded(SpeakerInstance speaker, SpeakerLineFilterType filter) =>
            filter == SpeakerLineFilterType.Both || IsOnLine(speaker.AbLine, filter == SpeakerLineFilterType.ALine ? "A" : "B");

        /// <summary>The wall lines that form rooms (<see cref="IsEnclosing(WallLineGroup)"/>).</summary>
        public static List<WallSegment2D> EnclosingSegments(IEnumerable<WallLineGroup> groups) =>
            groups.Where(IsEnclosing).SelectMany(g => g.Segments).ToList();

        /// <summary>
        /// The speakers whose height tells the ceiling's (<see cref="ApplyRoomSettings"/>): not the wall-mounted ones, nor
        /// suggested ones, which were given their height from the ceiling.
        /// </summary>
        public static IEnumerable<SpeakerInstance> CeilingSpeakers(IEnumerable<SpeakerTypeGroup> groups) =>
            groups.Where(g => g.Mapping?.ProfileSource != ProfileSourceType.WallMounted)
                .SelectMany(g => g.Instances).Where(i => !i.IsSuggested);

        /// <summary>
        /// True for the "Open (No Wall)" type: it neither blocks, reflects nor encloses.
        /// </summary>
        public static bool IsOpening(WallTypeInfo wallType) =>
            wallType != null && wallType.Surface == WallAbsorptionPreset.Open;

        /// <summary>
        /// The compute walls of the wall groups: each group's type, own sound insulation values, height and obstacle mark
        /// on every one of its segments.
        /// </summary>
        public static List<ComputeWall> BuildWalls(IEnumerable<WallLineGroup> groups)
        {
            var walls = new List<ComputeWall>();
            foreach (WallLineGroup g in groups)
                foreach (WallSegment2D seg in g.Segments)
                {
                    ComputeWall w = ToComputeWall(seg, g.WallType, g.HeightM);
                    if (g.HasOwnInsulation)
                    {
                        w.StcRating = g.Rating;
                        w.InsulationByBand = (double[])g.InsulationByBand.Clone();
                    }
                    w.IsObstacle = g.IsObstacle;
                    walls.Add(w);
                }
            return walls;
        }

        /// <summary>
        /// Convert a detail-line wall segment into a compute wall with the sound insulation and surface
        /// material of its assigned wall type (null = no type: STC 0, default surface).
        /// </summary>
        public static ComputeWall ToComputeWall(WallSegment2D seg, WallTypeInfo wallType, double heightM = 0)
        {
            ComputeWall w = ToComputeWall(seg, wallType?.StcRating ?? 0);
            if (wallType != null)
            {
                w.InsulationByBand = (double[])wallType.InsulationByBand.Clone();
                w.AbsorptionByBand = (double[])wallType.AbsorptionByBand.Clone();
            }
            w.HeightM = Math.Max(0, heightM);
            return w;
        }

        /// <summary>
        /// The walls with every stretch covered twice on the same line removed from the later wall: collinear pieces
        /// (a wall traced in several lines, an arc's segments) overlap at their joints because each end is extended
        /// by <see cref="WallEndExtensionM"/>, and duplicated lines overlap entirely. A ray through such a stretch
        /// would pay the wall's loss twice. Returns new wall objects; the input is not changed.
        /// </summary>
        public static List<ComputeWall> RemoveCollinearOverlaps(List<ComputeWall> walls)
        {
            const double lineTol = 0.01;
            double cosTol = Math.Cos(0.5 * Math.PI / 180);
            var result = new List<ComputeWall>();
            foreach (ComputeWall w in walls)
            {
                // Pieces of w still uncovered, as intervals along w
                Vec2 d = w.End - w.Start;
                double len = d.Length;
                if (len < 1e-9) { result.Add(w); continue; }
                Vec2 u = d * (1.0 / len);
                var free = new List<(double Lo, double Hi)> { (0, len) };
                foreach (ComputeWall a in result)
                {
                    Vec2 ad = a.End - a.Start;
                    double alen = ad.Length;
                    if (alen < 1e-9 || Math.Abs(Vec2.Dot(ad * (1.0 / alen), u)) < cosTol) continue;
                    if (Math.Abs(Vec2.Cross(u, a.Start - w.Start)) > lineTol || Math.Abs(Vec2.Cross(u, a.End - w.Start)) > lineTol) continue;
                    double a0 = Vec2.Dot(a.Start - w.Start, u), a1 = Vec2.Dot(a.End - w.Start, u);
                    double lo = Math.Min(a0, a1), hi = Math.Max(a0, a1);
                    var next = new List<(double, double)>();
                    foreach (var (fl, fh) in free)
                    {
                        if (hi <= fl || lo >= fh) { next.Add((fl, fh)); continue; }
                        if (lo > fl) next.Add((fl, lo));
                        if (hi < fh) next.Add((hi, fh));
                    }
                    free = next;
                }
                if (free.Count == 1 && free[0].Lo == 0 && free[0].Hi == len) { result.Add(w); continue; }
                foreach (var (fl, fh) in free)
                {
                    if (fh - fl < 0.01) continue;
                    result.Add(new ComputeWall
                    {
                        Start = w.Start + u * fl, End = w.Start + u * fh,
                        StcRating = w.StcRating, InsulationByBand = w.InsulationByBand,
                        HalfThicknessM = w.HalfThicknessM, HeightM = w.HeightM,
                        BaseElevationM = w.BaseElevationM, IsObstacle = w.IsObstacle, AbsorptionByBand = w.AbsorptionByBand
                    });
                }
            }
            return result;
        }

        /// <summary>Partial walls at least this tall count as enclosing the room.</summary>
        public const double EnclosingHeightM = 2.4;

        /// <summary>
        /// Whether a wall line group closes off the room (for the enclosure ratio / reverberant
        /// field): not an opening, and full height or at least <see cref="EnclosingHeightM"/>.
        /// </summary>
        public static bool IsEnclosing(WallTypeInfo wallType, double heightM) =>
            !IsOpening(wallType) && (heightM <= 0 || heightM >= EnclosingHeightM);

        /// <summary>
        /// Whether a wall group closes off rooms (<see cref="IsEnclosing(WallTypeInfo, double)"/>). Columns do: a
        /// partition that stops at a column is closed by it. A column's own outline is too small to be a room
        /// (<see cref="BuildRoomsAndReceivers"/> drops rooms under 1 m²).
        /// </summary>
        public static bool IsEnclosing(WallLineGroup group) => IsEnclosing(group.WallType, group.HeightM);

        /// <summary>
        /// Convert a detail-line wall segment into a compute wall with the given STC,
        /// extending both ends by <see cref="WallEndExtensionM"/>.
        /// </summary>
        public static ComputeWall ToComputeWall(WallSegment2D seg, int stc)
        {
            Vec2 dir = (seg.End - seg.Start);
            double len = dir.Length;
            Vec2 norm = len > 1e-6 ? dir * (1.0 / len) : Vec2.Zero;
            Vec2 extStart = seg.Start - norm * WallEndExtensionM;
            Vec2 extEnd   = seg.End   + norm * WallEndExtensionM;

            return new ComputeWall
            {
                Start = extStart,
                End = extEnd,
                StcRating = stc,
                HalfThicknessM = Math.Max(seg.ThicknessM * 0.5, 0.05),
                BaseElevationM = seg.BaseElevationM
            };
        }

        /// <summary>
        /// Give each room its ceiling height and material, background noise and name. The height is, in this order: typed by the
        /// user; a ceiling element read from the model; the tallest ceiling speaker; the slab or roof read from the
        /// model, or the Revit room's upper limit; else unknown (the calculation then uses 3 m). A slab comes after the
        /// speakers because a suspended ceiling is often missing from the model, but its speakers are not.
        /// Pass only ceiling speakers (omni / conical / GLL): a wall-mounted speaker at 2.2 m says nothing about the
        /// ceiling.
        /// </summary>
        /// <param name="ceilingTypes">What the user chose for ceilings of a name.</param>
        public static void ApplyRoomSettings(
            IEnumerable<RoomPolygon> rooms, IEnumerable<SpeakerInstance> ceilingSpeakers, IEnumerable<RoomSettings> settings,
            IEnumerable<CeilingTypeChoice> ceilingTypes = null)
        {
            var speakerList = ceilingSpeakers.ToList();
            var settingsList = (settings ?? Enumerable.Empty<RoomSettings>()).ToList();
            foreach (RoomPolygon room in rooms)
            {
                RoomSettings own = RoomSettings.For(room, settingsList);
                double bySpeakers = HighestSpeaker(room, speakerList);
                double model = own?.ModelHeightM ?? 0;

                (double h, CeilingHeightSource source) =
                    own?.CeilingHeightM > 0.5 ? (own.CeilingHeightM.Value, CeilingHeightSource.Entered)
                    : model > 0.5 && own.ModelHeightSource == CeilingHeightSource.ModelCeiling ? (model, own.ModelHeightSource)
                    : bySpeakers > 0.5 ? (bySpeakers, CeilingHeightSource.Speakers)
                    : model > 0.5 ? (model, own.ModelHeightSource)
                    : (0.0, CeilingHeightSource.Assumed);
                room.CeilingHeightM = h;
                room.CeilingSource = source;
                (room.CeilingParts, room.CeilingSurfaceSource) = CeilingOf(room, own, ceilingTypes);
                room.BackgroundNoiseByBand = (double[])own?.BackgroundNoiseByBand?.Clone();
                if (!string.IsNullOrWhiteSpace(own?.Name)) room.Name = own.Name;
            }
        }

        /// <summary>What the room's ceiling is made of: chosen for the room, else read from the model, else (null) the area's.</summary>
        private static (List<CeilingPart>, CeilingSurfaceSource) CeilingOf(RoomPolygon room, RoomSettings own, IEnumerable<CeilingTypeChoice> types)
        {
            if (own?.CeilingSurface != null)
                return (new List<CeilingPart> { new CeilingPart { Surface = own.CeilingSurface } }, CeilingSurfaceSource.Entered);
            if (own == null || !own.ModelCeilingCounts(room.CeilingHeightM)) return (null, CeilingSurfaceSource.Area);
            List<CeilingPart> parts = own.ModelCeiling.Select(p => p.Clone()).ToList();
            foreach (CeilingPart p in parts) p.Surface = CeilingTypeChoice.Resolve(types, p.Name, p.Surface);
            return parts.Any(p => p.Surface.HasValue) ? (parts, own.ModelCeilingSource) : (null, CeilingSurfaceSource.Area);
        }

        /// <summary>Height of the tallest given speaker above the room's floor; 0 when none is in the room.</summary>
        private static double HighestSpeaker(RoomPolygon room, List<SpeakerInstance> speakers)
        {
            double max = 0;
            foreach (SpeakerInstance inst in speakers)
            {
                if (!room.ContainsSpeakerPosition(inst.Position)) continue;
                if (!IsOnFloorOf(inst, room)) continue;
                max = Math.Max(max, inst.Position.Z - room.FloorElevationM);
            }
            return max;
        }

        /// <summary>
        /// Whether the speaker belongs to the room's floor: one on the floor above stands over the room in plan too. In a
        /// room half a floor up it can be on the storey's level or on that part's own.
        /// </summary>
        public static bool IsOnFloorOf(SpeakerInstance speaker, RoomPolygon room) =>
            string.IsNullOrEmpty(speaker.LevelName) ||
            (speaker.LevelElevationM >= room.FloorElevationM - room.RaisedM - 0.5 && speaker.LevelElevationM <= room.FloorElevationM + 0.5);

        /// <summary>
        /// Split each analysis boundary into the rooms its enclosing walls form, plus an
        /// "Open area" for whatever the rooms don't cover, and generate receivers over the whole
        /// boundary with each receiver assigned to the room it stands in. Rooms come before
        /// the open area so point-in-room lookups find the enclosed room first. A boundary that
        /// is one room (or has none) stays as it is.
        /// </summary>
        /// <remarks>
        /// With <paramref name="onlyIn"/> (a room picked to calculate in), the rooms are the same but only the
        /// receivers inside that room are kept (renumbered from 0), so its levels equal those of a whole-boundary run.
        /// </remarks>
        public static (List<RoomPolygon> Rooms, List<ReceiverPoint> Receivers) BuildRoomsAndReceivers(
            IList<RoomPolygon> boundaries, List<WallSegment2D> enclosingSegments, AnalysisSettings settings,
            RoomSelection onlyIn)
        {
            var built = BuildRoomsAndReceivers(boundaries, enclosingSegments, settings);
            if (onlyIn == null || !onlyIn.IsValid) return built;
            return (built.Rooms, LimitToRoom(built.Rooms, built.Receivers, onlyIn));
        }

        /// <summary>
        /// The receivers standing in the picked room, renumbered from 0. When they all fall in one of the job's rooms,
        /// that room takes the picked room's name, so the report names the room the user picked.
        /// </summary>
        public static List<ReceiverPoint> LimitToRoom(List<RoomPolygon> rooms, List<ReceiverPoint> receivers, RoomSelection room)
        {
            var kept = receivers.Where(r => room.Polygon.ContainsPoint(new Vec2(r.Position.X, r.Position.Y))).ToList();
            for (int i = 0; i < kept.Count; i++) kept[i].Index = i;

            var roomIndices = kept.Select(r => r.RoomIndex).Distinct().ToList();
            if (roomIndices.Count == 1 && roomIndices[0] >= 0 && roomIndices[0] < rooms.Count && !string.IsNullOrWhiteSpace(room.Name))
            {
                // A copy: the room can be the boundary the Model page shows
                RoomPolygon named = rooms[roomIndices[0]].Clone();
                named.Name = room.Name;
                rooms[roomIndices[0]] = named;
            }
            return kept;
        }

        /// <summary>
        /// The smallest room the enclosing walls form around <paramref name="p"/> (holes excluded), or null when
        /// the point is in no closed room. Used to pick a room where the model has no Revit rooms (IFC links,
        /// detail lines).
        /// </summary>
        public static RoomPolygon RoomAtPoint(List<WallSegment2D> enclosingSegments, Vec2 p, double floorElevationM)
        {
            if (enclosingSegments == null || enclosingSegments.Count < 3) return null;
            return RoomDetector.DetectRooms(enclosingSegments, floorElevationM)
                .Where(r => r.Area >= 1.0 && r.ContainsPoint(p))
                .OrderBy(r => r.Area)
                .FirstOrDefault();
        }

        /// <summary>The rooms and receivers of the whole boundary (see the overload with a picked room).</summary>
        public static (List<RoomPolygon> Rooms, List<ReceiverPoint> Receivers) BuildRoomsAndReceivers(
            IList<RoomPolygon> boundaries, List<WallSegment2D> enclosingSegments, AnalysisSettings settings)
        {
            var rooms = new List<RoomPolygon>();
            var receivers = new List<ReceiverPoint>();
            int nextIndex = 0;

            foreach (RoomPolygon boundary in boundaries)
            {
                List<RoomPolygon> group = SplitBoundary(boundary, enclosingSegments, out List<RoomPolygon> noRoom);
                int first = rooms.Count;
                rooms.AddRange(group);

                foreach (ReceiverPoint pt in ReceiverGrid.GenerateForPolygon(boundary, settings, nextIndex, first))
                {
                    var p = new Vec2(pt.Position.X, pt.Position.Y);
                    if (noRoom.Any(r => r.ContainsPoint(p))) continue;   // nobody listens inside a column
                    int room = RoomOf(p, group);
                    pt.Index = nextIndex++;
                    pt.RoomIndex = first + room;
                    pt.Position = new Vec3(p.X, p.Y, group[room].FloorElevationM + settings.ReceiverHeightM);
                    receivers.Add(pt);
                }
            }

            return (rooms, receivers);
        }

        /// <summary>Whether an outline drawn by hand has any of the walls in it or along it (within half a metre).</summary>
        public static bool HasWalls(RoomPolygon outline, IEnumerable<WallLineGroup> groups)
        {
            const double step = 0.25, beside = 0.5, enough = 1.0;
            double length = 0;
            foreach (WallSegment2D wall in groups.SelectMany(g => g.Segments))
            {
                int n = Math.Max(1, (int)Math.Ceiling(wall.Length / step));
                for (int i = 0; i < n; i++)
                {
                    Vec2 p = wall.Start + (wall.End - wall.Start) * ((i + 0.5) / n);
                    if (outline.ContainsPoint(p) || outline.DistanceToOutline(p) <= beside) length += wall.Length / n;
                    if (length >= enough) return true;
                }
            }
            return false;
        }

        /// <summary>The rooms the calculation splits the boundaries into, without receivers (for the Room page).</summary>
        public static List<RoomPolygon> BuildRooms(IEnumerable<RoomPolygon> boundaries, List<WallSegment2D> enclosingSegments) =>
            boundaries.SelectMany(b => SplitBoundary(b, enclosingSegments, out _)).ToList();

        /// <summary>
        /// The rooms the enclosing walls form in one boundary, then its open remainder. <paramref name="noRoom"/>: what they
        /// close off that is too small for one (the inside of a column).
        /// </summary>
        private static List<RoomPolygon> SplitBoundary(RoomPolygon boundary, List<WallSegment2D> enclosingSegments, out List<RoomPolygon> noRoom)
        {
            noRoom = new List<RoomPolygon>();
            var detected = (enclosingSegments != null && enclosingSegments.Count >= 3
                    ? RoomDetector.DetectRooms(enclosingSegments, boundary.FloorElevationM, out noRoom)
                    : new List<RoomPolygon>())
                .Where(r => r.Area >= 1.0 && r.InteriorPoints(1).Any(boundary.ContainsPoint))
                .ToList();
            noRoom.RemoveAll(r => r.Area > 0.5 * boundary.Area);   // the boundary itself, drawn that small
            RaiseFloors(detected, enclosingSegments);

            var group = new List<RoomPolygon>();
            bool single = detected.Count == 0 || (detected.Count == 1 && detected[0].Area > 0.9 * boundary.Area);
            if (single)
            {
                // A copy: heights and noise are set on the job's rooms, never on the stored boundary
                group.Add(boundary.Clone());
            }
            else
            {
                for (int i = 0; i < detected.Count; i++)
                    detected[i].Name = $"{boundary.Name} – Room {i + 1}";
                group.AddRange(detected);
                double remainder = boundary.Area - detected.Sum(r => r.Area);
                if (remainder > 1.0)
                {
                    // The boundary with the rooms cut out: its points, perimeter and ceiling speakers are the
                    // open area's own, not the rooms'
                    group.Add(new RoomPolygon
                    {
                        Vertices = boundary.Vertices.ToList(),
                        Holes = detected.Select(r => r.Vertices.ToList()).ToList(),
                        FloorElevationM = boundary.FloorElevationM,
                        Name = $"{boundary.Name} – Open area",
                        AreaOverrideM2 = remainder
                    });
                }
            }
            return group;
        }

        /// <summary>
        /// Puts the rooms on a higher part of the storey on that floor: those most of whose walls stand on it
        /// (<see cref="WallSegment2D.RaisedFloorM"/>).
        /// </summary>
        private static void RaiseFloors(List<RoomPolygon> rooms, List<WallSegment2D> walls)
        {
            if (walls == null || !walls.Any(w => w.RaisedFloorM.HasValue)) return;
            foreach (RoomPolygon room in rooms)
            {
                double main = 0;
                var higher = new Dictionary<double, double>();
                for (int i = 0; i < room.Vertices.Count; i++)
                {
                    Vec2 a = room.Vertices[i], b = room.Vertices[(i + 1) % room.Vertices.Count], mid = (a + b) * 0.5;
                    double length = Vec2.Distance(a, b);
                    if (length < 0.05) continue;
                    WallSegment2D wall = walls.OrderBy(w => PointSegmentDistance(mid, w.Start, w.End)).First();
                    if (wall.RaisedFloorM is double floor) higher[floor] = (higher.TryGetValue(floor, out double sum) ? sum : 0) + length;
                    else main += length;
                }
                if (higher.Count == 0 || higher.Values.Sum() <= main) continue;
                double raised = higher.OrderByDescending(h => h.Value).First().Key;
                room.RaisedM = raised - room.FloorElevationM;
                room.FloorElevationM = raised;
            }
        }

        /// <summary>Index in <paramref name="group"/> of the room containing p, else the nearest one.</summary>
        private static int RoomOf(Vec2 p, List<RoomPolygon> group)
        {
            for (int i = 0; i < group.Count; i++)
                if (group[i].ContainsPoint(p)) return i;

            int best = 0; double bestD = double.MaxValue;
            for (int i = 0; i < group.Count; i++)
            {
                var v = group[i].Vertices;
                for (int j = 0; j < v.Count; j++)
                {
                    double d = PointSegmentDistance(p, v[j], v[(j + 1) % v.Count]);
                    if (d < bestD) { bestD = d; best = i; }
                }
            }
            return best;
        }

        private static double PointSegmentDistance(Vec2 p, Vec2 a, Vec2 b)
        {
            Vec2 ab = b - a;
            double len2 = ab.LengthSquared;
            double t = len2 > 1e-18 ? Math.Max(0, Math.Min(1, Vec2.Dot(p - a, ab) / len2)) : 0;
            return Vec2.Distance(p, a + ab * t);
        }

        /// <summary>A group of wall lines for per-room RT60: its segments and surface absorption.</summary>
        public class WallLines
        {
            public List<WallSegment2D> Segments { get; set; } = new List<WallSegment2D>();
            public double[] Absorption { get; set; }
            public bool Enclosing { get; set; } = true;
        }

        /// <summary>
        /// Estimate each room's RT60 from its own geometry (Eyring, see
        /// RoomAcoustics.EstimateRt60FromGeometry): its floor area and ceiling height, the wall
        /// lines along its perimeter with their materials, its own ceiling (else <paramref name="ceilingAbsorption"/>), the open part of its perimeter, and
        /// its share of the occupants (by floor area). Sets <see cref="RoomPolygon.RT60ByBand"/>.
        /// </summary>
        public static void EstimateRoomRt60s(List<RoomPolygon> rooms, List<WallLines> wallLines,
            double[] floorAbsorption, double[] ceilingAbsorption, int occupants,
            double temperatureC, double relativeHumidityPct, double defaultCeilingHeightM = 3.0)
        {
            double totalArea = rooms.Sum(r => r.EffectiveAreaM2);
            foreach (RoomPolygon room in rooms)
            {
                // With the walls around a closet inside the room: they are walls, not openings
                List<(Vec2 Start, Vec2 End)> borders = room.Borders();
                double perimeter = borders.Sum(b => Vec2.Distance(b.Start, b.End));
                var lines = new List<(double LengthM, double[] Absorption)>();
                double covered = 0;
                foreach (WallLines g in wallLines.Where(g => g.Enclosing && g.Absorption != null))
                {
                    double length = RoomDetector.CoveredLength(borders, g.Segments);
                    if (length <= 0) continue;
                    lines.Add((length, g.Absorption));
                    covered += length;
                }

                double h = room.CeilingHeightM > 0.5 ? room.CeilingHeightM : defaultCeilingHeightM;
                int people = totalArea > 0 ? (int)Math.Round(occupants * room.EffectiveAreaM2 / totalArea) : 0;
                room.RT60ByBand = Compute.RoomAcoustics.EstimateRt60FromGeometry(
                    room.EffectiveAreaM2, perimeter, h, lines, Math.Min(covered, perimeter),
                    floorAbsorption, room.CeilingAbsorption(ceilingAbsorption), people, temperatureC, relativeHumidityPct);
            }
        }

        /// <summary>
        /// Whether an A/B line parameter value means <paramref name="line"/> ("A" or "B"): "A", "a", " A ",
        /// "A-line", "A line", "Line A" all mean A; "AB" or "Bar" mean neither.
        /// A device number with the line at the end ("3-A", "KÕ-3-A", "3A") counts too. A leading line letter wins.
        /// </summary>
        public static bool IsOnLine(string abLine, string line)
        {
            if (string.IsNullOrWhiteSpace(abLine) || string.IsNullOrEmpty(line)) return false;
            string v = abLine.Trim();
            if (v.StartsWith("line", StringComparison.OrdinalIgnoreCase)) v = v.Substring(4).Trim(' ', '-', '_', ':');
            if (v.Length == 0) return false;

            char letter = v[0];
            bool leads = char.IsLetter(letter) && (v.Length == 1 || !char.IsLetterOrDigit(v[1]));
            if (!leads)
            {
                // The line ends the value, after a separator or straight after a number.
                letter = v[v.Length - 1];
                if (!char.IsLetter(letter) || v.Length < 2 || char.IsLetter(v[v.Length - 2])) return false;
            }
            return string.Equals(letter.ToString(), line, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The analysis boundary for a set of wall lines: their own outline when they close around all of
        /// themselves, openings aside (so the notch of an L-shaped building stays outside), else the convex hull of
        /// their ends (a few lines far apart marking an area).
        /// </summary>
        public static List<Vec2> BoundaryFromWalls(List<WallSegment2D> walls)
        {
            List<Vec2> outline = RoomDetector.OuterOutline(walls);
            if (outline != null) return outline;
            var pts = new List<Vec2>();
            foreach (WallSegment2D w in walls) { pts.Add(w.Start); pts.Add(w.End); }
            return ConvexHull(pts);
        }

        /// <summary>
        /// True when a wall from <paramref name="baseM"/> to <paramref name="topM"/> passes through
        /// <paramref name="elevationM"/> (a plan's cut plane): the walls of that floor, not the ones above or below.
        /// </summary>
        public static bool StandsAt(double baseM, double topM, double elevationM) =>
            baseM <= elevationM + 1e-3 && topM >= elevationM - 1e-3;

        /// <summary>
        /// The analysis boundary traced by detected walls, at <paramref name="floorElevationM"/>; null when there
        /// are no walls. Openings ("Open (No Wall)") don't count.
        /// </summary>
        public static RoomPolygon BoundaryFromWallGroups(IEnumerable<WallLineGroup> groups, double floorElevationM)
        {
            var segs = groups.Where(g => !IsOpening(g.WallType) && !g.IsObstacle).SelectMany(g => g.Segments).ToList();
            if (segs.Count == 0) return null;
            List<Vec2> outline = BoundaryFromWalls(segs);
            if (outline.Count < 3) return null;
            return new RoomPolygon { Vertices = outline, FloorElevationM = floorElevationM, Name = "Boundary" };
        }

        /// <summary>
        /// Convex hull (Andrew's monotone chain) of the given points, CCW order.
        /// Used to build the analysis boundary from picked detail-line endpoints.
        /// </summary>
        public static List<Vec2> ConvexHull(List<Vec2> points)
        {
            if (points.Count < 3)
                return new List<Vec2>(points);

            // Sort by X, then Y
            var sorted = points.OrderBy(p => p.X).ThenBy(p => p.Y).ToList();

            // Remove duplicates
            var unique = new List<Vec2> { sorted[0] };
            for (int i = 1; i < sorted.Count; i++)
            {
                if (Vec2.Distance(sorted[i], sorted[i - 1]) > 1e-6)
                    unique.Add(sorted[i]);
            }
            if (unique.Count < 3)
                return unique;

            int n = unique.Count;
            var hull = new Vec2[2 * n];
            int k = 0;

            // Lower hull
            for (int i = 0; i < n; i++)
            {
                while (k >= 2 && Vec2.Cross(hull[k - 1] - hull[k - 2], unique[i] - hull[k - 2]) <= 0)
                    k--;
                hull[k++] = unique[i];
            }

            // Upper hull
            int lower = k + 1;
            for (int i = n - 2; i >= 0; i--)
            {
                while (k >= lower && Vec2.Cross(hull[k - 1] - hull[k - 2], unique[i] - hull[k - 2]) <= 0)
                    k--;
                hull[k++] = unique[i];
            }

            var result = new List<Vec2>(k - 1);
            for (int i = 0; i < k - 1; i++)
                result.Add(hull[i]);
            return result;
        }
    }
}
