using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.IO;
using Xunit;

namespace SoundCalcs.Tests
{
    public class RoomSettingsTests
    {
        static List<Vec2> Rect(double x0, double y0, double x1, double y1) =>
            new List<Vec2> { new Vec2(x0, y0), new Vec2(x1, y0), new Vec2(x1, y1), new Vec2(x0, y1) };

        static RoomPolygon Room(double x0 = 0, double y0 = 0, double x1 = 10, double y1 = 8) =>
            new RoomPolygon { Vertices = Rect(x0, y0, x1, y1), Name = "Boundary – Room 1" };

        static SpeakerInstance Speaker(double z) => new SpeakerInstance { Position = new Vec3(5, 4, z) };

        static RoomPolygon Resolve(RoomSettings s, params SpeakerInstance[] speakers)
        {
            RoomPolygon r = Room();
            JobInputBuilder.ApplyRoomSettings(new[] { r }, speakers, s == null ? null : new[] { s });
            return r;
        }

        static RoomSettings At(double x, double y, double? typed = null, double? model = null,
            CeilingHeightSource source = CeilingHeightSource.ModelCeiling) =>
            new RoomSettings { AnchorX = x, AnchorY = y, CeilingHeightM = typed, ModelHeightM = model, ModelHeightSource = source };

        static void Expect(double h, CeilingHeightSource source, RoomPolygon r)
        {
            Assert.Equal(h, r.CeilingHeightM, 9);
            Assert.Equal(source, r.CeilingSource);
        }

        [Fact]
        public void Height_TypedThenCeilingThenSpeakersThenSlabThenAssumed()
        {
            Expect(6, CeilingHeightSource.Entered, Resolve(At(5, 4, 6, 2.7), Speaker(3)));
            Expect(2.7, CeilingHeightSource.ModelCeiling, Resolve(At(5, 4, null, 2.7), Speaker(3)));
            Expect(3, CeilingHeightSource.Speakers, Resolve(At(5, 4, null, 3.6, CeilingHeightSource.ModelSlab), Speaker(3)));
            Expect(3.6, CeilingHeightSource.ModelSlab, Resolve(At(5, 4, null, 3.6, CeilingHeightSource.ModelSlab)));
            Expect(4, CeilingHeightSource.RevitRoom, Resolve(At(5, 4, null, 4, CeilingHeightSource.RevitRoom)));
            Expect(0, CeilingHeightSource.Assumed, Resolve(null));
            // Another room's values
            Expect(0, CeilingHeightSource.Assumed, Resolve(At(50, 4, 6)));
        }

        [Fact]
        public void Apply_ReplacesValuesLeftFromAnEarlierRun()
        {
            RoomPolygon r = Room();
            r.CeilingHeightM = 5;
            r.BackgroundNoiseByBand = new double[7];
            JobInputBuilder.ApplyRoomSettings(new[] { r }, new SpeakerInstance[0], null);
            Expect(0, CeilingHeightSource.Assumed, r);
            Assert.Null(r.BackgroundNoiseByBand);
        }

        [Fact]
        public void ModelInfo_TakesTheMedianCeilingAndFallsBackInOrder()
        {
            ModelRoomInfo Info(int rays, params (double, bool)[] hits) => new ModelRoomInfo { RayCount = rays, Hits = hits.Select(h => new CeilingHit(h.Item1, h.Item2)).ToList(), RevitRoomHeightM = 4 };

            Assert.Equal((2.7, CeilingHeightSource.ModelCeiling), Info(5, (2.7, true), (2.7, true), (2.4, true), (3.6, false), (2.7, true)).Height());
            // One ceiling island under a slab is not the ceiling
            Assert.Equal((7.0, CeilingHeightSource.ModelSlab), Info(5, (7, false), (7, false), (3, true), (7, false), (7, false)).Height());
            // Mostly open to the sky: the Revit room's height
            Assert.Equal((4.0, CeilingHeightSource.RevitRoom), Info(5, (7, false)).Height());
            // A landing at 1.2 m is not a ceiling
            Assert.Equal((4.0, CeilingHeightSource.RevitRoom), Info(2, (1.2, false), (1.2, false)).Height());
            Assert.Null(new ModelRoomInfo { RayCount = 5 }.Height());
        }

        [Fact]
        public void ModelInfo_KeepsTheTypedHeightAndNamesOnlyTheSameRoom()
        {
            RoomSettings s = At(5, 4, 6);
            var info = new ModelRoomInfo { RayCount = 1, Hits = { new CeilingHit(2.7, true) }, RevitRoomName = "101 Office", RevitRoomAreaM2 = 76 };
            info.ApplyTo(s, Room());
            Assert.Equal(6, s.CeilingHeightM);
            Assert.Equal(2.7, s.ModelHeightM);
            Assert.Equal("101 Office", s.Name);
            Assert.Equal("101 Office", Resolve(s).Name);

            info.RevitRoomAreaM2 = 20;   // one of several Revit rooms in an open plan
            info.ApplyTo(s, Room());
            Assert.Equal("", s.Name);
        }

        [Fact]
        public void InteriorPoints_AvoidHolesAndConcaveCorners()
        {
            var ring = Room();
            ring.Holes.Add(Rect(2, 2, 8, 6));
            var l = new RoomPolygon { Vertices = new List<Vec2> { new Vec2(0, 0), new Vec2(20, 0), new Vec2(20, 2), new Vec2(2, 2), new Vec2(2, 20), new Vec2(0, 20) } };
            foreach (RoomPolygon r in new[] { ring, l, Room() })
            {
                List<Vec2> p = r.InteriorPoints(7);
                Assert.Equal(7, p.Count);
                Assert.All(p, v => Assert.True(r.ContainsPoint(v)));
                Assert.Equal(7, p.Distinct().Count());
                List<Vec2> even = r.EvenPoints(36);
                Assert.Equal(36, even.Distinct().Count());
                Assert.All(even, v => Assert.True(r.ContainsPoint(v)));
            }
            Vec2 middle = Room().InteriorPoints(1).Single();
            Assert.InRange(middle.X, 3.5, 6.5);
            Assert.InRange(middle.Y, 3.5, 4.5);
            Assert.Empty(new RoomPolygon().InteriorPoints(3));
            Assert.Empty(new RoomPolygon().EvenPoints(3));
        }

        [Fact]
        public void Reverberation_CountsTheWallsOfRoomsInsideAsWalls()
        {
            List<WallSegment2D> Walls(List<Vec2> ring) =>
                ring.Select((p, i) => new WallSegment2D { Start = p, End = ring[(i + 1) % ring.Count] }).ToList();
            double[] hard = Enumerable.Repeat(0.02, OctaveBands.Count).ToArray();
            double Rt500(List<RoomPolygon> rooms, List<WallSegment2D> walls, int room)
            {
                JobInputBuilder.EstimateRoomRt60s(rooms, new List<JobInputBuilder.WallLines>
                    { new JobInputBuilder.WallLines { Segments = walls, Absorption = hard } }, hard, hard, 0, 20, 50);
                return rooms[room].RT60ByBand[2];
            }

            // A hall of hard surfaces, empty and with a closet standing free in it
            double empty = Rt500(new List<RoomPolygon> { Room() }, Walls(Rect(0, 0, 10, 8)), 0);
            var around = Room();
            around.Holes.Add(Rect(4, 3, 6, 5));
            double withCloset = Rt500(new List<RoomPolygon> { around }, Walls(Rect(0, 0, 10, 8)).Concat(Walls(Rect(4, 3, 6, 5))).ToList(), 0);
            Assert.InRange(empty, 5, 8);
            Assert.InRange(withCloset, 0.75 * empty, empty);

            // The open area left beside two rooms has only the walls it lies along: a 10 × 3 m corridor's 26 m
            var corridor = new RoomPolygon { Vertices = Rect(0, 0, 10, 8), AreaOverrideM2 = 30 };
            corridor.Holes.Add(Rect(0, 3, 5, 8));
            corridor.Holes.Add(Rect(5, 3, 10, 8));
            Assert.Equal(26, corridor.Perimeter, 1);
            var walls = Walls(Rect(0, 0, 10, 8)).Concat(Walls(Rect(0, 3, 5, 8))).Concat(Walls(Rect(5, 3, 10, 8))).ToList();
            RoomDetector.ComputeEnclosureRatios(new List<RoomPolygon> { corridor }, walls);
            Assert.Equal(1.0, corridor.EnclosureRatio, 2);
            double alone = Rt500(new List<RoomPolygon> { new RoomPolygon { Vertices = Rect(0, 0, 10, 3) } }, walls, 0);
            Assert.Equal(alone, Rt500(new List<RoomPolygon> { corridor }, walls, 0), 1);
        }

        [Fact]
        public void NoisePresets_MatchTheStandardCurves()
        {
            Assert.Equal(new[] { 48.1, 39.9, 34.0, 30.0, 27.0, 24.7, 22.9 }, NoisePresets.NrCurve(30));
            Assert.Equal("NC-35", NoisePresets.Match(new double[] { 52, 45, 40, 36, 34, 33, 32 }).Name);
            Assert.Null(NoisePresets.Match(new double[] { 52, 45, 40, 36, 34, 33, 40 }));
            Assert.Null(NoisePresets.Match(null));
            foreach (NoisePreset p in NoisePresets.All) Assert.Same(p, NoisePresets.Match(p.Bands));
            // A higher curve is louder in every band
            foreach (string kind in new[] { "NC-", "NR-" })
            {
                var curves = NoisePresets.All.Where(p => p.Name.StartsWith(kind)).ToList();
                Assert.Equal(11, curves.Count);
                for (int i = 1; i < curves.Count; i++)
                    Assert.All(Enumerable.Range(0, 7), k => Assert.True(curves[i].Bands[k] > curves[i - 1].Bands[k]));
            }
        }

        [Fact]
        public void Settings_AreCopiedSavedAndFingerprinted()
        {
            var area = new AnalysisArea();
            area.BoundaryRooms.Add(Room());
            string before = AreaFingerprint.Compute(area);
            RoomSettings s = At(5, 4);
            area.RoomSettings.Add(s);
            Assert.Equal(before, AreaFingerprint.Compute(area));   // nothing set yet

            s.ModelHeightM = 2.7;
            string model = AreaFingerprint.Compute(area);
            s.CeilingHeightM = 6;
            string typed = AreaFingerprint.Compute(area);
            s.ModelHeightM = 2.8;
            Assert.Equal(typed, AreaFingerprint.Compute(area));    // not used under a typed height
            s.BackgroundNoiseByBand = (double[])NoisePresets.Find("NC-40").Bands.Clone();
            Assert.Equal(4, new[] { before, model, typed, AreaFingerprint.Compute(area) }.Distinct().Count());

            AnalysisArea copy = area.DeepCopy();
            copy.RoomSettings[0].BackgroundNoiseByBand[0] = 99;
            Assert.Equal(56, s.BackgroundNoiseByBand[0]);

            var project = new SoundCalcsProject();
            project.Areas.Add(area);
            SoundCalcsProject loaded = ProjectStore.Deserialize(ProjectStore.Serialize(project));
            Assert.Equal(AreaFingerprint.Compute(area), AreaFingerprint.Compute(loaded.Areas[0]));
            Assert.Equal(6, loaded.Areas[0].RoomSettings.Single().CeilingHeightM);

            loaded.Areas[0].RoomSettings = null;   // a file from an older version
            loaded.Normalise();
            Assert.Empty(loaded.Areas[0].RoomSettings);
        }

        [Fact]
        public void Preflight_WarnsAboutAssumedHeightsAndSpeakersAboveTheCeiling()
        {
            List<PreflightItem> Check(RoomPolygon room) => RunPreflight.Check(new PreflightInput
            {
                Boundary = { Room() }, WallLineStyleCount = 1, Rooms = { room },
                Speakers = { Speaker(3) }, IncludedSpeakers = { Speaker(3) }
            });
            Assert.Contains(Check(Resolve(null)), i => i.IsWarning && i.Title == "Ceiling height missing" && i.FixPage == "Room");
            Assert.DoesNotContain(Check(Resolve(At(5, 4, 3))), i => i.IsWarning);
            Assert.Contains(Check(Resolve(At(5, 4, 2.4))), i => i.IsWarning && i.Title.Contains("above the ceiling"));
        }
    }
}
