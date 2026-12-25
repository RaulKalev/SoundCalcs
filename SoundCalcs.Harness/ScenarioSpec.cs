using System;
using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Domain;

namespace SoundCalcs.Harness
{
    /// <summary>A detail line drawn in the plan view, assigned a wall type (STC).</summary>
    public class WallSpec
    {
        public double X1 { get; set; }
        public double Y1 { get; set; }
        public double X2 { get; set; }
        public double Y2 { get; set; }
        public int Stc { get; set; } = 50;

        /// <summary>
        /// Optional WallTypeCatalog key (e.g. "concrete_200", "curtain_fabric", "open"), as
        /// assigned to the line style in the plugin. Sets STC and surface material; when
        /// null, <see cref="Stc"/> is used with the default (drywall) surface.
        /// </summary>
        public string WallType { get; set; }

        /// <summary>Own R values per octave band, as typed under the walls table; null = the wall type's.</summary>
        public double[] Insulation { get; set; }

        /// <summary>Wall height in metres; 0 = full height (as the Height column in the plugin).</summary>
        public double HeightM { get; set; }

        /// <summary>Elevation of the higher part of the storey it stands on; null = the main floor.</summary>
        public double? RaisedFloorM { get; set; }

        /// <summary>A free-standing column's outline: it blocks sound but does not reflect it.</summary>
        public bool IsObstacle { get; set; }

        public WallTypeInfo CatalogType() => WallType == null ? null : WallTypeCatalog.FindByKey(WallType);

        /// <summary>SelectBoundary assigns 0.1 m to every picked detail line.</summary>
        public double ThicknessM { get; set; } = 0.1;
    }

    /// <summary>A placed speaker family instance.</summary>
    public class SpeakerSpec
    {
        public double X { get; set; }
        public double Y { get; set; }

        /// <summary>Height above the level (ElevationFromLevelM). Also drives ceiling height.</summary>
        public double HeightM { get; set; } = 3.0;

        /// <summary>Horizontal aim for wall-mounted speakers (per-instance drag line).</summary>
        public double FacingX { get; set; } = 1.0;
        public double FacingY { get; set; }

        public SpeakerProfileMapping Profile { get; set; } = new SpeakerProfileMapping();
    }

    /// <summary>Expected value range at a probe location (JSON scenarios).</summary>
    public class ProbeSpec
    {
        public string Name { get; set; } = "";
        public double X { get; set; }
        public double Y { get; set; }
        public double? MinSplDb { get; set; }
        public double? MaxSplDb { get; set; }
        public double? MinSti { get; set; }
        public double? MaxSti { get; set; }
    }

    /// <summary>
    /// Everything a user sets up in the plugin UI before pressing Run, in plain data.
    /// Built-in scenarios are C#; custom ones can be loaded from JSON.
    /// </summary>
    public class ScenarioSpec
    {
        public string Name { get; set; } = "scenario";
        public string Description { get; set; } = "";

        public List<WallSpec> Walls { get; set; } = new List<WallSpec>();
        public List<SpeakerSpec> Speakers { get; set; } = new List<SpeakerSpec>();

        /// <summary>
        /// Analysis boundary. Null = as the plugin's "Select Boundary" builds it: the walls' outline when they
        /// close around themselves, else the convex hull of their endpoints.
        /// </summary>
        public List<Vec2> Boundary { get; set; }

        /// <summary>
        /// As the plugin's "Pick room": a point in the plan; the calculation is limited to the room the enclosing
        /// walls form around it (<see cref="PickedRoomOutline"/> instead, when set, as a Revit room's outline).
        /// Null = the whole boundary.
        /// </summary>
        public double? PickRoomX { get; set; }
        public double? PickRoomY { get; set; }

        /// <summary>A Revit room's boundary loop (finish faces), used with <see cref="PickRoomX"/>.</summary>
        public List<Vec2> PickedRoomOutline { get; set; }

        public double LevelElevationM { get; set; }
        public double GridSpacingM { get; set; } = 0.5;
        public double ReceiverHeightM { get; set; } = 1.2;
        public double BoundaryOffsetM { get; set; } = 0.3;
        public CalculationQuality Quality { get; set; } = CalculationQuality.Full;
        public EnvironmentSettings Environment { get; set; } = new EnvironmentSettings();

        /// <summary>As the Rooms table of the plugin's Room page: ceiling and noise per room.</summary>
        public List<RoomSettings> RoomSettings { get; set; } = new List<RoomSettings>();

        /// <summary>As the plugin's list of the ceilings in the model: what the user chose for them.</summary>
        public List<CeilingTypeChoice> CeilingTypes { get; set; } = new List<CeilingTypeChoice>();

        public List<ProbeSpec> Probes { get; set; } = new List<ProbeSpec>();

        /// <summary>
        /// Test-only knob: give every wall absorption 1.0 so no reflections are
        /// produced (Draft still computes first-order wall reflections), and — as a
        /// fully absorbing room has no diffuse field — enclosure ratio 0. Isolates
        /// direct sound + transmission loss. The plugin itself never sets this.
        /// </summary>
        public bool AnechoicWalls { get; set; }

        /// <summary>As the plugin's "Per room" RT60 checkbox.</summary>
        public bool AutoRt60PerRoom { get; set; }

        /// <summary>Occupancy (people), used by the per-room RT60 estimate.</summary>
        public int Occupants { get; set; }

        public ScenarioSpec Clone(string nameSuffix = "")
        {
            string json = Newtonsoft.Json.JsonConvert.SerializeObject(this);
            var copy = Newtonsoft.Json.JsonConvert.DeserializeObject<ScenarioSpec>(json);
            copy.Name = Name + nameSuffix;
            return copy;
        }

        /// <summary>Walls as the plugin's WallSegment2D (before end extension).</summary>
        public List<WallSegment2D> WallSegments() => Walls.Select(w => new WallSegment2D
        {
            Start = new Vec2(w.X1, w.Y1),
            End = new Vec2(w.X2, w.Y2),
            BaseElevationM = w.RaisedFloorM ?? LevelElevationM,
            RaisedFloorM = w.RaisedFloorM,
            HeightM = 3.0,
            ThicknessM = w.ThicknessM
        }).ToList();

        /// <summary>
        /// Build the job input with the same steps and order as
        /// MainViewModel.SelectBoundary + RunAnalysis.
        /// </summary>
        public AcousticJobInput BuildInput()
        {
            var segments = WallSegments();

            // --- Speakers (MainViewModel: "Build sources") ---
            var instances = Speakers.Select((s, i) => new SpeakerInstance
            {
                ElementId = 1000 + i,
                TypeKey = s.Profile.TypeKey,
                Position = new Vec3(s.X, s.Y, LevelElevationM + s.HeightM),
                FacingDirection = new Vec3(s.FacingX, s.FacingY, 0),
                LevelName = "Level 1",
                LevelElevationM = LevelElevationM,
                ElevationFromLevelM = s.HeightM
            }).ToList();

            var sources = new List<ComputeSource>();
            for (int i = 0; i < Speakers.Count; i++)
            {
                sources.Add(new ComputeSource
                {
                    Position = instances[i].Position,
                    FacingDirection = JobInputBuilder.ResolveFacing(
                        Speakers[i].Profile.ProfileSource, instances[i].FacingDirection, Speakers[i].Profile.TiltDownDeg),
                    Profile = Speakers[i].Profile,
                    ElementId = instances[i].ElementId,
                    TypeName = SpeakerTypeName(Speakers[i])
                });
            }

            // --- Boundary (MainViewModel.SelectBoundary) ---
            List<Vec2> boundary = Boundary;
            if (boundary == null)
                boundary = JobInputBuilder.BoundaryFromWalls(segments);
            if (boundary.Count < 3)
                throw new InvalidOperationException(
                    $"Scenario '{Name}' has no usable boundary (need ≥3 wall endpoints or an explicit Boundary).");

            var rooms = new List<RoomPolygon>
            {
                new RoomPolygon
                {
                    Vertices = boundary.ToList(),
                    FloorElevationM = LevelElevationM,
                    Name = "Boundary"
                }
            };

            // --- Rooms, receivers, enclosure, ceiling height (MainViewModel.StartJob) ---
            var enclosingSegs = segments.Where((seg, i) =>
                JobInputBuilder.IsEnclosing(Walls[i].CatalogType(), Walls[i].HeightM)).ToList();
            var settings = new AnalysisSettings
            {
                GridSpacingM = GridSpacingM,
                ReceiverHeightM = ReceiverHeightM,
                BoundaryOffsetM = BoundaryOffsetM
            };
            var built = JobInputBuilder.BuildRoomsAndReceivers(rooms, enclosingSegs, settings, PickedRoom(enclosingSegs));
            rooms = built.Rooms;
            var receivers = built.Receivers;
            RoomDetector.ComputeEnclosureRatios(rooms, enclosingSegs);

            JobInputBuilder.ApplyRoomSettings(rooms, instances.Where((inst, i) =>
                !JobInputBuilder.IsAimAdjustable(Speakers[i].Profile.ProfileSource)), RoomSettings, CeilingTypes);

            if (AutoRt60PerRoom)
            {
                JobInputBuilder.EstimateRoomRt60s(rooms,
                    Walls.Select((w, i) => new JobInputBuilder.WallLines
                    {
                        Segments = new List<WallSegment2D> { segments[i] },
                        Absorption = (w.CatalogType() ?? WallTypeCatalog.Default).AbsorptionByBand,
                        Enclosing = JobInputBuilder.IsEnclosing(w.CatalogType(), w.HeightM)
                    }).ToList(),
                    OctaveBands.AbsorptionPresets[Environment.FloorSurface],
                    OctaveBands.AbsorptionPresets[Environment.CeilingSurface],
                    Occupants, Environment.TemperatureC, Environment.RelativeHumidityPct);
            }

            var walls = new List<ComputeWall>();
            for (int i = 0; i < segments.Count; i++)
            {
                ComputeWall cw = Walls[i].WallType != null
                    ? JobInputBuilder.BuildWalls(new[]
                    {
                        new WallLineGroup
                        {
                            WallType = Walls[i].CatalogType(), InsulationByBand = Walls[i].Insulation, HeightM = Walls[i].HeightM,
                            IsObstacle = Walls[i].IsObstacle,
                            Segments = new List<WallSegment2D> { segments[i] }
                        }
                    }).Single()
                    : JobInputBuilder.ToComputeWall(segments[i], Walls[i].Stc);
                cw.HeightM = Walls[i].HeightM;
                walls.Add(cw);
            }
            if (AnechoicWalls)
                foreach (var w in walls)
                    w.AbsorptionByBand = Enumerable.Repeat(1.0, OctaveBands.Count).ToArray();
            if (AnechoicWalls)
                foreach (var room in rooms)
                    room.EnclosureRatio = 0;

            return new AcousticJobInput
            {
                JobId = "harness_" + Name,
                AreaId = Name,
                AreaName = Name,
                Settings = new AnalysisSettings
                {
                    GridSpacingM = GridSpacingM, ReceiverHeightM = ReceiverHeightM, BoundaryOffsetM = BoundaryOffsetM,
                    Occupants = Occupants, AutoRt60PerRoom = AutoRt60PerRoom,
                    FloorSurface = Environment.FloorSurface, CeilingSurface = Environment.CeilingSurface
                },
                Sources = sources,
                Receivers = receivers,
                Rooms = rooms,
                Walls = walls,
                Quality = Quality,
                Environment = Environment
            };
        }

        /// <summary>The room picked to calculate in (MainViewModel.PickCalculationRoom), or null for the whole boundary.</summary>
        public RoomSelection PickedRoom(List<WallSegment2D> enclosingSegs)
        {
            if (PickRoomX == null || PickRoomY == null) return null;
            var p = new Vec2(PickRoomX.Value, PickRoomY.Value);
            RoomPolygon polygon = PickedRoomOutline != null
                ? RoomSelection.PolygonFromLoops(new[] { PickedRoomOutline }, LevelElevationM, "Picked room")
                : JobInputBuilder.RoomAtPoint(enclosingSegs, p, LevelElevationM);
            if (polygon == null)
                throw new InvalidOperationException($"Scenario '{Name}': no room around the picked point ({p.X}, {p.Y}).");
            return new RoomSelection
            {
                Name = "Picked room",
                Source = PickedRoomOutline != null ? RoomSelectionSource.RevitRoom : RoomSelectionSource.Walls,
                PickX = p.X, PickY = p.Y,
                Polygon = polygon
            };
        }

        /// <summary>"Family : Type" the plugin would record for a speaker of this spec.</summary>
        public static string SpeakerTypeName(SpeakerSpec s) =>
            "Harness speaker : " + (string.IsNullOrEmpty(s.Profile.TypeKey) ? s.Profile.ProfileSource.ToString() : s.Profile.TypeKey);

        /// <summary>The walls as the line-style groups the plugin keeps (one group per wall type / rating).</summary>
        public List<WallLineGroup> WallGroups()
        {
            var segs = WallSegments();
            return Walls.Select((w, i) => (w, seg: segs[i]))
                .GroupBy(x => (x.w.WallType ?? "STC " + x.w.Stc) + "|" + x.w.HeightM.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                    "|" + string.Join("/", x.w.Insulation ?? new double[0]) + (x.w.IsObstacle ? "|column" : ""))
                .Select(g =>
                {
                    WallSpec w0 = g.First().w;
                    WallTypeInfo type = w0.CatalogType() ?? WallTypeCatalog.FindClosestByStc(w0.Stc);
                    return new WallLineGroup
                    {
                        LineStyleName = w0.WallType != null ? type.DisplayName : "Walls STC " + w0.Stc,
                        WallType = type,
                        InsulationByBand = w0.Insulation,
                        HeightM = w0.HeightM,
                        IsObstacle = w0.IsObstacle,
                        SegmentCount = g.Count(),
                        TotalLengthM = g.Sum(x => x.seg.Length),
                        Segments = g.Select(x => x.seg).ToList()
                    };
                }).ToList();
        }

        /// <summary>The speakers as the type groups the plugin keeps.</summary>
        public List<SpeakerTypeGroup> SpeakerGroups()
        {
            return Speakers.Select((s, i) => (s, i)).GroupBy(x => SpeakerTypeName(x.s)).Select(g => new SpeakerTypeGroup
            {
                TypeKey = g.First().s.Profile.TypeKey,
                FamilyName = "Harness speaker",
                TypeName = g.Key.Substring("Harness speaker : ".Length),
                Mapping = g.First().s.Profile,
                Instances = g.Select(x => new SpeakerInstance
                {
                    ElementId = 1000 + x.i, TypeKey = x.s.Profile.TypeKey,
                    Position = new Vec3(x.s.X, x.s.Y, LevelElevationM + x.s.HeightM),
                    FacingDirection = new Vec3(x.s.FacingX, x.s.FacingY, 0),
                    LevelName = "Level 1", LevelElevationM = LevelElevationM, ElevationFromLevelM = x.s.HeightM
                }).ToList()
            }).ToList();
        }

        /// <summary>
        /// The scenario as an area of a project, as the plugin stores it. <c>JobInputBuilder.BuildForArea</c> makes the same
        /// job of it as <see cref="BuildInput"/> (except for <see cref="AnechoicWalls"/> and walls given by their STC).
        /// </summary>
        public AnalysisArea ToArea()
        {
            List<WallSegment2D> segments = WallSegments();
            List<WallLineGroup> walls = WallGroups();
            return new AnalysisArea
            {
                Id = Name, Name = Name,
                Settings = new AnalysisSettings
                {
                    GridSpacingM = GridSpacingM, ReceiverHeightM = ReceiverHeightM, BoundaryOffsetM = BoundaryOffsetM,
                    Occupants = Occupants, AutoRt60PerRoom = AutoRt60PerRoom,
                    FloorSurface = Environment.FloorSurface, CeilingSurface = Environment.CeilingSurface,
                    RT60ByBand = (double[])Environment.RT60ByBand.Clone(),
                    BackgroundNoiseByBand = (double[])Environment.BackgroundNoiseByBand.Clone(),
                    RelativeHumidityPct = Environment.RelativeHumidityPct
                },
                WallGroups = walls,
                BoundaryRooms = new List<RoomPolygon>
                {
                    new RoomPolygon { Vertices = (Boundary ?? JobInputBuilder.BoundaryFromWalls(segments)).ToList(), FloorElevationM = LevelElevationM, Name = "Boundary" }
                },
                SelectedRoom = PickedRoom(JobInputBuilder.EnclosingSegments(walls)),
                RoomSettings = RoomSettings.Select(r => r.Clone()).ToList(),
                SpeakerGroups = SpeakerGroups()
            };
        }

        // ---------------------------------------------------------------
        // Convenience builders for scenarios
        // ---------------------------------------------------------------

        public static List<WallSpec> RectangleWalls(double x0, double y0, double x1, double y1, int stc,
            string wallType = null)
        {
            return new List<WallSpec>
            {
                new WallSpec { X1 = x0, Y1 = y0, X2 = x1, Y2 = y0, Stc = stc, WallType = wallType },
                new WallSpec { X1 = x1, Y1 = y0, X2 = x1, Y2 = y1, Stc = stc, WallType = wallType },
                new WallSpec { X1 = x1, Y1 = y1, X2 = x0, Y2 = y1, Stc = stc, WallType = wallType },
                new WallSpec { X1 = x0, Y1 = y1, X2 = x0, Y2 = y0, Stc = stc, WallType = wallType },
            };
        }

        public static List<Vec2> Rectangle(double x0, double y0, double x1, double y1) =>
            new List<Vec2> { new Vec2(x0, y0), new Vec2(x1, y0), new Vec2(x1, y1), new Vec2(x0, y1) };

        public static SpeakerProfileMapping Omni(double splDb = 90) => new SpeakerProfileMapping
        {
            TypeKey = "Test : Omni",
            ProfileSource = ProfileSourceType.SimpleOmni,
            OnAxisSplDb = splDb
        };

        public static SpeakerProfileMapping Cone(double splDb = 90, double halfAngleDeg = 60, double offAxisDb = -12) =>
            new SpeakerProfileMapping
            {
                TypeKey = "Test : Cone",
                ProfileSource = ProfileSourceType.SimpleConical,
                OnAxisSplDb = splDb,
                ConeHalfAngleDeg = halfAngleDeg,
                OffAxisAttenuationDb = offAxisDb
            };

        public static SpeakerProfileMapping WallMount(double splDb = 90, double halfAngleDeg = 60, double offAxisDb = -12) =>
            new SpeakerProfileMapping
            {
                TypeKey = "Test : Wall",
                ProfileSource = ProfileSourceType.WallMounted,
                OnAxisSplDb = splDb,
                ConeHalfAngleDeg = halfAngleDeg,
                OffAxisAttenuationDb = offAxisDb
            };
    }
}
