using System;
using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.Domain.Ifc;
using Xunit;

namespace SoundCalcs.Tests
{
    /// <summary>Solids as the reader passes them: closed boxes cut at 1.2 m.</summary>
    static class Solid
    {
        public const double Cut = 1.2;

        /// <summary>The 12 triangles of a box between two heights whose plan runs from a to b, t thick.</summary>
        public static List<(Vec3, Vec3, Vec3)> Bar(Vec2 a, Vec2 b, double t, double z0, double z1)
        {
            Vec2 d = (b - a).Normalized();
            Vec2 n = new Vec2(-d.Y, d.X) * (t / 2);
            var plan = new[] { a - n, b - n, b + n, a + n };
            Vec3 P(int i, double z) => new Vec3(plan[i % 4].X, plan[i % 4].Y, z);
            var tris = new List<(Vec3, Vec3, Vec3)>
            {
                (P(0, z0), P(2, z0), P(1, z0)), (P(0, z0), P(3, z0), P(2, z0)),
                (P(0, z1), P(1, z1), P(2, z1)), (P(0, z1), P(2, z1), P(3, z1))
            };
            for (int i = 0; i < 4; i++)
            {
                tris.Add((P(i, z0), P(i + 1, z0), P(i + 1, z1)));
                tris.Add((P(i, z0), P(i + 1, z1), P(i, z1)));
            }
            return tris;
        }

        public static List<SectionEdge> Section(Vec2 a, Vec2 b, double t, double z0 = 0, double z1 = 3, double cut = Cut) =>
            WallSection.Slice(Bar(a, b, t, z0, z1), cut);

        public static List<Vec2> Outline(Vec2 a, Vec2 b, double t)
        {
            Vec2 d = (b - a).Normalized();
            Vec2 n = new Vec2(-d.Y, d.X) * (t / 2);
            return new List<Vec2> { a - n, b - n, b + n, a + n };
        }
    }

    public class WallSectionTests
    {
        [Fact]
        public void Slice_OfABox_IsItsPlan()
        {
            var edges = WallSection.Slice(Solid.Bar(new Vec2(0, 0), new Vec2(5, 0), 0.2, 0, 3), 1.2);
            List<Vec2> loop = Assert.Single(WallSection.Loops(edges));
            Assert.Equal(1.0, new RoomPolygon { Vertices = loop }.Area, 9);
            List<WallPiece> pieces = WallFootprint.FromOutline(loop, out WallFootprintMethod m);
            Assert.Equal(WallFootprintMethod.Outline, m);
            Assert.All(pieces, p => Assert.Equal(0.2, p.ThicknessM, 9));
        }

        [Theory]
        [InlineData(3.0)]    // the plane in the top face
        [InlineData(0.0)]    // in the bottom face
        [InlineData(4.0)]
        [InlineData(-1.0)]
        public void Slice_AtOrOutsideTheEnds_IsClosedOrEmpty(double z)
        {
            var edges = WallSection.Slice(Solid.Bar(new Vec2(0, 0), new Vec2(5, 0), 0.2, 0, 3), z);
            int loops = WallSection.Loops(edges).Count;
            Assert.Equal(edges.Count > 0 ? 1 : 0, loops);
        }

        [Fact]
        public void Fit_LayersAreOneBody_AwayFromTheLineItWasGiven()
        {
            // Two boards, a 75 mm cavity nobody modelled, two boards; the wall's line was read from one board
            var solids = new List<IList<SectionEdge>>
            {
                Solid.Section(new Vec2(0, 0.0125), new Vec2(6, 0.0125), 0.025),
                Solid.Section(new Vec2(0, 0.1125), new Vec2(6, 0.1125), 0.025),
            };
            SectionFit fit = WallSection.Fit(new WallPiece { Start = new Vec2(0, 0.0125), End = new Vec2(6, 0.0125), ThicknessM = 0.025 }, solids);
            Assert.True(fit.HasBody);
            Assert.Equal(0.125, fit.ThicknessM, 6);
            Assert.Equal(0.05, fit.OffsetM, 6);   // from the board's middle to the wall's
            Assert.Empty(fit.Gaps);
        }

        [Fact]
        public void Fit_FindsTheOpening_ToItsEdges()
        {
            // The wall under and over a window runs through; at ear height it is open from 2.13 to 3.48
            var solid = Solid.Section(new Vec2(0, 0), new Vec2(2.13, 0), 0.2);
            solid.AddRange(Solid.Section(new Vec2(3.48, 0), new Vec2(8, 0), 0.2));
            solid.AddRange(Solid.Section(new Vec2(2.13, 0), new Vec2(3.48, 0), 0.2, 0, 0.9));
            SectionFit fit = WallSection.Fit(new WallPiece { Start = new Vec2(0, 0), End = new Vec2(8, 0), ThicknessM = 0.2 }, new[] { solid });
            var gap = Assert.Single(fit.Gaps);
            Assert.Equal(2.13, gap.Lo, 6);
            Assert.Equal(3.48, gap.Hi, 6);
        }

        [Fact]
        public void Fit_JointsAndCorners_AreNoOpenings()
        {
            // A 20 mm panel joint, and an end that stops at the face of the 0.8 m thick wall it runs into
            var solids = new List<IList<SectionEdge>>
            {
                Solid.Section(new Vec2(0.4, 0), new Vec2(3, 0), 0.2),
                Solid.Section(new Vec2(3.02, 0), new Vec2(6, 0), 0.2)
            };
            SectionFit fit = WallSection.Fit(new WallPiece { Start = new Vec2(0, 0), End = new Vec2(6, 0), ThicknessM = 0.2 }, solids);
            Assert.Empty(fit.Gaps);
        }
    }

    public class FloorCutTests
    {
        // A floor at 39.17 m cut 1.2 m up, whose east part lies at 40.77 m, with the floors under and over it
        static readonly FloorCut Floor = new FloorCut(39.17, 40.37, new[]
        {
            (34.37, 36.47), (39.17, 41.27), (40.77, 42.87), (40.78, 42.88), (40.77, 43.6), (40.06, 41.19), (40.9, 41.7), (43.97, 46.07)
        });

        [Fact]
        public void DoorsTellTheHigherPart()
        {
            Assert.Equal(new[] { 40.77 }, Floor.RaisedM);
            Assert.Empty(new FloorCut(39.17, 40.37).RaisedM);
        }

        [Theory]
        [InlineData(39.17, 43.97, 40.37)]    // on the floor
        [InlineData(34.37, 70.0, 40.37)]     // through the storeys
        [InlineData(39.17, 40.41, 40.37)]    // a low wall
        [InlineData(39.79, 43.08, 40.37)]    // glass on a sill
        [InlineData(40.77, 43.6, 41.97)]     // on the higher part
        [InlineData(40.41, 43.97, 41.97)]    // on its slab
        [InlineData(40.2, 43.97, 41.97)]     // on its beam, just under the plan's cut
        public void At_CutsEachWallAboveItsFloor(double baseM, double topM, double cutM) =>
            Assert.Equal(cutM, Floor.At(baseM, topM).Value.CutM, 6);

        [Theory]
        [InlineData(34.37, 40.41)]           // carries the higher part
        [InlineData(39.78, 40.77)]           // its edge
        [InlineData(34.37, 39.0)]            // the floor below
        [InlineData(43.97, 48.0)]            // the floor above
        [InlineData(41.4, 43.6)]             // over a door
        [InlineData(40.77, 41.7)]            // a parapet on the higher part, under its cut
        public void At_LeavesOutWhatIsNotOnTheFloor(double baseM, double topM) => Assert.Null(Floor.At(baseM, topM));
    }

    public class WallModelsTests
    {
        static readonly ModelWallBuildOptions Ground = new ModelWallBuildOptions { LevelElevationM = 0, ProbeHeightM = Solid.Cut };

        /// <summary>A wall as a Revit model gives it: its line, width and section.</summary>
        static ModelWall Revit(string type, Vec2 a, Vec2 b, double t, double z0 = 0, double z1 = 3) => new ModelWall
        {
            GroupName = type, Centerline = { a, b }, ThicknessM = t, BaseZ = z0, TopZ = z1,
            Section = new List<List<SectionEdge>> { Solid.Section(a, b, t, z0, z1) }
        };

        /// <summary>A wall as Revit rebuilds an IFC's: its shape. The <paramref name="open"/> stretches go through it below 2.1 m.</summary>
        static ModelWall Ifc(string type, Vec2 a, Vec2 b, double t, params (double Lo, double Hi)[] open)
        {
            Vec2 d = (b - a).Normalized();
            var body = new List<SectionEdge>();
            double at = 0;
            foreach (var (lo, hi) in open)
            {
                body.AddRange(Solid.Section(a + d * at, a + d * lo, t));
                at = hi;
            }
            body.AddRange(Solid.Section(a + d * at, b, t));
            return new ModelWall
            {
                GroupName = type, Outlines = { Solid.Outline(a, b, t) }, Points = Solid.Outline(a, b, t), BaseZ = 0, TopZ = 3,
                Section = new List<List<SectionEdge>> { body }
            };
        }

        static ModelWall Opening(ModelWallKind kind, string mark, Vec2 a, Vec2 b, double t = 0.06) => new ModelWall
        {
            Kind = kind, GroupName = ModelWallBuilder.OpeningGroupName(kind, mark), Points = Solid.Outline(a, b, t), BaseZ = 0, TopZ = 2.1
        };

        static ModelWall Column(string type, double x, double y, double half) => new ModelWall
        {
            Kind = ModelWallKind.Column, GroupName = type, BaseZ = 0, TopZ = 3,
            Points = { new Vec2(x - half, y - half), new Vec2(x + half, y - half), new Vec2(x + half, y + half), new Vec2(x - half, y + half) }
        };

        static WallSource Model(string name, bool isIfc, params ModelWall[] walls) => new WallSource { Name = name, IsIfc = isIfc, Walls = walls.ToList() };

        // The outside walls of 12 × 6 m in the architect's model
        static ModelWall[] Shell(double t = 0.3) => new[]
        {
            Revit("Exterior 300", new Vec2(0, 0), new Vec2(12, 0), t), Revit("Exterior 300", new Vec2(12, 0), new Vec2(12, 6), t),
            Revit("Exterior 300", new Vec2(12, 6), new Vec2(0, 6), t), Revit("Exterior 300", new Vec2(0, 6), new Vec2(0, 0), t)
        };

        static WallSource[] With(WallSource first, params WallSource[] more) => new[] { first }.Concat(more).ToArray();

        /// <summary>How many walls a straight path from p to q goes through (openings let it through).</summary>
        static int Crossed(ModelWallBuildResult r, Vec2 p, Vec2 q) => r.Groups.Where(g => !JobInputBuilder.IsOpening(g.WallType))
            .SelectMany(g => g.Segments).Count(s =>
            {
                double Side(Vec2 a, Vec2 b, Vec2 c) => Vec2.Cross(b - a, c - a);
                return Side(p, q, s.Start) * Side(p, q, s.End) < 0 && Side(s.Start, s.End, p) * Side(s.Start, s.End, q) < 0;
            });

        static void PaidOnce(ModelWallBuildResult r, double x, double y0, double y1)
        {
            for (double y = y0; y <= y1; y += 0.0937)
                Assert.True(Crossed(r, new Vec2(x - 1, y), new Vec2(x + 1, y + 0.01)) == 1, $"{Crossed(r, new Vec2(x - 1, y), new Vec2(x + 1, y + 0.01))} walls crossed at y = {y:F2}");
        }

        static int Rooms(ModelWallBuildResult r) => RoomDetector.DetectRooms(
            r.Groups.Where(JobInputBuilder.IsEnclosing).SelectMany(g => g.Segments).ToList(), 0).Count;

        [Fact]
        public void TheSameWallInTwoModels_CountsOnce_AndTheBetterOneStays()
        {
            // The architect's 200 mm partition holds the engineer's 180 mm concrete core, 30 mm to the side
            var ar = Model("AR.rvt", false, Shell().Concat(new[] { Revit("SS-01 200", new Vec2(6, 0), new Vec2(6, 6), 0.2) }).ToArray());
            var ek = Model("EK.ifc", true, Ifc("Betoon 180", new Vec2(6.03, 0.15), new Vec2(6.03, 5.85), 0.18));
            ModelWallBuildResult r = ModelWallBuilder.Build(With(ar, ek), Ground);

            PaidOnce(r, 6, 0.4, 5.6);
            Assert.Equal(2, Rooms(r));
            Assert.Equal(0, r.Sources[1].Duplicates);
            Assert.Equal(1, r.Sources[0].Duplicates);
            Assert.DoesNotContain(r.Groups, g => g.LineStyleName == "SS-01 200" && g.TotalLengthM > 0.5);
            WallLineGroup core = r.Groups.Single(g => g.LineStyleName == "Betoon 180 (IFC)");
            Assert.Equal(new[] { "EK.ifc" }, core.Models);
            Assert.Equal(WallAbsorptionPreset.Concrete, core.WallType.Surface);
            Assert.Contains("also in another model", r.Sources[0].Caption());
        }

        [Fact]
        public void AWallWithARatingInTheModel_StaysBeforeAGuessedOne()
        {
            ModelWall rated = Revit("SS-01 200", new Vec2(6, 0), new Vec2(6, 6), 0.2);
            rated.AcousticRating = "Rw 48 dB";
            ModelWallBuildResult r = ModelWallBuilder.Build(With(Model("AR", false, Shell().Concat(new[] { rated }).ToArray()),
                Model("EK", true, Ifc("Betoon 200", new Vec2(6, 0), new Vec2(6, 6), 0.2))), Ground);
            Assert.DoesNotContain(r.Groups, g => g.LineStyleName.StartsWith("Betoon"));
            Assert.Equal(1, r.Sources[1].Duplicates);
            PaidOnce(r, 6, 0.4, 5.6);
        }

        [Fact]
        public void ACoreOverPartOfAWall_IsContinuedByTheOtherModelsWall()
        {
            // Concrete from y = 0 to 2.5 in the engineer's model, 80 mm beside the middle of the architect's wall
            ModelWallBuildResult r = ModelWallBuilder.Build(With(
                Model("AR", false, Shell().Concat(new[] { Revit("SS-01 150", new Vec2(6, 0), new Vec2(6, 6), 0.15) }).ToArray()),
                Model("EK", true, Ifc("Betoon 200", new Vec2(6.08, 0.15), new Vec2(6.08, 2.5), 0.2))), Ground);
            PaidOnce(r, 6, 0.4, 2.35);
            PaidOnce(r, 6, 2.65, 5.6);
            Assert.True(Crossed(r, new Vec2(5, 2.5), new Vec2(7, 2.503)) >= 1);   // no slot at the step
            Assert.Equal(2, Rooms(r));
            Assert.Equal(0, r.Duplicates);   // each model has a part of its own
        }

        [Fact]
        public void WallsOnlyOneModelHas_AllCount()
        {
            // The architect has the outside walls, the engineer a shear wall, the interior designer a partition
            ModelWallBuildResult r = ModelWallBuilder.Build(With(Model("AR", false, Shell()),
                Model("EK", true, Ifc("Betoon 200", new Vec2(4, 0.15), new Vec2(4, 5.85), 0.2)),
                Model("SA", false, Revit("Kipssein 100", new Vec2(8, 0), new Vec2(8, 6), 0.1))), Ground);
            Assert.Equal(3, Rooms(r));
            Assert.Equal(0, r.Duplicates);
            PaidOnce(r, 4, 0.4, 5.6);
            PaidOnce(r, 8, 0.4, 5.6);
        }

        [Fact]
        public void ADoorInOneModel_GoesThroughTheOthersWallToo()
        {
            var ar = Shell().Concat(new[]
            {
                Revit("SS-01 100", new Vec2(5.85, 0), new Vec2(5.85, 6), 0.1),
                Opening(ModelWallKind.Door, "SU-01", new Vec2(5.85, 2), new Vec2(5.85, 3))
            }).ToArray();
            ModelWallBuildResult r = ModelWallBuilder.Build(With(Model("AR", false, ar),
                Model("EK", true, Ifc("Betoon 200", new Vec2(6, 0.15), new Vec2(6, 5.85), 0.2))), Ground);
            WallSegment2D door = Assert.Single(r.Groups.Single(g => g.LineStyleName == "Door SU").Segments);
            Assert.Equal(6.0, door.Start.X, 6);   // on the wall that stayed
            Assert.Equal(1.0, door.Length, 6);
            PaidOnce(r, 6, 0.4, 5.6);
            Assert.Equal(2, Rooms(r));
            Assert.Equal(1, r.OpeningsInWalls);
        }

        [Fact]
        public void TheSameDoorAndColumnInTwoModels_CountOnce()
        {
            var ar = Shell().Concat(new[]
            {
                Ifc("SS-01 150", new Vec2(6, 0), new Vec2(6, 6), 0.15, (2, 3.02)), Opening(ModelWallKind.Door, "SU-01", new Vec2(6, 2.01), new Vec2(6, 3.01)),
                Column("Betoon 400", 3, 3, 0.2)
            }).ToArray();
            ModelWallBuildResult r = ModelWallBuilder.Build(With(Model("AR", false, ar),
                Model("SA", false, Opening(ModelWallKind.Door, "D1", new Vec2(6.05, 2.1), new Vec2(6.05, 2.95))),
                Model("EK", true, Column("Betoon 380", 3.01, 3, 0.19))), Ground);
            Assert.Single(r.Groups.Where(g => g.LineStyleName.StartsWith("Door")).SelectMany(g => g.Segments));
            Assert.Equal(1, r.Columns);
            Assert.Equal(new[] { 0, 1, 1 }, r.Sources.Select(s => s.Duplicates));
            Assert.Equal(0, r.EmptyOpenings);   // the 2 cm around the door are its frame
            Assert.Equal(2, Rooms(r));
            PaidOnce(r, 6, 0.4, 5.6);
        }

        [Fact]
        public void OnlyWallsNothingIsKnownAbout_AreToCheck()
        {
            ModelWall layered = Ifc("VS-02 200", new Vec2(4, 0), new Vec2(4, 6), 0.2), rated = Ifc("SS-02 100", new Vec2(8, 0), new Vec2(8, 6), 0.1);
            layered.Materials.Add("Betoon C30/37");
            rated.AcousticRating = "Rw 48 dB";
            ModelWall unknownLayer = Ifc("SS-03 150", new Vec2(10, 0), new Vec2(10, 6), 0.15);
            unknownLayer.Materials.Add("Soojustus - klaasvill");   // insulation is not what the wall is made of
            ModelWallBuildResult r = ModelWallBuilder.Build(With(Model("AR", true, Shell()
                .Concat(new[] { Ifc("SS-01 150", new Vec2(6, 0), new Vec2(6, 6), 0.15, (2, 3)), Opening(ModelWallKind.Door, "SU-01", new Vec2(6, 2.01), new Vec2(6, 2.99)),
                    layered, rated, unknownLayer, Ifc("Kipssein 100", new Vec2(2, 0), new Vec2(2, 6), 0.1), Column("M1", 3, 3, 0.2) }).ToArray())), Ground);
            Assert.Equal(new[] { "Exterior 300 (IFC)", "SS-01 150 (IFC)", "SS-03 150 (IFC)" },
                r.Groups.Where(g => g.NeedsCheck).Select(g => g.LineStyleName).OrderBy(n => n));
            Assert.All(r.Groups, g => Assert.NotNull(g.TypeGuessed));
        }

        [Fact]
        public void AnOpeningWithoutADoor_IsOpen_AndShownAsItsOwnRow()
        {
            ModelWallBuildResult r = ModelWallBuilder.Build(With(Model("AR", true, Shell()
                .Concat(new[] { Ifc("SS-01 150", new Vec2(6, 0), new Vec2(6, 6), 0.15, (2, 3.5)) }).ToArray())), Ground);
            WallLineGroup open = r.Groups.Single(g => g.LineStyleName == ModelWallBuilder.EmptyOpeningGroup);
            Assert.Equal("open", open.WallType.Key);
            Assert.False(open.UserEdited);
            WallSegment2D s = Assert.Single(open.Segments);
            Assert.Equal(1.5, s.Length, 6);
            Assert.Equal(1, r.EmptyOpenings);
            Assert.Equal(0, Crossed(r, new Vec2(5, 2.8), new Vec2(7, 2.81)));
            Assert.Equal(1, Crossed(r, new Vec2(5, 4.5), new Vec2(7, 4.51)));
            Assert.Equal(1, Rooms(r));
        }

        [Fact]
        public void AnOpeningTheOtherModelCloses_IsClosed()
        {
            // The core has a hole the architect's lining covers
            ModelWallBuildResult r = ModelWallBuilder.Build(With(
                Model("AR", false, Shell().Concat(new[] { Revit("SS-01 100", new Vec2(6.1, 0), new Vec2(6.1, 6), 0.1) }).ToArray()),
                Model("EK", true, Ifc("Betoon 200", new Vec2(6, 0.15), new Vec2(6, 5.85), 0.2, (2, 3.5)))), Ground);
            Assert.Equal(0, r.EmptyOpenings);
            Assert.Equal(2, Rooms(r));
            Assert.Equal(1, Crossed(r, new Vec2(5, 2.8), new Vec2(7, 2.81)));
        }

        [Fact]
        public void TwoWallsSideBySideInOneModel_StayTwo_OneInsideTheOtherIsOne()
        {
            ModelWallBuildResult beside = ModelWallBuilder.Build(With(Model("AR", false, Revit("A 150", new Vec2(0, 0), new Vec2(6, 0), 0.15),
                Revit("B 100", new Vec2(0, 0.13), new Vec2(6, 0.13), 0.1))), Ground);
            Assert.Equal(2, Crossed(beside, new Vec2(3, -1), new Vec2(3.01, 1)));

            ModelWallBuildResult inside = ModelWallBuilder.Build(With(Model("AR", false, Revit("A 313", new Vec2(0, 0), new Vec2(6, 0), 0.313),
                Revit("B 100", new Vec2(0, 0.1), new Vec2(6, 0.1), 0.1))), Ground);
            Assert.Equal(1, Crossed(inside, new Vec2(3, -1), new Vec2(3.01, 1)));
            Assert.Equal(0, inside.Duplicates);
        }

        [Fact]
        public void ALowWall_DoesNotReplaceAFullHeightOne()
        {
            ModelWallBuildResult r = ModelWallBuilder.Build(With(Model("AR", false, Revit("Kips 100", new Vec2(0, 0), new Vec2(6, 0), 0.1)),
                Model("EK", true, new ModelWall { GroupName = "Betoon 300", Centerline = { new Vec2(0, 0), new Vec2(6, 0) }, ThicknessM = 0.3, BaseZ = 0, TopZ = 1.4 })), Ground);
            Assert.Equal("Kips 100", Assert.Single(r.Groups).LineStyleName);
        }

        [Fact]
        public void LowWallsOfAType_AreARowOfTheirOwn()
        {
            // The same type as a partition and as a 1.3 m screen, which starts under the floor finish
            ModelWallBuildResult r = ModelWallBuilder.Build(With(Model("AR", true, Ifc("SS-01 150", new Vec2(0, 0), new Vec2(6, 0), 0.15),
                Revit("SS-01 150", new Vec2(3, 1), new Vec2(3, 5), 0.15, -0.1, 1.3))), Ground);
            Assert.Equal(new[] { "SS-01 150 (IFC)", "SS-01 150, low (IFC)" }, r.Groups.Select(g => g.LineStyleName));
            Assert.Equal(new[] { 0, 1.3 }, r.Groups.Select(g => g.HeightM));
            WallSegment2D low = Assert.Single(r.Groups[1].Segments);
            Assert.Equal(0, low.BaseElevationM, 9);
            Assert.Equal(1.3, low.HeightM, 9);
            Assert.Equal(r.Groups[0].WallType.Key, r.Groups[1].WallType.Key);
        }

        [Fact]
        public void ALowWallWithGlassOnIt_ClosesTheRoom()
        {
            // A sill wall just above ear height, the window on it a separate element: the plan's cut meets the sill only
            ModelWall sill = Revit("Sein 200", new Vec2(0, 0), new Vec2(6, 0), 0.2, 0, 1.25);
            var window = new ModelWall { Kind = ModelWallKind.Window, GroupName = "Windows", Points = Solid.Outline(new Vec2(0, 0), new Vec2(6, 0), 0.1), BaseZ = 1.25, TopZ = 3 };
            WallLineGroup g = Assert.Single(ModelWallBuilder.Build(With(Model("AR", false, sill, window)), Ground).Groups);
            Assert.Equal("Sein 200", g.LineStyleName);
            Assert.True(JobInputBuilder.IsEnclosing(g));

            // Over a short stretch only, the sill stays a low wall
            window.Points = Solid.Outline(new Vec2(0, 0), new Vec2(2, 0), 0.1);
            Assert.Equal(1.25, Assert.Single(ModelWallBuilder.Build(With(Model("AR", false, sill, window)), Ground).Groups).HeightM);
        }

        [Fact]
        public void AHigherPartOfTheFloor_HasItsOwnWalls_NotThoseUnderIt()
        {
            const double up = 1.6;
            ModelWall Up(string type, Vec2 a, Vec2 b, double t, double z1 = 4.4)
            {
                ModelWall w = Revit(type, a, b, t, up, z1);
                w.Section = new List<List<SectionEdge>> { Solid.Section(a, b, t, up, z1, up + Solid.Cut) };
                return w;
            }
            ModelWall DoorUp(string mark, Vec2 a, Vec2 b)
            {
                ModelWall d = Opening(ModelWallKind.Door, mark, a, b);
                d.BaseZ = up;
                d.TopZ = up + 2.1;
                return d;
            }
            ModelWall Window(double x0, double y, double x1, double z0, double z1) => new ModelWall
            {
                Kind = ModelWallKind.Window, GroupName = "Windows", Points = Solid.Outline(new Vec2(x0, y), new Vec2(x1, y), 0.1), BaseZ = z0, TopZ = z1
            };

            // 12 × 6 m on the floor and, east of it, 8 × 6 m half a floor up, in two rooms. The engineer's model has what
            // carries the higher part: a wall and a column from the floor below that end at its slab.
            var ar = Model("AR", false, Shell().Select(w => { w.TopZ = 4.4; return w; }).Concat(new[]
            {
                Up("Exterior 300", new Vec2(12, 0), new Vec2(20, 0), 0.3), Up("Exterior 300", new Vec2(20, 0), new Vec2(20, 6), 0.3),
                Up("Exterior 300", new Vec2(20, 6), new Vec2(12, 6), 0.3), Up("SS-01 150", new Vec2(16, 0), new Vec2(16, 6), 0.15),
                DoorUp("U-1", new Vec2(16, 2), new Vec2(16, 2.9)), DoorUp("U-2", new Vec2(12, 3), new Vec2(12, 3.9)),
                Window(13, 0, 15, up + 0.9, up + 2.4), Window(2, 0, 5, up + 0.9, up + 2.4)
            }).ToArray());
            var ek = Model("EK", false, Revit("Betoon 350", new Vec2(14, 0.5), new Vec2(18, 5.5), 0.35, -4.8, 1.2),
                Revit("Betoon 200", new Vec2(12.5, 0), new Vec2(12.5, 6), 0.2, 0, 1.25), Column("Post", 18, 3, 0.3));
            ek.Walls[2].BaseZ = -3.2;
            ek.Walls[2].TopZ = 1.55;
            ModelWallBuildResult r = ModelWallBuilder.Build(With(ar, ek), Ground);

            Assert.Equal(new[] { up }, r.Floor.RaisedM);
            Assert.Equal(3, Rooms(r));
            PaidOnce(r, 16, 0.4, 5.6);
            Assert.DoesNotContain(r.Groups, g => g.LineStyleName == "Betoon 350" || g.LineStyleName.StartsWith("Column"));
            // The wall under the slab's edge starts on this floor: a low one there
            Assert.Equal(1.25, r.Groups.Single(g => g.LineStyleName == "Betoon 200").HeightM);
            Assert.Equal(2, r.Groups.Single(g => g.LineStyleName == "Door U").SegmentCount);
            // Of the windows, the one in the higher part; the other is high up in the main floor's wall
            WallSegment2D window = Assert.Single(r.Groups.Single(g => g.LineStyleName == "Windows").Segments);
            Assert.InRange(window.Start.X, 12.9, 15.1);
            Assert.All(r.Groups.Single(g => g.LineStyleName == "SS-01 150").Segments, s => Assert.Equal(up, s.BaseElevationM));
        }

        [Theory]
        [InlineData(0.20, true)]    // hung before the wall: its middle 20 cm from the wall's
        [InlineData(0.27, true)]
        [InlineData(0.60, false)]   // something else than this wall's windows
        public void WindowsHungBeforeAWall_CloseTheHolesBehindThem(double off, bool closed)
        {
            // An outside wall with one long hole, its three windows in the plane outside its face, 13 cm between them
            ModelWall front = Ifc("KFA 200", new Vec2(0, 0), new Vec2(12, 0), 0.2, (2, 8));
            ModelWall Window(double x0, double x1) => Opening(ModelWallKind.Window, "", new Vec2(x0, -off), new Vec2(x1, -off), 0.04);
            ModelWallBuildResult r = ModelWallBuilder.Build(With(Model("AR", true, Shell().Skip(1).Append(front)
                .Append(Window(2, 3.9)).Append(Window(4.03, 5.93)).Append(Window(6.06, 8)).ToArray())), Ground);
            Assert.Equal(closed ? 1 : 0, Rooms(r));
            Assert.Equal(!closed, r.Groups.Any(g => g.LineStyleName == ModelWallBuilder.EmptyOpeningGroup));
        }

        [Theory]
        [InlineData(0.15, 2)]   // up to the outside wall's inner face
        [InlineData(0.24, 2)]   // half its own thickness more: the corner touches
        [InlineData(0.40, 1)]   // a real gap stays one
        public void AWallThatStopsAtAnothersFace_ClosesTheRoom(double from, int rooms)
        {
            // In one model, so nothing says that the two belong together but that they touch
            var concrete = Revit("Betoon 200", new Vec2(6, from), new Vec2(6, 6), 0.2);
            Assert.Equal(rooms, Rooms(ModelWallBuilder.Build(With(Model("AR", false, Shell().Append(concrete).ToArray())), Ground)));
            // Another wall meeting its end there does not close the gap either
            var lining = Revit("Kips 40", new Vec2(6, from), new Vec2(8, from), 0.04);
            Assert.Equal(rooms, Rooms(ModelWallBuilder.Build(With(Model("AR", false, Shell().Append(concrete).Append(lining).ToArray())), Ground)));
        }

        [Fact]
        public void ACurtainWall_IsGlass_WhateverItsName()
        {
            var curtain = new ModelWall { GroupName = "VS-05", IsGlazed = true, Centerline = { new Vec2(0, 0), new Vec2(6, 0) }, TopZ = 3 };
            WallLineGroup g = Assert.Single(ModelWallBuilder.Build(With(Model("AR", false, curtain)), Ground).Groups);
            Assert.Equal("glass_curtain", g.WallType.Key);
            Assert.Equal("VS-05", g.LineStyleName);   // a Revit wall keeps its type's name
        }

        [Fact]
        public void Listeners_StandOnTheirRoomsFloor_AndNotInAColumn()
        {
            const double up = 1.6;
            WallSegment2D Seg(double x0, double y0, double x1, double y1, bool raised = false) =>
                new WallSegment2D { Start = new Vec2(x0, y0), End = new Vec2(x1, y1), RaisedFloorM = raised ? up : (double?)null };
            // 6 × 6 m on the floor with a column in it, the room east of it half a floor up
            var walls = new List<WallSegment2D>
            {
                Seg(0, 0, 6, 0), Seg(6, 0, 6, 6), Seg(6, 6, 0, 6), Seg(0, 6, 0, 0),
                Seg(6, 0, 12, 0, true), Seg(12, 0, 12, 6, true), Seg(12, 6, 6, 6, true),
                Seg(2.75, 2.75, 3.25, 2.75), Seg(3.25, 2.75, 3.25, 3.25), Seg(3.25, 3.25, 2.75, 3.25), Seg(2.75, 3.25, 2.75, 2.75)
            };
            var boundary = new RoomPolygon { Vertices = new List<Vec2> { new Vec2(0, 0), new Vec2(12, 0), new Vec2(12, 6), new Vec2(0, 6) } };
            List<RoomPolygon> rooms = JobInputBuilder.BuildRooms(new[] { boundary }, walls).OrderBy(r => r.FloorElevationM).ToList();
            Assert.Equal(new[] { 0, up }, rooms.Select(r => r.FloorElevationM));
            Assert.Equal(new[] { 0, up }, rooms.Select(r => r.RaisedM));

            var (_, receivers) = JobInputBuilder.BuildRoomsAndReceivers(new[] { boundary }, walls,
                new AnalysisSettings { GridSpacingM = 0.25, ReceiverHeightM = 1.2 });
            Assert.All(receivers, p => Assert.Equal(p.Position.X > 6 ? up + 1.2 : 1.2, p.Position.Z, 9));
            Assert.DoesNotContain(receivers, p => Math.Abs(p.Position.X - 3) < 0.24 && Math.Abs(p.Position.Y - 3) < 0.24);
            Assert.Equal(Enumerable.Range(0, receivers.Count), receivers.Select(p => p.Index));

            // A speaker on that part's own level belongs there; one on the floor above it does not
            SpeakerInstance S(int id, double x, double level) =>
                new SpeakerInstance { ElementId = id, Position = new Vec3(x, 3, level + 2.5), LevelName = "L", LevelElevationM = level };
            var found = SpeakerFinder.InsideBoundary(new[] { S(1, 9, up), S(2, 9, 0), S(3, 9, 4), S(4, 1, up), S(5, 1, 0) }, new[] { boundary }, out int other, rooms);
            Assert.Equal(new[] { 1, 2, 5 }, found.Select(s => s.ElementId));
            Assert.Equal(2, other);
            Assert.True(RunPreflight.IsOnRaisedFloor(S(1, 9, up), rooms));
            Assert.False(RunPreflight.IsOnRaisedFloor(S(4, 1, up), rooms));
        }

        [Fact]
        public void ACurvedRevitWall_FollowsItsArc()
        {
            var arc = Enumerable.Range(0, 41).Select(i => new Vec2(5 * Math.Cos(i * Math.PI / 40), 5 * Math.Sin(i * Math.PI / 40))).ToList();
            WallLineGroup g = Assert.Single(ModelWallBuilder.Build(With(Model("AR", false,
                new ModelWall { GroupName = "W", Centerline = arc, ThicknessM = 0.2, TopZ = 3 })), Ground).Groups);
            Assert.InRange(g.TotalLengthM, 15.5, 15.71);   // half a circle of radius 5 m
            Assert.True(g.SegmentCount > 5);
            Assert.All(g.Segments, s => Assert.InRange(((s.Start + s.End) * 0.5).Length, 4.98, 5.001));
        }

        [Fact]
        public void AnIfcFileAxisBesideTheWall_IsMovedOntoItsBody()
        {
            // Two walls line the file up; the third one's axis lies 13 cm beside its body in the file
            IfcFileWall F(string guid, Vec2 a, Vec2 b, double t) => new IfcFileWall { GlobalId = guid, Centerline = { a, b }, ThicknessM = t };
            ModelWall W(string guid, Vec2 a, Vec2 b, double t) { ModelWall w = Ifc("W", a, b, t); w.IfcGuid = guid; return w; }
            var source = Model("AR.ifc", true, W("a", new Vec2(0, 0), new Vec2(10, 0), 0.2), W("b", new Vec2(0, 0), new Vec2(0, 8), 0.2),
                W("c", new Vec2(10, 0), new Vec2(10, 8), 0.2), W("d", new Vec2(0, 8), new Vec2(10, 8), 0.3));
            source.File = new IfcFileData
            {
                Walls =
                {
                    F("a", new Vec2(0, 0), new Vec2(10, 0), 0.2), F("b", new Vec2(0, 0), new Vec2(0, 8), 0.2), F("c", new Vec2(10, 0), new Vec2(10, 8), 0.2),
                    F("d", new Vec2(0, 8.13), new Vec2(10, 8.13), 0.3)
                }
            };
            ModelWallBuildResult r = ModelWallBuilder.Build(With(source), Ground);
            Assert.Equal(4, r.FromFile);
            Assert.Contains(r.Groups.SelectMany(g => g.Segments), s => Math.Abs(s.Start.Y - 8) < 0.02 && Math.Abs(s.End.Y - 8) < 0.02);
        }

        [Fact]
        public void Report_NamesWhatEachModelGave()
        {
            var other = Model("EK", true, Ifc("Betoon 200", new Vec2(4, 0), new Vec2(4, 6), 0.2));
            other.Walls[0].BaseZ = 3.5;
            other.Walls[0].TopZ = 7;
            ModelWallBuildResult r = ModelWallBuilder.Build(With(Model("AR", false, Shell()), other, Model("KV", true)), Ground);
            Assert.Equal("4 walls", r.Sources[0].Caption());
            Assert.Equal("No walls on this floor", r.Sources[1].Caption());
            Assert.Equal("No walls", r.Sources[2].Caption());
            Assert.Equal(1, r.OtherLevel);
        }
    }
}
