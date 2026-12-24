using System;
using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Compute;
using SoundCalcs.Domain;
using SoundCalcs.UI.ViewModels;

namespace SoundCalcs.Harness
{
    /// <summary>
    /// One floor whose walls are spread over three linked models, as real projects have them: the architect's Revit
    /// model (AR), the structural engineer's IFC (EK) and the interior designer's IFC (SA). Put together by
    /// <see cref="ModelWallBuilder"/>, they must give the same rooms and levels as the same floor modelled once. The east
    /// end of the storey lies half a floor up, over the engineer's walls that carry it.
    /// </summary>
    public static class WallModelScenarios
    {
        const double CutM = 1.2, HeightM = 3.0;

        /// <summary>The floor of the storey's east end, over the main one.</summary>
        const double UpM = 1.6;

        /// <summary>A box of a wall in plan (along a → b, t thick) between two heights.</summary>
        static IEnumerable<(Vec3, Vec3, Vec3)> Box(Vec2 a, Vec2 b, double t, double z0, double z1)
        {
            Vec2 d = (b - a).Normalized();
            Vec2 n = new Vec2(-d.Y, d.X) * (t / 2);
            var plan = new[] { a - n, b - n, b + n, a + n };
            Vec3 P(int i, double z) => new Vec3(plan[i % 4].X, plan[i % 4].Y, z);
            for (int i = 0; i < 4; i++)
            {
                yield return (P(i, z0), P(i + 1, z0), P(i + 1, z1));
                yield return (P(i, z0), P(i + 1, z1), P(i, z1));
            }
        }

        static List<Vec2> Outline(Vec2 a, Vec2 b, double t)
        {
            Vec2 d = (b - a).Normalized();
            Vec2 n = new Vec2(-d.Y, d.X) * (t / 2);
            return new List<Vec2> { a - n, b - n, b + n, a + n };
        }

        /// <summary>The section of a wall whose <paramref name="open"/> stretches go through it below 2.1 m.</summary>
        static List<List<SectionEdge>> Section(Vec2 a, Vec2 b, double t, (double Lo, double Hi)[] open)
        {
            Vec2 d = (b - a).Normalized();
            var tris = new List<(Vec3, Vec3, Vec3)>();
            double at = 0;
            foreach (var (lo, hi) in open)
            {
                tris.AddRange(Box(a + d * at, a + d * lo, t, 0, HeightM));
                tris.AddRange(Box(a + d * lo, a + d * hi, t, 2.1, HeightM));
                at = hi;
            }
            tris.AddRange(Box(a + d * at, b, t, 0, HeightM));
            return new List<List<SectionEdge>> { WallSection.Slice(tris, CutM) };
        }

        static ModelWall Revit(string type, double x0, double y0, double x1, double y1, double t, params (double, double)[] open)
        {
            Vec2 a = new Vec2(x0, y0), b = new Vec2(x1, y1);
            return new ModelWall { GroupName = type, Centerline = { a, b }, ThicknessM = t, BaseZ = 0, TopZ = HeightM, Section = Section(a, b, t, open) };
        }

        static ModelWall Ifc(string type, double x0, double y0, double x1, double y1, double t, params (double, double)[] open)
        {
            Vec2 a = new Vec2(x0, y0), b = new Vec2(x1, y1);
            return new ModelWall { GroupName = type, Outlines = { Outline(a, b, t) }, Points = Outline(a, b, t), BaseZ = 0, TopZ = HeightM, Section = Section(a, b, t, open) };
        }

        static ModelWall Door(string mark, double x0, double y0, double x1, double y1, double t = 0.1)
        {
            Vec2 a = new Vec2(x0, y0), b = new Vec2(x1, y1);
            return new ModelWall
            {
                Kind = ModelWallKind.Door, GroupName = ModelWallBuilder.OpeningGroupName(ModelWallKind.Door, mark),
                Centerline = { a, b }, ThicknessM = t, Points = Outline(a, b, t), BaseZ = 0, TopZ = 2.1
            };
        }

        static ModelWall Column(string type, double x, double y, double size) => new ModelWall
        {
            Kind = ModelWallKind.Column, GroupName = type, BaseZ = 0, TopZ = HeightM,
            Points = Outline(new Vec2(x - size / 2, y), new Vec2(x + size / 2, y), size)
        };

        /// <summary>The same element on the higher part of the floor.</summary>
        static ModelWall Up(ModelWall w)
        {
            w.BaseZ += UpM;
            w.TopZ += UpM;
            return w;
        }

        /// <summary>A wall of the storey below that ends at the higher part's slab.</summary>
        static ModelWall Under(double x0, double y0, double x1, double y1)
        {
            ModelWall w = Ifc("Betoon 350", x0, y0, x1, y1, 0.35);
            w.BaseZ = -3.4;
            w.TopZ = UpM - 0.35;
            return w;
        }

        // 28 × 10 m, the last 8 m of it half a floor up. Rooms: 6 × 10 m west of the shear wall (only in EK), 6 × 10 m in the middle, and east of the
        // partition (AR) two rooms of 8 × 5 m either side of a glass wall (only in SA); up the stairs one of 8 × 6 m and
        // one of 8 × 4 m.
        static WallSource Architecture() => new WallSource
        {
            Name = "AR", LinkInstanceId = 1, Walls =
            {
                Revit("VS-01 300", 0, 0, 20, 0, 0.3), Revit("VS-01 300", 20, 0, 20, 10, 0.3),
                Revit("VS-01 300", 20, 10, 0, 10, 0.3), Revit("VS-01 300", 0, 10, 0, 0, 0.3),
                Revit("SS-02 kipssein 100", 12, 0, 12, 10, 0.1, (2.0, 2.9)),
                Door("U-1", 12, 2.0, 12, 2.9), Door("U-2", 6, 4.0, 6, 5.0),
                Column("Post viimistlusega", 9, 5, 0.5),
                Up(Revit("VS-01 300", 20, 0, 28, 0, 0.3)), Up(Revit("VS-01 300", 28, 0, 28, 10, 0.3)), Up(Revit("VS-01 300", 28, 10, 20, 10, 0.3)),
                Up(Revit("SS-02 kipssein 100", 20, 6, 28, 6, 0.1, (2.0, 2.9))), Up(Door("U-1", 22, 6, 22.9, 6)),
                Up(Door("U-3", 20, 7.5, 20, 8.4))
            }
        };

        static WallSource Structure() => new WallSource
        {
            Name = "EK", LinkInstanceId = 2, IsIfc = true, Walls =
            {
                // The load-bearing core of the outside walls, 40 mm off their middle, in pieces and without the west one
                Ifc("Betoon 200", 0, 0.04, 9, 0.04, 0.2), Ifc("Betoon 200", 9, 0.04, 20, 0.04, 0.2),
                Ifc("Betoon 200", 19.96, 0, 19.96, 10, 0.2), Ifc("Betoon 200", 0, 9.96, 20, 9.96, 0.2),
                Ifc("Betoon 200", 6, 0, 6, 10, 0.2, (4.0, 5.0)),
                Column("Betoonpost", 9, 5, 0.4), Column("Betoonpost", 12, 0.05, 0.2),
                Under(20.5, 1, 27.5, 9), Under(22, 0.2, 22, 9.8)
            }
        };

        static WallSource Interior() => new WallSource
        {
            Name = "SA", LinkInstanceId = 3, IsIfc = true, Walls =
            {
                // The same partition measured with its finish, its door drawn again, and a glass wall of its own
                Ifc("Kipssein 110", 12.01, 0.15, 12.01, 9.85, 0.11, (1.95, 2.95)),
                Door("U-1", 12, 2.0, 12, 2.9, 0.06),
                Ifc("Klaasvahesein", 12.05, 5, 19.85, 5, 0.06, (3.0, 3.9)), Door("KU-1", 15.05, 5, 15.95, 5, 0.05)
            }
        };

        /// <summary>The same floor in one model, each wall once: what the three together must come to.</summary>
        static WallSource OneModel() => new WallSource
        {
            Name = "One model", LinkInstanceId = 9, Walls =
            {
                Revit("Betoon 200", 0, 0.04, 20, 0.04, 0.2), Revit("Betoon 200", 19.96, 0, 19.96, 10, 0.2),
                Revit("Betoon 200", 20, 9.96, 0, 9.96, 0.2), Revit("VS-01 300", 0, 10, 0, 0, 0.3),
                Revit("Betoon 200", 6, 0, 6, 10, 0.2), Door("U-2", 6, 4.0, 6, 5.0),
                Revit("SS-02 kipssein 100", 12, 0, 12, 10, 0.1), Door("U-1", 12, 2.0, 12, 2.9),
                Revit("Klaasvahesein", 12, 5, 20, 5, 0.06), Door("KU-1", 15.05, 5, 15.95, 5, 0.05),
                Column("Post viimistlusega", 9, 5, 0.5),
                Up(Revit("VS-01 300", 20, 0, 28, 0, 0.3)), Up(Revit("VS-01 300", 28, 0, 28, 10, 0.3)), Up(Revit("VS-01 300", 28, 10, 20, 10, 0.3)),
                Up(Revit("SS-02 kipssein 100", 20, 6, 28, 6, 0.1, (2.0, 2.9))), Up(Door("U-1", 22, 6, 22.9, 6)),
                Up(Door("U-3", 20, 7.5, 20, 8.4))
            }
        };

        static readonly ModelWallBuildOptions Floor = new ModelWallBuildOptions { LevelElevationM = 0, ProbeHeightM = CutM };

        static ScenarioSpec Spec(string name, ModelWallBuildResult built) => new ScenarioSpec
        {
            Name = name,
            Description = "One floor from three linked models: AR (Revit) with the outside walls, a partition and the doors; EK (IFC) " +
                          "with the concrete core of three outside walls and a shear wall no other model has; SA (IFC) with the " +
                          "partition again and a glass wall of its own. The east end lies 1.6 m higher, above the plan's cut, over " +
                          "concrete walls of the storey below. Every wall must count once, so the rooms and levels must " +
                          "match the same floor modelled in one model.",
            Boundary = ScenarioSpec.Rectangle(0, 0, 28, 10),
            Walls = built.Groups.SelectMany(g => g.Segments.Select(s => new WallSpec
            {
                X1 = s.Start.X, Y1 = s.Start.Y, X2 = s.End.X, Y2 = s.End.Y,
                WallType = g.WallType.Key, HeightM = g.HeightM, ThicknessM = s.ThicknessM, IsObstacle = g.IsObstacle, RaisedFloorM = s.RaisedFloorM
            }))
            // In the order WallGroups() puts them, so equally large rooms get the same numbers in both ways of building the job
            .GroupBy(w => (w.WallType, w.HeightM, w.IsObstacle)).SelectMany(g => g).ToList(),
            Quality = CalculationQuality.Full,
            Environment = new EnvironmentSettings { RT60ByBand = IecReference.Fill(0.8) },
            Speakers =
            {
                new SpeakerSpec { X = 9, Y = 2.5, HeightM = 3.0, Profile = ScenarioSpec.Cone(90, 60, -12) },
                new SpeakerSpec { X = 24, Y = 3, HeightM = UpM + 3.0, Profile = ScenarioSpec.Cone(90, 60, -12) }
            }
        };

        static int Crossed(ModelWallBuildResult r, double x0, double y0, double x1, double y1)
        {
            Vec2 p = new Vec2(x0, y0), q = new Vec2(x1, y1);
            double Side(Vec2 a, Vec2 b, Vec2 c) => Vec2.Cross(b - a, c - a);
            return r.Groups.Where(g => !JobInputBuilder.IsOpening(g.WallType) && !g.IsObstacle).SelectMany(g => g.Segments)
                .Count(s => Side(p, q, s.Start) * Side(p, q, s.End) < 0 && Side(s.Start, s.End, p) * Side(s.Start, s.End, q) < 0);
        }

        public static Scenario ThreeModels()
        {
            ModelWallBuildResult built = ModelWallBuilder.Build(new[] { Architecture(), Structure(), Interior() }, Floor);
            return new Scenario
            {
                Spec = Spec("wall_models", built),
                ViewerModes = new[] { VisualizationMode.SPL, VisualizationMode.STI },
                Checks = (run, ctx) =>
                {
                    foreach (var (what, x0, y0, x1, y1) in new[]
                    {
                        ("south wall (AR + EK)", 3.0, -1.0, 3.1, 1.0), ("south wall further on", 14.0, -1.0, 14.1, 1.0),
                        ("east wall (AR + EK)", 19.0, 7.0, 21.0, 7.1), ("west wall (only AR)", -1.0, 7.0, 1.0, 7.1),
                        ("shear wall (only EK)", 5.0, 7.0, 7.0, 7.1), ("its door (only AR)", 5.0, 4.5, 7.0, 4.6),
                        ("partition (AR + SA)", 11.0, 7.0, 13.0, 7.1), ("its door (AR + SA)", 11.0, 2.4, 13.0, 2.5),
                        ("glass wall (only SA)", 18.0, 4.0, 18.1, 6.0), ("its door", 15.5, 4.0, 15.6, 6.0),
                        ("outside wall half a floor up", 27.0, 3.0, 29.0, 3.1), ("partition half a floor up", 25.0, 5.0, 25.1, 7.0),
                        ("its door", 22.4, 5.0, 22.5, 7.0)
                    })
                    {
                        int n = Crossed(built, x0, y0, x1, y1);
                        ctx.Assert($"{what}: sound passes one wall, not {(n == 1 ? "two" : n.ToString())}", n == 1, $"{n} wall line(s) crossed");
                    }
                    ctx.Assert("nothing of the concrete under the higher part",
                        !built.Groups.Any(g => g.LineStyleName.StartsWith("Betoon 350")) && Crossed(built, 26.0, 0.5, 26.1, 5.5) == 0, built.Summary());
                    ctx.Assert("no opening left without its door", built.EmptyOpenings == 0, built.Summary());
                    ctx.Assert("the column of AR and EK stands once", built.Columns == 1, $"{built.Columns} free column(s)");

                    var areas = run.Input.Rooms.Select(r => r.EffectiveAreaM2).OrderByDescending(a => a).ToList();
                    ctx.Assert("six rooms: 60, 60, 48, 40, 40 and 32 m²",
                        areas.Count == 6 && areas.Zip(new[] { 60.0, 60, 48, 40, 40, 32 }, (a, b) => Math.Abs(a - b) < 1.5).All(x => x),
                        string.Join(", ", areas.Select(a => CheckContext.F(a) + " m²")));
                    ctx.Assert("listeners half a floor up stand on their own floor",
                        run.Output.Results.All(r => Math.Abs(r.Position.Z - ((r.Position.X > 20 ? UpM : 0) + 1.2)) < 1e-6),
                        $"heights {string.Join(", ", run.Output.Results.Select(r => CheckContext.F(r.Position.Z)).Distinct())} m");
                    double Under(double x, double y) => run.Output.Results.OrderBy(r => (r.Position - new Vec3(x, y, r.Position.Z)).Length).First().SplDb;
                    ctx.Assert("a speaker half a floor up is as loud under it as the one on the main floor", Math.Abs(Under(24, 3) - Under(9, 2.5)) < 1,
                        $"{CheckContext.F(Under(24, 3))} and {CheckContext.F(Under(9, 2.5))} dB");
                    var column = new RoomPolygon { Vertices = ScenarioSpec.Rectangle(8.75, 4.75, 9.25, 5.25) };
                    ctx.Assert("no listener inside the column", !run.Output.Results.Any(r => column.ContainsPoint(new Vec2(r.Position.X, r.Position.Y))),
                        $"{run.Output.Results.Count} points");

                    var one = ScenarioRun.Execute(Spec("wall_models_one", ModelWallBuilder.Build(new[] { OneModel() }, Floor)));
                    var pairs = run.Output.Results.Select(r => (A: r, B: one.Output.Results.FirstOrDefault(o => (o.Position - r.Position).Length < 1e-6))).ToList();
                    ctx.Assert("the same listener points as with one model", one.Output.Results.Count == pairs.Count && pairs.All(p => p.B != null),
                        $"{pairs.Count} and {one.Output.Results.Count}");
                    var worst = pairs.Where(p => p.B != null).OrderByDescending(p => Math.Abs(p.A.SplDb - p.B.SplDb)).First();
                    ctx.Assert("SPL as with one model at every point (±0.5 dB)", Math.Abs(worst.A.SplDb - worst.B.SplDb) <= 0.5,
                        $"worst {CheckContext.F(worst.A.SplDb - worst.B.SplDb)} dB at ({CheckContext.F(worst.A.Position.X)}, {CheckContext.F(worst.A.Position.Y)})");

                    // What reading only the architect's model misses
                    var ar = ScenarioRun.Execute(Spec("wall_models_ar", ModelWallBuilder.Build(new[] { Architecture() }, Floor)));
                    double West(ScenarioRun r) => r.Output.Results.Where(x => x.Position.X < 5 && x.Position.Y > 6).Average(x => x.SplDb);
                    ctx.Assert("from AR alone the shear wall is missing and the west room far too loud", West(ar) - West(run) > 15,
                        $"{CheckContext.F(West(ar) - West(run))} dB louder, {ar.Input.Rooms.Count} rooms");
                }
            };
        }
    }
}
