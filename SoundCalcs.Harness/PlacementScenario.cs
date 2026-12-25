using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SoundCalcs.Compute;
using SoundCalcs.Domain;
using SoundCalcs.Report;
using SoundCalcs.UI.ViewModels;

namespace SoundCalcs.Harness
{
    /// <summary>
    /// "Place in Revit" for a suggested layout, with a made-up model in place of Revit: which tiles the speakers go into, at which
    /// height, and that the layout still meets the criteria from there.
    /// </summary>
    public static class PlacementScenarios
    {
        const double FloorM = 8.4, HallCeilingM = 2.9, OfficeCeilingM = 2.7, HallRight = 11.4, SitsUnderM = 0.065;
        const string TypeKey = "Harness speaker : Ceiling";

        /// <summary>A hall whose ceiling has a pattern of tiles with luminaires in it, and an office whose ceiling comes from an IFC model: no tiles.</summary>
        class Model : IPlacementModel
        {
            public readonly TileGrid HallTiles = new TileGrid(new Vec2(0.23, 0.31), new Vec2(1, 0), 0.6, 0.6);
            public readonly TileGrid OfficeTiles = new TileGrid(new Vec2(HallRight + 0.35, 0.2), new Vec2(1, 0), 1.2, 0.6);
            public readonly List<CeilingItem> Items = new List<CeilingItem>();

            public Model()
            {
                // Luminaires in every third tile of every third row, and in the office along the rows
                for (int i = 1; i < 18; i += 3) for (int j = 1; j < 12; j += 3) Add(HallTiles, i, j);
                for (int j = 2; j < 12; j += 4) { Add(OfficeTiles, 1, j); Add(OfficeTiles, 3, j); }
            }

            void Add(TileGrid g, int i, int j)
            {
                Vec2 m = g.Middle(i, j), half = new Vec2(g.SizeAlong, g.SizeAcross) * 0.5;
                Items.Add(new CeilingItem { Min = m - half, Max = m + half });
            }

            public CeilingAbove Above(Vec2 at, double fromM) => at.X < HallRight
                ? new CeilingAbove { ElevationM = FloorM + HallCeilingM, Tiles = HallTiles }
                : new CeilingAbove { ElevationM = FloorM + OfficeCeilingM };

            public IEnumerable<CeilingItem> InCeiling(Vec2 min, Vec2 max, double ceilingM) =>
                Items.Where(i => i.Max.X > min.X && i.Min.X < max.X && i.Max.Y > min.Y && i.Min.Y < max.Y);

            public double? ToWall(Vec3 from, Vec2 direction) => null;

            public TileGrid At(Vec2 p) => p.X < HallRight ? HallTiles : OfficeTiles;
        }

        public static Scenario PlacedLayout()
        {
            const string wall = "stud_insul_2gwb";
            var walls = ScenarioSpec.RectangleWalls(0, 0, 18, 8, 50, wall);
            walls.Add(new WallSpec { X1 = HallRight, Y1 = 0, X2 = HallRight, Y2 = 8, WallType = wall });
            Vec2 hall = new Vec2(5, 4), office = new Vec2(15, 4);
            var spec = new ScenarioSpec
            {
                Name = "placed_layout",
                Description = "A layout suggested for a hall (91 m²) and an office (53 m²) on the third floor is placed in the model: the " +
                              "hall's ceiling has 0.6 × 0.6 m tiles with luminaires in them, the office's tiles (1.2 × 0.6 m) were shown by the " +
                              "user. The speakers go into the middle of free tiles, just under the real ceilings, and are calculated from there.",
                Walls = walls,
                LevelElevationM = FloorM,
                Quality = CalculationQuality.Full,
                AutoRt60PerRoom = true,
                Environment = new EnvironmentSettings { CeilingSurface = WallAbsorptionPreset.AcousticTile },
                Speakers = { new SpeakerSpec { X = 2, Y = 2, HeightM = HallCeilingM - SitsUnderM, Profile = ScenarioSpec.Omni(80) } }
            };
            var criteria = new ReportCriteria { SplMinDbA = 78 };
            var model = new Model();
            LayoutSuggestion suggestion = null;
            PlacementPlan plan = null;
            List<SpeakerInstance> there = null;

            return new Scenario
            {
                Spec = spec,
                Execute = () =>
                {
                    AnalysisArea before = spec.ToArea();
                    before.RoomSettings.Add(new RoomSettings { AnchorX = office.X, AnchorY = office.Y, CeilingHeightM = OfficeCeilingM });
                    suggestion = LayoutSuggester.Suggest(new LayoutRequest
                    {
                        Area = before, Name = "Suggested", RoomPoints = { hall, office }, Criteria = criteria,
                        Speaker = new SpeakerTypeGroup
                        {
                            TypeKey = TypeKey, FamilyName = "Harness speaker", TypeName = "Ceiling",
                            Mapping = new SpeakerProfileMapping { TypeKey = TypeKey, ProfileSource = ProfileSourceType.SimpleConical, OnAxisSplDb = 86, ConeHalfAngleDeg = 60 }
                        }
                    }, CancellationToken.None, null);

                    // The model has this family on another floor's ceiling already, 65 mm under it, and the hall's old speaker
                    var sample = new List<SpeakerInstance> { new SpeakerInstance { ElementId = 77, Position = new Vec3(3, 3, FloorM + HallCeilingM - SitsUnderM) } };
                    List<RoomPolygon> rooms = suggestion.Input.Rooms;
                    there = SpeakerPlacement.StandingThere(suggestion.Area.SpeakerGroups, rooms, before.SpeakerGroups.SelectMany(g => g.Instances));
                    plan = SpeakerPlacement.Plan(suggestion.Area.SpeakerGroups, rooms, new Dictionary<string, List<SpeakerInstance>> { [TypeKey] = sample }, true,
                        new[] { new ShownTiles { At = office, FloorM = FloorM, Tiles = model.OfficeTiles } }, model);

                    // What the plugin reads back from the model after placing
                    var placed = plan.Spots.Select((s, i) => new SpeakerInstance
                    {
                        ElementId = 5001 + i, TypeKey = "Kõlar : Lagi", Position = s.Position, FacingDirection = s.Facing,
                        LevelName = "3. korrus", LevelElevationM = FloorM, ElevationFromLevelM = s.Position.Z - FloorM
                    });
                    AnalysisArea area = suggestion.Area.DeepCopy();
                    area.SpeakerGroups = SpeakerPlacement.Swap(area.SpeakerGroups, new Dictionary<string, string> { [TypeKey] = "Kõlar : Lagi" }, placed);
                    AcousticJobInput input = JobInputBuilder.BuildForArea(area, CalculationQuality.Full);
                    return new ScenarioRun { Spec = spec, Area = area, Input = input, Output = JobRunner.Compute(input, CancellationToken.None, null) };
                },
                ExtraImage = ("placement", (run, file) => ViewerImage.RenderPlacement(run.Input, new[] { hall, office }.Select(p => (run.Input.Rooms.Single(r => r.ContainsPoint(p)), model.At(p))),
                    model.Items, suggestion.Input.Sources.Select(s => s.Position), plan.Spots.Select(s => s.Position), spec.Name, file)),
                Checks = (run, ctx) =>
                {
                    var suggested = suggestion.Input.Sources.Where(s => s.ElementId < 0).Select(s => s.Position).ToList();
                    ctx.Assert("every suggested speaker is placed, each in a tile", plan.Spots.Count == suggested.Count && plan.InTiles == suggested.Count && plan.Notes == "",
                        $"{plan.Spots.Count} of {suggested.Count}, {plan.InTiles} in tiles. {plan.Notes}");

                    double OffMiddle(Vec3 p)
                    {
                        TileGrid g = model.At(new Vec2(p.X, p.Y));
                        Vec2 at = g.ToGrid(new Vec2(p.X, p.Y));
                        double u = at.X / g.SizeAlong - 0.5, v = at.Y / g.SizeAcross - 0.5;
                        return Math.Max(Math.Abs(u - Math.Round(u)) * g.SizeAlong, Math.Abs(v - Math.Round(v)) * g.SizeAcross);
                    }
                    List<Vec3> at = plan.Spots.Select(s => s.Position).ToList();
                    ctx.InRange("largest distance from a tile's middle (m)", at.Max(OffMiddle), 0, 1e-6);
                    ctx.Assert("none is in a luminaire, no two in one tile",
                        !at.Any(p => model.Items.Any(i => p.X > i.Min.X && p.X < i.Max.X && p.Y > i.Min.Y && p.Y < i.Max.Y)) &&
                        at.Select(p => (Math.Round(p.X, 3), Math.Round(p.Y, 3))).Distinct().Count() == at.Count, "");
                    ctx.InRange("longest move (m)", at.Zip(suggested, (a, b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y))).Max(), 0, CeilingTiles.MostMoveM);
                    ctx.Assert("they sit 65 mm under the real ceilings, as the family does elsewhere in the model",
                        at.All(p => Math.Abs(p.Z - FloorM + SitsUnderM - (p.X < HallRight ? HallCeilingM : OfficeCeilingM)) < 1e-6),
                        string.Join(", ", at.Select(p => CheckContext.F(p.Z - FloorM)).Distinct()));
                    ctx.Assert("the hall's old speaker is known to stand there still", there.Count == 1 && there[0].ElementId == 1000, $"{there.Count}");
                    ctx.Assert("the list holds the placed speakers with the suggestion's data, nothing is only suggested any more",
                        run.Area.SpeakerGroups.Count == 1 && run.Area.SpeakerGroups[0].TypeKey == "Kõlar : Lagi" && run.Area.SpeakerGroups[0].Mapping.OnAxisSplDb == 86 &&
                        run.Input.Sources.Count == suggested.Count && run.Input.Sources.All(s => s.ElementId > 0), "");

                    var text = new ReportText(ReportLanguage.English);
                    List<RoomAssessment> Judge(AcousticJobInput i, AcousticJobOutput o) => CriteriaEvaluator.AssessRooms(i, o, criteria, text);
                    List<RoomAssessment> asSuggested = Judge(suggestion.Input, suggestion.Output), asPlaced = Judge(run.Input, run.Output);
                    for (int r = 0; r < asPlaced.Count; r++)
                    {
                        string Values(RoomAssessment a) => string.Join(", ", a.Results.Select(x => x.ShortName + " " + x.Value));
                        ctx.Assert($"room {r + 1}: the layout meets the criteria from the tiles too", asSuggested[r].Outcome == RoomOutcome.Pass && asPlaced[r].Outcome == RoomOutcome.Pass,
                            $"suggested {Values(asSuggested[r])}; placed {Values(asPlaced[r])}");
                    }
                }
            };
        }
    }
}
