using System;
using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.Report;
using SoundCalcs.UI.ViewModels;
using SoundCalcs.Visualization;
using Xunit;

namespace SoundCalcs.Tests
{
    /// <summary>
    /// The picture of a result that the plan viewer, the Revit view and the report share: its colours and isolines
    /// (<see cref="ColourBands"/>) and what it shows between the calculated points (<see cref="PlanPicture"/>).
    /// </summary>
    public class PlanPictureTests
    {
        const VisualizationMode Spl = VisualizationMode.SPL, Sti = VisualizationMode.STI;

        // ---- colours

        [Fact]
        public void Sti_HasTheSameColoursInEveryArea_AndChangesAtTheCategoryLimits()
        {
            ColourBands a = ColourBands.Of(Sti, new[] { 0.2, 0.4 }), b = ColourBands.Of(Sti, new[] { 0.7, 0.8 });
            Assert.Equal(a.Limits, b.Limits);
            Assert.Equal(a.Colours, b.Colours);
            foreach (double limit in new[] { 0.30, 0.45, 0.60, 0.75 })
            {
                Assert.NotEqual(a.BandOf(limit - 0.001), a.BandOf(limit));
                Assert.True(a.IsStrong(limit));
            }
            Assert.False(a.IsStrong(0.50));
            Assert.Equal("0.45 – 0.50", a.Label(a.BandOf(0.46)));
        }

        [Theory]
        [InlineData(61.3, 82.9, 3)]
        [InlineData(70.2, 74.9, 1)]
        [InlineData(40.0, 95.0, 10)]
        public void Levels_ChangeColourAtRoundDecibels(double min, double max, double step)
        {
            ColourBands c = ColourBands.Of(Spl, Enumerable.Range(0, 101).Select(i => min + (max - min) * i / 100));
            Assert.Equal(step, c.Step);
            Assert.InRange(c.Colours.Length, 2, 9);
            Assert.Equal(c.Limits.Length + 1, c.Colours.Length);
            Assert.Equal(c.Colours.Length, c.Colours.Distinct().Count());
            Assert.All(c.Limits, l => Assert.Equal(0, Math.IEEERemainder(l, step), 9));
        }

        [Fact]
        public void Colours_GoFromRedToGreen()
        {
            ColourBands c = ColourBands.Of(Spl, Enumerable.Range(60, 20).Select(i => (double)i));
            Rgba low = c.Colours[0], high = c.Colours[c.Colours.Length - 1];
            Assert.True(low.R > low.G + 60 && high.G > high.R + 60, low + " " + high);
        }

        [Fact]
        public void Legend_HoldsTheColoursThatAreThere_HighestFirst()
        {
            ColourBands c = ColourBands.Of(Sti, new double[0]);
            var legend = c.Legend(new[] { 0.46, 0.61, 0.52 }, new ReportText(ReportLanguage.English).StiCategory);
            Assert.Equal(new[] { "0.60 – 0.65", "0.55 – 0.60", "0.50 – 0.55", "0.45 – 0.50" }, legend.Select(l => l.Label));
            Assert.Equal(new[] { "Good", "Fair", "Fair", "Fair" }, legend.Select(l => l.Note));
            Assert.Empty(c.Legend(new double[0]));
        }

        [Fact]
        public void RegionTypeNames_AreDifferentAndAllowedInRevit()
        {
            foreach (VisualizationMode mode in Enum.GetValues(typeof(VisualizationMode)))
            {
                ColourBands c = ColourBands.Of(mode, Enumerable.Range(0, 50).Select(i => mode == Sti ? i / 50.0 : 60 + i / 2.0));
                List<string> names = Enumerable.Range(0, c.Colours.Length).Select(i => c.RegionTypeName(mode, i)).ToList();
                Assert.Equal(names.Count, names.Distinct().Count());
                // The clean-up of old heatmaps knows them by the prefix
                Assert.All(names, n => Assert.True(n.StartsWith(mode == Sti ? "SC_STI_" : "SC_SPL_"), n));
                Assert.All(names, n => Assert.True(n.IndexOfAny("\\:{}[]|;<>?`~".ToCharArray()) < 0, n));
            }
            Assert.Equal("SC_STI_0.45-0.50 #5 of 11", ColourBands.Of(Sti, new double[0]).RegionTypeName(Sti, 4));
        }

        // ---- isolines

        [Fact]
        public void Isolines_AreWhereTheColoursChange()
        {
            ColourBands c = ColourBands.Of(Spl, Enumerable.Range(0, 101).Select(i => 60 + i / 5.0));
            List<double> lines = c.Isolines(60, 80);
            Assert.Equal(c.Limits.Where(l => l > 60 && l < 80), lines);
        }

        [Fact]
        public void Isolines_OfAnEvenRoomComeEveryDecibel()
        {
            ColourBands c = ColourBands.Of(Spl, Enumerable.Range(0, 101).Select(i => 40 + i * 0.6));       // colours every 10 dB
            Assert.Equal(10, c.Step);
            Assert.Equal(new[] { 72.0, 73, 74, 75 }, c.Isolines(71.4, 75.2));
            Assert.Empty(c.Isolines(71.2, 71.6));
            Assert.Empty(c.Isolines(71, 71));
        }

        // ---- between the points

        /// <summary>Two rooms, 6 x 4 m and 4 x 4 m, side by side, points every 0.5 m and 0.5 m from the walls.</summary>
        static (AcousticJobInput Input, AcousticJobOutput Output) Job(Func<double, double, double> spl, params ComputeWall[] walls)
        {
            RoomPolygon Room(string name, double x0, double x1) => new RoomPolygon { Name = name, Vertices = new List<Vec2> { new Vec2(x0, 0), new Vec2(x1, 0), new Vec2(x1, 4), new Vec2(x0, 4) } };
            var o = new AcousticJobOutput { Rooms = new List<RoomPolygon> { Room("Boundary – Room 1", 0, 6), Room("Boundary – Room 2", 6, 10) }, Results = new List<ReceiverResult>() };
            for (int r = 0; r < 2; r++)
                for (double x = r == 0 ? 0.5 : 6.5; x <= (r == 0 ? 5.51 : 9.51); x += 0.5)
                    for (double y = 0.5; y <= 3.51; y += 0.5)
                    {
                        double v = spl(x, y);
                        o.Results.Add(new ReceiverResult { ReceiverIndex = o.Results.Count, RoomIndex = r, Position = new Vec3(x, y, 1.2), SplDb = v, SplDbA = v - 2, Sti = 0.5, SplDbByBand = new double[7] });
                    }
            return (new AcousticJobInput { Rooms = o.Rooms, Walls = walls.ToList() }, o);
        }

        static PlanPicture Picture((AcousticJobInput Input, AcousticJobOutput Output) job, int? room = null, double? minSpl = null) =>
            PlanPicture.Of(job.Input, job.Output, Spl, room, minSpl);

        static Vec2 At(ReceiverResult r) => new Vec2(r.Position.X, r.Position.Y);

        static double Bumpy(double x, double y) => 70 + 9 * Math.Exp(-((x - 3) * (x - 3) + (y - 2) * (y - 2)) / 0.8) + 3 * Math.Sin(3 * x) * Math.Cos(4 * y);

        [Fact]
        public void EveryPointHasTheColourOfItsValue()
        {
            var job = Job(Bumpy);
            PlanPicture p = Picture(job);
            Assert.Equal(new[] { "Room 1", "Room 2" }, p.Surfaces.Select(s => s.Name));
            foreach (ReceiverResult r in job.Output.Results)
            {
                PlanSurface s = p.Surfaces[r.RoomIndex];
                Assert.Equal(r.SplDb, s.ValueAt(At(r)), 6);
                if (p.Colours.Limits.All(l => Math.Abs(l - r.SplDb) > 0.1))
                    Assert.Equal(p.Colours.ColourOf(r.SplDb).ToString(), s.ColourAt(At(r)).ToString());
            }
        }

        [Fact]
        public void BetweenThePointsNothingIsLouderOrQuieterThanThem()
        {
            // Single loud and quiet points: a careless curve would swing past its neighbours
            var job = Job((x, y) => 70 + (((int)Math.Round(x * 2) * 7 + (int)Math.Round(y * 2) * 5) % 11 == 0 ? 12 : 0));
            PlanSurface s = Picture(job, 0).Surfaces.Single();
            var value = job.Output.Results.Where(r => r.RoomIndex == 0).ToDictionary(r => (Math.Round(r.Position.X * 2), Math.Round(r.Position.Y * 2)), r => r.SplDb);
            for (double x = 0.5; x < 5.4; x += 0.07)
                for (double y = 0.5; y < 3.4; y += 0.07)
                {
                    double c = Math.Floor(x * 2), r = Math.Floor(y * 2);
                    var around = new[] { value[(c, r)], value[(c + 1, r)], value[(c, r + 1)], value[(c + 1, r + 1)] };
                    Assert.InRange(s.ValueAt(new Vec2(x, y)), around.Min() - 1e-6, around.Max() + 1e-6);
                }
        }

        [Fact]
        public void Isolines_LieAtTheirValueAndReachTheWalls()
        {
            PlanPicture p = Picture(Job((x, y) => 60 + 2 * x));
            Assert.Equal(new[] { 63.0, 66, 69 }, p.Surfaces[0].Lines.Select(l => l.Level));
            foreach (PlanSurface s in p.Surfaces)
                foreach (FigureIsoline l in s.Lines)
                {
                    List<Vec2> line = Assert.Single(l.Lines);
                    Assert.All(line, v => Assert.Equal((l.Level - 60) / 2, v.X, 2));
                    Assert.Equal(0, line.Min(v => v.Y), 2);
                    Assert.Equal(4, line.Max(v => v.Y), 2);
                }
        }

        [Fact]
        public void AtAWallTheValuesJumpInsteadOfBlending()
        {
            // A screen in the middle of room 1 from y = 0 to 3, 80 dB on its left and 60 dB on its right
            var wall = new ComputeWall { Start = new Vec2(2.75, 0), End = new Vec2(2.75, 3), StcRating = 45 };
            Func<double, double, double> spl = (x, y) => x < 2.75 ? 80 : 60;
            PlanSurface with = Picture(Job(spl, wall), 0).Surfaces.Single(), without = Picture(Job(spl), 0).Surfaces.Single();
            Vec2 left = new Vec2(2.65, 1.2), right = new Vec2(2.85, 1.2);
            Assert.InRange(with.ValueAt(left), 79, 80);
            Assert.InRange(with.ValueAt(right), 60, 61);
            Assert.InRange(without.ValueAt(left), 65, 76);
            // No isoline runs along the wall
            Assert.All(with.Lines.SelectMany(l => l.Lines).SelectMany(l => l), v => Assert.False(Math.Abs(v.X - 2.75) < 0.05 && v.Y < 2.3, $"{v.X}, {v.Y}"));
        }

        [Theory]
        [InlineData(2.5, 3.0)]     // the points on the wall are on its loud side
        [InlineData(2.0, 2.5)]     // and on its quiet side
        public void AtAWallThroughThePointsTheValuesJumpOnTheRightSide(double lastLoud, double firstQuiet)
        {
            var wall = new ComputeWall { Start = new Vec2(2.5, 0), End = new Vec2(2.5, 4), StcRating = 45 };
            PlanSurface s = Picture(Job((x, y) => x < lastLoud + 0.1 ? 80 : 60, wall), 0).Surfaces.Single();
            Assert.InRange(s.ValueAt(new Vec2(2.4, 2)), 79, 80);
            Assert.InRange(s.ValueAt(new Vec2(2.6, 2)), 60, 61);
            Assert.Equal(60, s.ValueAt(new Vec2(firstQuiet, 2)), 6);
            Assert.Empty(s.Lines);
        }

        [Fact]
        public void NothingIsDrawnWhereNothingWasCalculated()
        {
            var job = Job((x, y) => 60 + x);
            job.Output.Results.RemoveAll(r => r.RoomIndex == 0 && r.Position.X > 2.6);
            PlanSurface s = Picture(job, 0).Surfaces.Single();
            Assert.True(s.Contains(new Vec2(2.9, 2)));
            Assert.False(s.Contains(new Vec2(4.5, 2)));
            Assert.All(s.Lines.SelectMany(l => l.Lines).SelectMany(l => l), v => Assert.True(v.X < 3.8));
        }

        [Fact]
        public void PointsBelowTheThresholdStayEmpty_WithTheColoursOfTheWholeArea()
        {
            var job = Job((x, y) => 60 + 2 * x);
            PlanPicture p = Picture(job, null, 65), all = Picture(job);
            Assert.False(p.Surfaces[0].Contains(new Vec2(1, 2)));
            Assert.True(p.Surfaces[0].Contains(new Vec2(4, 2)));
            Assert.Equal(all.Colours.Limits, p.Colours.Limits);
            // The threshold is a level: it hides nothing of the intelligibility
            Assert.True(PlanPicture.Of(job.Input, job.Output, Sti, null, 65).Surfaces[0].Contains(new Vec2(1, 2)));
        }

        [Fact]
        public void EmptyResultGivesAnEmptyPicture()
        {
            Assert.Empty(PlanPicture.Of(null, null, Spl).Surfaces);
            Assert.Empty(PlanPicture.Of(new AcousticJobInput(), new AcousticJobOutput(), Sti).Legend);
        }

        [Fact]
        public void LineLabels_StayOnTheLineAndReadFromLeftToRight()
        {
            var line = new List<Vec2> { new Vec2(10, 0), new Vec2(0, 5) };                    // runs to the left
            List<LineLabel> labels = LineLabels.Along(line, 1, 0.4, 4, (at, half) => true);
            Assert.InRange(labels.Count, 2, 4);
            Assert.All(labels, l => Assert.InRange(l.Angle, -Math.PI / 2, Math.PI / 2));
            Assert.All(labels, l => Assert.True(HeatmapMath.DistanceToSegment(l.At.X, l.At.Y, 10, 0, 0, 5) < 0.4));
            Assert.Empty(LineLabels.Along(line, 1, 0.4, 4, (at, half) => false));
            Assert.Empty(LineLabels.Along(line, 20, 0.4, 4, (at, half) => true));
        }

        // ---- criteria

        [Fact]
        public void Criteria_ShowWhichRoomFailsAndWhere()
        {
            var job = Job((x, y) => 75);
            foreach (ReceiverResult r in job.Output.Results) r.Sti = r.RoomIndex == 0 ? 0.6 : r.Position.X > 8.2 ? 0.3 : 0.6;
            var criteria = new ReportCriteria { SkipRoomsWithoutSpeakers = false };
            List<RoomAssessment> rooms = CriteriaEvaluator.AssessRooms(job.Input, job.Output, criteria, new ReportText(ReportLanguage.English));
            PlanPicture p = PlanPicture.OfCriteria(job.Input, job.Output, rooms, criteria);

            Assert.True(p.IsCriteria);
            Assert.Equal(new RoomOutcome?[] { RoomOutcome.Pass, RoomOutcome.Fail }, p.Surfaces.Select(s => s.Outcome));
            Assert.Equal(PlanPicture.PassColour, p.Surfaces[0].ColourAt(new Vec2(3, 2)));
            Assert.Equal(PlanPicture.FailColour, p.Surfaces[1].ColourAt(new Vec2(7, 2)));
            Assert.Equal(PlanPicture.MissColour, p.Surfaces[1].ColourAt(new Vec2(9, 2)));
            Assert.Contains(p.Surfaces[1].Notes, n => n.StartsWith("STI"));
            Assert.All(p.Surfaces, s => Assert.Empty(s.Lines));
            Assert.Equal(3, p.Legend.Count);
        }

        [Fact]
        public void StrokeFont_WritesNamesInCapitals()
        {
            Assert.Equal(StrokeFont.Strokes("RUUM 1").Count, StrokeFont.Strokes("Ruum 1").Count);
            Assert.True(StrokeFont.Strokes("Õ").Count > StrokeFont.Strokes("O").Count);
        }
    }
}
