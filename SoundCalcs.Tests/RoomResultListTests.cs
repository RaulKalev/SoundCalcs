using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Compute;
using SoundCalcs.Domain;
using SoundCalcs.Report;
using Xunit;

namespace SoundCalcs.Tests
{
    /// <summary>The Results page's list of rooms against the project's criteria.</summary>
    public class RoomResultListTests
    {
        [Theory]
        [InlineData("Boundary – Room 1 (enclosed)", "Room 1")]
        [InlineData("Boundary – Open area (partial 72 %)", "Open area")]
        [InlineData("Boundary – Aula (partial 72%)", "Aula")]
        [InlineData("Boundary (open)", "Whole area")]
        [InlineData("Boundary", "Whole area")]
        [InlineData("Boundary – Office (old wing)", "Office (old wing)")]
        [InlineData("Picked room", "Picked room")]
        [InlineData("", "")]
        public void RoomNames_AreShownWithoutWhatTheProgramAddsToThem(string name, string shown) =>
            Assert.Equal(shown, PlanFigureBuilder.RoomDisplayName(name));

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
        public void FailedRoomsComeFirst_RoomsWithoutSpeakersApart()
        {
            RoomResultList list = Build(new ReportCriteria(), 0.6, null, 0.42, 0.7);
            Assert.Equal(new[] { "Room 3", "Room 1", "Room 4" }, list.Rows.Select(r => r.Name));
            Assert.Equal(new[] { true, false, false }, list.Rows.Select(r => r.Failed));
            Assert.Equal("1 of 3 rooms needs work", list.Headline);
            Assert.True(list.Failed);
            Assert.Equal("16 m² · 1 speaker", list.Rows[0].Facts);

            RoomResultRow silent = Assert.Single(list.NotJudged);
            Assert.Equal("Room 2", silent.Name);
            Assert.Equal("16 m² · no speakers", silent.Facts);
            Assert.Null(silent.Tip);
            Assert.Equal("1 room without speakers", list.NotJudgedText);
        }

        [Fact]
        public void ARoomSaysWhatIsWrong_ThenWhatIsFine()
        {
            RoomResultRow row = Build(new ReportCriteria(), 0.42).Rows.Single();
            Assert.Equal("Speech is not clear enough: STI 0.42, 0.50 needed.", Assert.Single(row.Problems));
            Assert.Equal("even within 2.0 dB · 68.0 dBA · 26.2 dB above noise", row.Values);
            Assert.StartsWith("STI at every point: 0.42, target ≥ 0.50\n", row.Tip);

            row = Build(new ReportCriteria { CheckStiMean = true, StiMeanMin = 0.7, SplSpreadMaxDb = 1.5, SplMinDbA = 70, SignalToNoiseMinDb = 30 }, 0.6).Rows.Single();
            Assert.Equal("STI 0.60", row.Values);
            Assert.Equal(new[]
            {
                "Speech is not clear enough on average: STI 0.65, 0.70 needed.",
                "Too uneven: 2.0 dB between the loudest and the quietest spot, 1.5 dB allowed.",
                "Too quiet: 68.0 dBA, 70 dBA needed.",
                "Too close to the background noise: 26.2 dB above it, 30 dB needed."
            }, row.Problems);
        }

        // "STI 0.50, 0.50 needed" would read as if it were met
        [Fact]
        public void AValueJustBelowItsLimitIsNotRoundedUpToIt()
        {
            Assert.Equal("Speech is not clear enough: STI 0.498, 0.50 needed.", Build(new ReportCriteria(), 0.498).Rows[0].Problems[0]);
            Assert.Equal("Speech is not clear enough: STI 0.49996, 0.50 needed.", Build(new ReportCriteria(), 0.49996).Rows[0].Problems[0]);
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
            Assert.Contains("(P10)", list.Rows[0].Tip);
            Assert.Equal("Speech clarity (STI) from 0.50, even within 6 dB, level from 65 dBA, 10 dB above noise. The worst 10 % of the points are left out.", list.CriteriaLine);

            c = new ReportCriteria { CheckStiMin = false, CheckSplSpread = false, CheckSplMinA = false, CheckSignalToNoise = false };
            list = Build(c, 0.42);
            Assert.Equal("No requirement is switched on.", list.CriteriaLine);
            Assert.Equal("No room was judged", list.Headline);
            Assert.False(list.Passed || list.Failed);
            Assert.Empty(list.Rows);
            Assert.Equal("1 room not assessed", list.NotJudgedText);      // it has a speaker
        }

        [Fact]
        public void Headline_CountsTheRooms()
        {
            var c = new ReportCriteria();
            Assert.Equal("The room is fine", Build(c, 0.6).Headline);
            Assert.Equal("The room needs work", Build(c, 0.3).Headline);
            Assert.Equal("All 2 rooms are fine", Build(c, 0.6, 0.6).Headline);
            Assert.True(Build(c, 0.6, 0.6).Passed);
            Assert.Equal("All 2 rooms need work", Build(c, 0.3, 0.3).Headline);
            Assert.Equal("2 of 3 rooms need work", Build(c, 0.3, 0.6, 0.3).Headline);
            Assert.Equal("No room was judged", Build(c, new double?[] { null }).Headline);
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
                RoomResultList.Build(input, output, c) is { } list ? list.Rows.Concat(list.NotJudged).ToDictionary(r => r.Name, r => r.Outcome) : null);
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
        public void ARoomThatEchoesTooLong_SaysSo_AndWhereThatIsSet()
        {
            double[] Rt(double s) => Enumerable.Repeat(s, OctaveBands.Count).ToArray();
            // Longer reverberation, less clear speech: a dry room is fine by itself, a bare one cannot be
            Assert.InRange(STICalculator.OfReverberation(Rt(0.4)), 0.65, 0.85);
            Assert.InRange(STICalculator.OfReverberation(Rt(3)), 0.3, 0.45);

            var (input, output) = Job(0.42, 0.42, 0.6);
            for (int k = 0; k < 3; k++) input.Rooms[k].RT60ByBand = Rt(k == 1 ? 0.4 : 3.1);
            RoomResultList list = RoomResultList.Build(input, output, new ReportCriteria())!;
            Assert.Equal("The room echoes for 3.1 s: softer surfaces help, more speakers do not.", list.Rows.Single(r => r.Name == "Room 1").Advice);
            Assert.Equal("", list.Rows.Single(r => r.Name == "Room 2").Advice);      // something else is wrong there
            Assert.Equal("", list.Rows.Single(r => r.Name == "Room 3").Advice);      // good enough as it is
            Assert.Equal("1 room echoes too long for clear speech. That comes from what the floor and the ceiling are made of: check it on the Room page.", list.EchoLine);

            // Typed values, the same for every room
            foreach (RoomPolygon r in input.Rooms) r.RT60ByBand = null;
            input.Environment = new EnvironmentSettings { RT60ByBand = Rt(3) };
            list = RoomResultList.Build(input, output, new ReportCriteria())!;
            Assert.Equal("2 rooms echo too long for clear speech. Check the reverberation time on the Room page.", list.EchoLine);
            Assert.Equal("", Build(new ReportCriteria(), 0.6).EchoLine);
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

            // A room without speakers that the suggestion says something about stays in sight
            var (input3, output3) = Job(0.6, null);
            input3.Sources[0].ElementId = -1002;
            list = RoomResultList.Build(input3, output3, new ReportCriteria(), new[] { new SuggestedRoom { AnchorX = 6, AnchorY = 2, SpeakerCount = 0, Note = "Too small." } })!;
            Assert.Equal("No layout found", list.Rows.Single(r => r.Name == "Room 2").Suggestion);
            Assert.Empty(list.NotJudged);
            Assert.Equal("", list.NotJudgedText);

            input.Sources[1].ElementId = 12;           // built: nothing in the area is a suggestion any more
            list = RoomResultList.Build(input, output, new ReportCriteria(), suggested)!;
            Assert.Equal("", list.SuggestionLine);
            Assert.All(list.Rows, r => Assert.Equal("", r.Suggestion));
        }
    }
}
