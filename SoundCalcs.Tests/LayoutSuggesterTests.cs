using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using SoundCalcs.Compute;
using SoundCalcs.Domain;
using SoundCalcs.Report;
using Xunit;

namespace SoundCalcs.Tests
{
    /// <summary>"Suggest a speaker layout" as a whole. The harness scenario suggested_layout checks the numbers.</summary>
    public class LayoutSuggesterTests
    {
        const string Old = "Old : 6W", New = "New : Cone";
        static readonly Vec2 Left = new Vec2(4, 3), Right = new Vec2(10, 3);

        /// <summary>Two rooms, 8×6 m and 4×6 m, each with a speaker 2.7 m above the floor.</summary>
        static AnalysisArea Area() => new AnalysisArea
        {
            Name = "Floor",
            Settings = new AnalysisSettings { GridSpacingM = 1 },
            BoundaryRooms = { new RoomPolygon { Name = "Boundary", Vertices = new List<Vec2> { new Vec2(0, 0), new Vec2(12, 0), new Vec2(12, 6), new Vec2(0, 6) } } },
            WallGroups =
            {
                new WallLineGroup
                {
                    LineStyleName = "Walls", WallType = WallTypeCatalog.All.First(w => w.Key == "concrete_200"),
                    Segments = new List<WallSegment2D> { S(0, 0, 12, 0), S(12, 0, 12, 6), S(12, 6, 0, 6), S(0, 6, 0, 0), S(8, 0, 8, 6) }
                }
            },
            SpeakerGroups =
            {
                new SpeakerTypeGroup
                {
                    TypeKey = Old, FamilyName = "Old", TypeName = "6W", Mapping = Data(Old, 75),
                    Instances = new List<SpeakerInstance> { Speaker(1, 2, 3), Speaker(2, 10, 3) }
                }
            }
        };

        static WallSegment2D S(double x1, double y1, double x2, double y2) => new WallSegment2D { Start = new Vec2(x1, y1), End = new Vec2(x2, y2), ThicknessM = 0.2 };

        static SpeakerInstance Speaker(int id, double x, double y) => new SpeakerInstance
        {
            ElementId = id, TypeKey = Old, Position = new Vec3(x, y, 2.7), FacingDirection = new Vec3(0, 0, -1), LevelName = "1. korrus", ElevationFromLevelM = 2.7
        };

        static SpeakerProfileMapping Data(string key, double level) => new SpeakerProfileMapping
        {
            TypeKey = key, ProfileSource = ProfileSourceType.SimpleConical, OnAxisSplDb = level, ConeHalfAngleDeg = 60
        };

        static LayoutRequest Request(double level = 88, params Vec2[] rooms) => new LayoutRequest
        {
            Area = Area(), Name = "Floor (suggested)", RoomPoints = rooms.Length > 0 ? rooms.ToList() : new List<Vec2> { Left },
            Speaker = new SpeakerTypeGroup { TypeKey = New, FamilyName = "New", TypeName = "Cone", Mapping = Data(New, level) },
            Criteria = new ReportCriteria { SplMinDbA = 75 }
        };

        static LayoutSuggestion Suggest(LayoutRequest r) => LayoutSuggester.Suggest(r, CancellationToken.None, null);

        static List<SpeakerInstance> All(AnalysisArea a) => a.SpeakerGroups.SelectMany(g => g.Instances).ToList();

        [Fact]
        public void ThePickedRoomGetsANewLayout_TheOtherKeepsItsSpeaker()
        {
            LayoutRequest request = Request();
            string before = JsonConvert.SerializeObject(request.Area);
            LayoutSuggestion s = Suggest(request);

            Assert.Equal(before, JsonConvert.SerializeObject(request.Area));
            Assert.Equal("Floor (suggested)", s.Area.Name);
            Assert.NotEqual(request.Area.Id, s.Area.Id);
            SuggestedRoom room = Assert.Single(s.Area.SuggestedRooms);
            Assert.True(room.Met);
            List<SpeakerInstance> suggested = All(s.Area).Where(i => i.IsSuggested).ToList();
            Assert.Equal(room.SpeakerCount, suggested.Count);
            Assert.All(suggested, i => Assert.True(i.TypeKey == New && i.Position.X < 8 && i.LevelName == "1. korrus"));
            Assert.Equal(suggested.Count, suggested.Select(i => i.ElementId).Distinct().Count());
            Assert.Equal(2, Assert.Single(All(s.Area), i => !i.IsSuggested).ElementId);
        }

        [Fact]
        public void TheResultIsTheAreasOwnCalculation()
        {
            LayoutSuggestion s = Suggest(Request(88, Left, Right));
            AcousticJobInput job = JobInputBuilder.BuildForArea(s.Area, CalculationQuality.Full);
            AcousticJobOutput output = JobRunner.Compute(job, CancellationToken.None, null);
            Assert.Equal(output.Results.Select(r => r.SplDbA), s.Output.Results.Select(r => r.SplDbA));
            Assert.Equal(output.Results.Select(r => r.Sti), s.Output.Results.Select(r => r.Sti));
            Assert.All(CriteriaEvaluator.AssessRooms(job, output, new ReportCriteria { SplMinDbA = 75 }, new ReportText(ReportLanguage.English)),
                r => Assert.Equal(RoomOutcome.Pass, r.Outcome));
        }

        [Fact]
        public void TheCeilingHeightKnownFromTheOldSpeakers_Stays()
        {
            LayoutSuggestion s = Suggest(Request());
            RoomPolygon room = s.Input.Rooms.Single(r => r.ContainsPoint(Left));
            Assert.Equal(2.7, room.CeilingHeightM, 9);
            Assert.All(All(s.Area).Where(i => i.IsSuggested), i => Assert.Equal(2.7, i.Position.Z, 9));
        }

        [Fact]
        public void AMountingHeight_IsUsed_ButNotAboveTheCeiling()
        {
            LayoutRequest low = Request(), high = Request();
            low.MountingHeightM = 2.2;
            high.MountingHeightM = 5;
            Assert.All(All(Suggest(low).Area).Where(i => i.IsSuggested), i => Assert.Equal(2.2, i.Position.Z, 9));
            Assert.All(All(Suggest(high).Area).Where(i => i.IsSuggested), i => Assert.Equal(2.7, i.Position.Z, 9));
        }

        [Fact]
        public void SuggestingAgain_ReplacesTheEarlierSuggestion()
        {
            LayoutRequest again = Request(82);
            again.Area = Suggest(Request(88, Left, Right)).Area;
            LayoutSuggestion s = Suggest(again);
            Assert.Equal(s.Area.SuggestedRooms.Single().SpeakerCount, All(s.Area).Count(i => i.Position.X < 8));
            Assert.Equal(All(again.Area).Count(i => i.Position.X > 8), All(s.Area).Count(i => i.Position.X > 8));
            Assert.Equal(All(s.Area).Count, All(s.Area).Select(i => i.ElementId).Distinct().Count());
        }

        [Fact]
        public void AWeakerSpeaker_TakesMoreOfThem()
        {
            int strong = Suggest(Request(90)).Area.SuggestedRooms[0].SpeakerCount;
            SuggestedRoom weak = Suggest(Request(80)).Area.SuggestedRooms[0];
            Assert.True(weak.Met && weak.SpeakerCount > strong, $"{strong} and {weak.SpeakerCount}: {weak.Note}");
        }

        [Fact]
        public void ALowerTapIsOffered_WhenItIsEnough()
        {
            LayoutRequest r = Request();
            r.Speaker.Mapping.SensitivityDb = 90;
            r.Speaker.Mapping.TapPowerW = 6;
            r.Speaker.Mapping.OnAxisSplDb = 97.8;
            Assert.True(r.Speaker.Mapping.LevelIsCalculated);
            SuggestedRoom room = Suggest(r).Area.SuggestedRooms.Single();
            Assert.True(room.Met);
            Assert.Equal(1, room.SpeakerCount);
            Assert.Matches(@"^A tap of (3|1\.5|0\.75|0\.38) W is enough\.$", room.Note);
        }

        [Fact]
        public void TooMuchReverberation_SaysSo()
        {
            LayoutRequest r = Request();
            r.Area.Settings.AutoRt60PerRoom = false;
            r.Area.Settings.RT60ByBand = Enumerable.Repeat(5.0, 7).ToArray();
            SuggestedRoom room = Suggest(r).Area.SuggestedRooms.Single();
            Assert.False(room.Met);
            Assert.StartsWith("Reverberation keeps the STI at 0.", room.Note);
        }

        [Fact]
        public void Cancelling_StopsIt()
        {
            using (var cancel = new CancellationTokenSource())
            {
                cancel.Cancel();
                Assert.ThrowsAny<OperationCanceledException>(() => LayoutSuggester.Suggest(Request(), cancel.Token, null));
            }
        }

        [Fact]
        public void ProgressOnlyGoesUp_AndEndsAtOne()
        {
            var seen = new List<double>();
            LayoutSuggester.Suggest(Request(80, Left, Right), CancellationToken.None, new Collect(seen));
            Assert.Equal(seen.OrderBy(v => v), seen);
            Assert.Equal(1, seen.Last());
        }

        class Collect : IProgress<double>
        {
            readonly List<double> _to;
            public Collect(List<double> to) { _to = to; }
            public void Report(double value) { lock (_to) _to.Add(value); }
        }

        [Fact]
        public void APointOutsideTheBoundary_IsRefused()
            => Assert.Throws<InvalidOperationException>(() => Suggest(Request(88, new Vec2(100, 100))));

        [Fact]
        public void TheProjectFileKeepsTheSuggestion_AndTheFingerprintLeavesItOut()
        {
            AnalysisArea a = Suggest(Request()).Area;
            AnalysisArea b = JsonConvert.DeserializeObject<AnalysisArea>(JsonConvert.SerializeObject(a))!;
            Assert.Equal(a.SuggestedRooms[0].Layout, b.SuggestedRooms[0].Layout);
            Assert.Equal(All(a).Count(i => i.IsSuggested), All(b).Count(i => i.IsSuggested));
            string stamp = AreaFingerprint.Compute(a);
            Assert.Equal(stamp, AreaFingerprint.Compute(b));
            b.SuggestedRooms = null;
            Assert.Equal(stamp, AreaFingerprint.Compute(b));
        }

        [Fact]
        public void SuggestedAreas_AreNamedAfterTheirOriginal()
        {
            var p = new SoundCalcsProject { Areas = { new AnalysisArea { Name = "Floor" } } };
            Assert.Equal("Floor (suggested)", p.SuggestedAreaName("Floor"));
            p.Areas.Add(new AnalysisArea { Name = "Floor (suggested)" });
            Assert.Equal("Floor (suggested 2)", p.SuggestedAreaName("Floor"));
            Assert.Equal("Floor (suggested 2)", p.SuggestedAreaName("Floor (suggested)"));
        }
    }
}
