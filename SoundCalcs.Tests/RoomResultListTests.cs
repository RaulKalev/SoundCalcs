using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.Report;
using Xunit;

namespace SoundCalcs.Tests
{
    /// <summary>The Results page's list of rooms against the project's criteria.</summary>
    public class RoomResultListTests
    {
        /// <summary>
        /// Rooms side by side, 4×4 m each with a 1 m grid. STI null = no speaker in the room. Every room is at 70 dB
        /// (68 dBA) with 2 dB of variation.
        /// </summary>
        static (AcousticJobInput, AcousticJobOutput) Job(params double?[] stiOfRoom)
        {
            var rooms = new List<RoomPolygon>();
            var results = new List<ReceiverResult>();
            var sources = new List<ComputeSource>();
            for (int k = 0; k < stiOfRoom.Length; k++)
            {
                double x0 = k * 4;
                rooms.Add(new RoomPolygon
                {
                    Name = "Boundary – Room " + (k + 1),
                    Vertices = new List<Vec2> { new Vec2(x0, 0), new Vec2(x0 + 4, 0), new Vec2(x0 + 4, 4), new Vec2(x0, 4) }
                });
                for (int i = 0; i < 16; i++)
                {
                    double spl = i == 0 ? 72 : 70;
                    results.Add(new ReceiverResult
                    {
                        ReceiverIndex = results.Count, RoomIndex = k, Position = new Vec3(x0 + i % 4 + 0.5, i / 4 + 0.5, 1.2),
                        SplDb = spl, SplDbA = spl - 2, Sti = (stiOfRoom[k] ?? 0.2) + (i == 5 ? 0 : 0.05), SplDbByBand = Enumerable.Repeat(spl - 8, 7).ToArray()
                    });
                }
                if (stiOfRoom[k].HasValue)
                    sources.Add(new ComputeSource { Position = new Vec3(x0 + 2, 2, 3), FacingDirection = new Vec3(0, 0, -1), Profile = new SpeakerProfileMapping() });
            }
            return (new AcousticJobInput { Rooms = rooms, Sources = sources }, new AcousticJobOutput { Rooms = rooms, Results = results });
        }

        static RoomResultList Build(ReportCriteria criteria, params double?[] stiOfRoom)
        {
            var (input, output) = Job(stiOfRoom);
            return RoomResultList.Build(input, output, criteria)!;
        }

        [Fact]
        public void FailedRoomsComeFirst_RoomsWithoutSpeakersLast()
        {
            RoomResultList list = Build(new ReportCriteria(), 0.6, null, 0.42, 0.7);
            Assert.Equal(new[] { "Room 3", "Room 1", "Room 4", "Room 2" }, list.Rows.Select(r => r.Name));
            Assert.Equal(new[] { "Fail", "Pass", "Pass", "Not assessed" }, list.Rows.Select(r => r.OutcomeText));
            Assert.Equal("1 of 3 rooms does not meet the criteria, 1 not assessed", list.Headline);
            Assert.Equal("16 m² · 1 speaker", list.Rows[0].Facts);
            Assert.Equal("16 m² · no speakers", list.Rows[3].Facts);
            Assert.Empty(list.Rows[3].Values);
        }

        [Fact]
        public void OnlyTheFailedCriterionSaysWhatItNeeds()
        {
            RoomResultRow row = Build(new ReportCriteria(), 0.42).Rows.Single();
            Assert.Equal("STI 0.42, needs ≥ 0.50", row.Values[0].Text);
            Assert.True(row.Values[0].Failed);
            Assert.Equal("STI at every point: 0.42, target ≥ 0.50", row.Values[0].Tip);
            Assert.Equal("Variation 2.0 dB", row.Values[1].Text);
            Assert.Equal("Level 68.0 dBA", row.Values[2].Text);
            Assert.All(row.Values.Skip(1), v => Assert.False(v.Failed));
        }

        [Fact]
        public void FollowsTheCriteria()
        {
            var c = new ReportCriteria { StiMin = 0.4 };
            Assert.True(Build(c, 0.42).Rows[0].Passed);
            c.SplMinDbA = 68.5;
            Assert.True(Build(c, 0.42).Rows[0].Failed);

            // The worst 10 % left out: the one low point no longer counts, and both texts say so
            c = new ReportCriteria { PointCoverage = 0.9 };
            RoomResultList list = Build(c, 0.46);
            Assert.True(list.Rows[0].Passed);
            Assert.EndsWith("(P10)", list.Rows[0].Values[0].Text);
            Assert.Equal("STI ≥ 0.50, variation ≤ 6 dB, level ≥ 65 dBA, above noise ≥ 10 dB. The worst 10 % of the points are left out.", list.CriteriaLine);

            c = new ReportCriteria { CheckStiMin = false, CheckSplSpread = false, CheckSplMinA = false, CheckSignalToNoise = false };
            list = Build(c, 0.42);
            Assert.Equal("No criterion is switched on.", list.CriteriaLine);
            Assert.Equal("No room was assessed", list.Headline);
            Assert.Empty(list.Rows.Single().Values);
            Assert.Equal(RoomOutcome.NotAssessed, list.Rows[0].Outcome);
        }

        [Fact]
        public void Headline_CountsTheRooms()
        {
            var c = new ReportCriteria();
            Assert.Equal("The room meets the criteria", Build(c, 0.6).Headline);
            Assert.Equal("The room does not meet the criteria", Build(c, 0.3).Headline);
            Assert.Equal("All 2 rooms meet the criteria", Build(c, 0.6, 0.6).Headline);
            Assert.Equal("None of the 2 rooms meets the criteria", Build(c, 0.3, 0.3).Headline);
            Assert.Equal("2 of 3 rooms do not meet the criteria", Build(c, 0.3, 0.6, 0.3).Headline);
            Assert.Equal("No room was assessed", Build(c, new double?[] { null }).Headline);
        }

        [Fact]
        public void SameResultsAsTheReport()
        {
            var (input, output) = Job(0.6, null, 0.42, 0.7);
            var c = new ReportCriteria { StiMin = 0.55, SkipRoomsWithoutSpeakers = false };
            AreaAnalysis report = ReportBuilder.Analyse(new ReportRequest
            {
                Criteria = c,
                Areas = new List<ReportAreaData> { new ReportAreaData { AreaId = "1", Input = input, Output = output } }
            }).Single();
            Assert.Equal(
                report.Assessments.ToDictionary(a => PlanFigureBuilder.RoomDisplayName(a.Room.Name), a => a.Outcome),
                RoomResultList.Build(input, output, c)!.Rows.ToDictionary(r => r.Name, r => r.Outcome));
        }

        [Fact]
        public void NoListWithoutResultsOrInputs()
        {
            var (input, output) = Job(0.6);
            Assert.Null(RoomResultList.Build(null, output, new ReportCriteria()));
            Assert.Null(RoomResultList.Build(input, null, new ReportCriteria()));
            Assert.Null(RoomResultList.Build(input, new AcousticJobOutput(), new ReportCriteria()));
        }

        [Fact]
        public void ASuggestedRoomSaysWhatWasSuggested_UntilItsSpeakersChange()
        {
            var (input, output) = Job(0.6, 0.42);
            var suggested = new[]
            {
                new SuggestedRoom { AnchorX = 6, AnchorY = 2, SpeakerCount = 1, Layout = "1 speaker in the middle", Note = "Needs 3 dB more: 93 dB at 1 m." },
                new SuggestedRoom { AnchorX = 2, AnchorY = 2, SpeakerCount = 4, Layout = "2 × 2 speakers, 2.0 × 2.0 m apart" }
            };
            input.Sources[1].ElementId = -1001;
            RoomResultList list = RoomResultList.Build(input, output, new ReportCriteria(), suggested)!;
            Assert.Equal("1 speaker is suggested and is not in the Revit model.", list.SuggestionLine);
            RoomResultRow second = list.Rows.Single(r => r.Name == "Room 2"), first = list.Rows.Single(r => r.Name == "Room 1");
            Assert.Equal("Suggested: 1 speaker in the middle", second.Suggestion);
            Assert.Equal("Needs 3 dB more: 93 dB at 1 m.", second.SuggestionNote);
            Assert.Equal("", first.Suggestion);       // it has 1 speaker now, not the 4 suggested

            input.Sources[1].ElementId = 12;           // built: nothing in the area is a suggestion any more
            list = RoomResultList.Build(input, output, new ReportCriteria(), suggested)!;
            Assert.Equal("", list.SuggestionLine);
            Assert.All(list.Rows, r => Assert.Equal("", r.Suggestion));
        }
    }
}
