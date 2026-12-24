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
    /// <summary>One area's results against another's: reading points, judging rooms, what was changed, the difference map.</summary>
    public class AreaComparisonTests
    {
        /// <summary>The numbers of one room: the lowest STI and the level; the rest of the points are 0.05 STI and 0 dB above.</summary>
        class R
        {
            public double Sti = 0.55, Level = 70, Spread = 2;
            public int Speakers = 1;
        }

        /// <summary>Rooms of 4 × 4 m side by side with their own outlines, a grid of <paramref name="step"/> m and one speaker per room.</summary>
        static (AcousticJobInput In, AcousticJobOutput Out) Job(double step, params R[] rooms)
        {
            var polygons = new List<RoomPolygon>();
            var results = new List<ReceiverResult>();
            var sources = new List<ComputeSource>();
            for (int k = 0; k < rooms.Length; k++)
            {
                double x0 = k * 4;
                polygons.Add(new RoomPolygon
                {
                    Name = "Boundary – Room " + (k + 1),
                    Vertices = new List<Vec2> { new Vec2(x0, 0), new Vec2(x0 + 4, 0), new Vec2(x0 + 4, 4), new Vec2(x0, 4) }
                });
                bool first = true;
                for (double x = x0 + 0.5; x < x0 + 4; x += step)
                    for (double y = 0.5; y < 4; y += step)
                    {
                        double spl = rooms[k].Level + (first ? 0 : rooms[k].Spread);
                        results.Add(new ReceiverResult
                        {
                            ReceiverIndex = results.Count, RoomIndex = k, Position = new Vec3(x, y, 1.2),
                            SplDb = spl + 2, SplDbA = spl, C80Db = 5, D50 = 0.6, Sti = rooms[k].Sti + (first ? 0 : 0.05),
                            SplDbByBand = Enumerable.Repeat(spl - 8, 7).ToArray()
                        });
                        first = false;
                    }
                for (int s = 0; s < rooms[k].Speakers; s++)
                    sources.Add(new ComputeSource
                    {
                        ElementId = 100 * (k + 1) + s, Position = new Vec3(x0 + 1 + s, 2, 3), FacingDirection = new Vec3(0, 0, -1),
                        Profile = new SpeakerProfileMapping()
                    });
            }
            return (new AcousticJobInput { Rooms = polygons, Sources = sources, Settings = new AnalysisSettings { GridSpacingM = step } },
                new AcousticJobOutput { Rooms = polygons, Results = results });
        }

        static AreaComparison Compare((AcousticJobInput In, AcousticJobOutput Out) now, (AcousticJobInput In, AcousticJobOutput Out) before,
            ReportCriteria? criteria = null) =>
            AreaComparison.Build("Floor 1 (2)", now.In, now.Out, "Floor 1", before.In, before.Out, criteria ?? new ReportCriteria());

        // ── Reading the other calculation ───────────────────────────────────

        [Fact]
        public void SameGrid_ReadsTheVeryPoint()
        {
            var a = Job(1, new R(), new R { Sti = 0.4 });
            AreaComparison c = Compare(a, a);
            Assert.Equal(a.Out.Results.Count, c.CommonPoints);
            foreach (VisualizationMode m in new[] { VisualizationMode.SPL, VisualizationMode.SPL_A, VisualizationMode.STI, VisualizationMode.C80, VisualizationMode.SPL_1k })
                Assert.All(c.Differences(m), d => Assert.Equal(0, d));
            Assert.Empty(c.Notes);
            Assert.Equal("The speakers are the same in both", c.Changes.SpeakerText);
            Assert.Equal("No real change in the 2 rooms", c.Headline);
            Assert.Equal("Less than 1 dB at every point", c.DifferenceSummary(VisualizationMode.SPL).Shares);
        }

        [Fact]
        public void AnotherGrid_IsInterpolatedWithinItsRoom()
        {
            // A level that rises evenly with x and y, 20 dB lower behind the wall at x = 4
            double Level(double x, double y) => 60 + 2 * x + y - (x > 4 ? 20 : 0);
            (AcousticJobInput, AcousticJobOutput) Slope(double step)
            {
                var j = Job(step, new R(), new R());
                foreach (ReceiverResult r in j.Out.Results)
                {
                    r.SplDb = Level(r.Position.X, r.Position.Y);
                    r.SplDbByBand = Enumerable.Repeat(r.SplDb - 8, 7).ToArray();
                }
                return j;
            }
            AreaComparison c = Compare(Slope(0.3), Slope(1));
            Assert.Contains(c.Notes, n => n.Contains("between its points"));
            double[] d = c.Differences(VisualizationMode.SPL), band = c.Differences(VisualizationMode.SPL_500);
            Assert.True(c.CommonPoints > 200);
            for (int i = 0; i < d.Length; i++)
            {
                Vec3 p = c.Output.Results[i].Position;
                bool inside = p.X % 4 >= 0.5 && p.X % 4 <= 3.5 && p.Y >= 0.5 && p.Y <= 3.5;
                if (inside) Assert.Equal(0, d[i], 6);
                // Past the outer points only the nearest ones are left, but never the ones behind the wall
                else if (!double.IsNaN(d[i])) Assert.InRange(d[i], -3, 3);
                if (!double.IsNaN(d[i])) Assert.Equal(d[i], band[i], 6);
            }
        }

        [Fact]
        public void PointsTheOtherLacks_AreLeftOut()
        {
            var now = Job(1, new R(), new R());
            var before = Job(1, new R());
            AreaComparison c = Compare(now, before);
            Assert.Equal(16, c.CommonPoints);
            Assert.Equal(16, c.Differences(VisualizationMode.STI).Count(double.IsNaN));
            Assert.Contains("16 of 32 points are also in “Floor 1”. The rest is left out.", c.Notes);
            Assert.Equal("not in “Floor 1”", c.Rows.Last().Facts);
            Assert.Equal(ChangeKind.NotAssessed, c.Rows.Last().Change);

            // Another floor: nothing in common
            foreach (ReceiverResult r in before.Out.Results) r.Position = new Vec3(r.Position.X, r.Position.Y, 5.2);
            c = Compare(now, before);
            Assert.False(c.HasCommonPoints);
            Assert.StartsWith("The two areas have no point in common", c.Notes.Single());
            Assert.Equal("Nothing to compare for this quantity", c.DifferenceSummary(VisualizationMode.SPL).Average);
            Assert.All(c.Rows, r => Assert.Equal(ChangeKind.NotAssessed, r.Change));
        }

        [Fact]
        public void OldFilesWithoutBands_CompareWhatTheyHave()
        {
            var now = Job(1, new R());
            var before = Job(1, new R { Level = 65 });
            foreach (ReceiverResult r in before.Out.Results) r.SplDbByBand = null!;
            AreaComparison c = Compare(now, before);
            Assert.All(c.Differences(VisualizationMode.SPL_1k), d => Assert.True(double.IsNaN(d)));
            Assert.All(c.Differences(VisualizationMode.SPL), d => Assert.Equal(5, d, 9));
        }

        [Fact]
        public void NoResultsOrInputs_NoComparison()
        {
            var a = Job(1, new R());
            Assert.Null(AreaComparison.Build("a", a.In, a.Out, "x", null, a.Out, new ReportCriteria()));
            Assert.Null(AreaComparison.Build("a", a.In, a.Out, "x", a.In, new AcousticJobOutput(), new ReportCriteria()));
            Assert.Null(AreaComparison.Build("a", a.In, null, "x", a.In, a.Out, new ReportCriteria()));
        }

        // ── Rooms ───────────────────────────────────────────────────────────

        [Fact]
        public void Rooms_WorseFirst_WithWhatChanged()
        {
            AreaComparison c = Compare(
                now: Job(1, new R { Sti = 0.55 }, new R { Sti = 0.52 }, new R { Sti = 0.44, Spread = 9 }, new R { Speakers = 0 }, new R { Sti = 0.44 }),
                before: Job(1, new R { Sti = 0.42 }, new R { Sti = 0.53 }, new R { Sti = 0.48, Spread = 12 }, new R { Speakers = 0 }, new R { Sti = 0.55 }));
            Assert.Equal(new[] { "Room 5", "Room 3", "Room 1", "Room 2", "Room 4" }, c.Rows.Select(r => r.Name));
            Assert.Equal(new[] { ChangeKind.Worse, ChangeKind.Mixed, ChangeKind.Better, ChangeKind.Same, ChangeKind.NotAssessed }, c.Rows.Select(r => r.Change));
            Assert.Equal("Better in 1 room, worse in 1, mixed in 1, no real change in 1", c.Headline);
            Assert.Equal("2 of 4 rooms meet the requirements, 2 in “Floor 1”", c.PassLine);
            Assert.Equal(new[] { "Room 5", "Room 3", "Room 1" }, c.ChangedRows.Select(r => r.Name));
            Assert.Equal("No real change: Room 2. Without speakers: Room 4.", c.UnchangedLine);

            Assert.Equal("16 m² · 1 speaker · Fail → Pass", c.Rows[2].Facts);
            Assert.Equal("STI 0.42 → 0.55", c.Rows[2].Values[0].Text);
            Assert.Equal("better", c.Rows[2].Values[0].ChangeText);
            Assert.Equal("STI at every point: 0.42 → 0.55, target ≥ 0.50", c.Rows[2].Values[0].Tip);

            Assert.Equal("16 m² · 1 speaker · Fail in both", c.Rows[1].Facts);
            Assert.Equal("STI 0.48 → 0.44, needs ≥ 0.50", c.Rows[1].Values[0].Text);
            Assert.Equal("worse", c.Rows[1].Values[0].ChangeText);
            Assert.Equal("Variation 12.0 → 9.0 dB, needs ≤ 6 dB", c.Rows[1].Values[1].Text);
            Assert.Equal("better", c.Rows[1].Values[1].ChangeText);

            // 0.01 STI is no real change
            Assert.Equal("STI 0.53 → 0.52", c.Rows[3].Values[0].Text);
            Assert.Equal("Level 70.0 dBA in both", c.Rows[3].Values[2].Text);
            Assert.All(c.Rows[3].Values, v => Assert.Equal("", v.ChangeText));
            Assert.Equal("16 m² · no speakers", c.Rows[4].Facts);
            Assert.Empty(c.Rows[4].Values);
        }

        [Fact]
        public void ALevelThatIsHighEnough_IsNotWorseForBeingLower()
        {
            AreaComparison c = Compare(Job(1, new R { Level = 72 }), Job(1, new R { Level = 80 }));
            Assert.Equal("Level 80.0 → 72.0 dBA", c.Rows[0].Values[2].Text);
            Assert.Equal(ChangeKind.Same, c.Rows[0].Change);
            Assert.Equal("No real change in the room", c.Headline);
            Assert.Equal("It meets the requirements in both layouts", c.PassLine);

            // Below the target it is, and getting closer to it is better even while it still fails
            Assert.Equal(ChangeKind.Worse, Compare(Job(1, new R { Level = 63 }), Job(1, new R { Level = 66 })).Rows[0].Change);
            Assert.Equal(ChangeKind.Better, Compare(Job(1, new R { Level = 60 }), Job(1, new R { Level = 55 })).Rows[0].Change);
        }

        [Fact]
        public void RoomThatLostItsSpeakers_IsStillJudged()
        {
            var now = Job(1, new R { Sti = 0.2, Level = 40, Speakers = 0 });
            AreaComparison c = Compare(now, Job(1, new R { Speakers = 2 }));
            Assert.Equal(ChangeKind.Worse, c.Rows[0].Change);
            Assert.Equal("16 m² · 2 → 0 speakers · Pass → Fail", c.Rows[0].Facts);
            Assert.Equal("It no longer meets the requirements, it does in “Floor 1”", c.PassLine);
            Assert.Equal("2 speakers removed", c.Changes.SpeakerText);
        }

        [Fact]
        public void EachLayoutIsJudgedWithItsOwnNoise()
        {
            var now = Job(1, new R());
            var before = Job(1, new R());
            before.Out.Rooms[0].BackgroundNoiseByBand = Enumerable.Repeat(70.0, 7).ToArray();
            AreaComparison c = Compare(now, before);
            Assert.Equal("better", c.Rows[0].Values.Single(v => v.Text.StartsWith("Above noise")).ChangeText);
            Assert.Contains("Not only the speakers differ: background noise.", c.Notes);
        }

        [Fact]
        public void NoCriteria_NothingAssessed()
        {
            var none = new ReportCriteria { CheckStiMin = false, CheckSplSpread = false, CheckSplMinA = false, CheckSignalToNoise = false };
            AreaComparison c = Compare(Job(1, new R()), Job(1, new R()), none);
            Assert.Equal("No room was assessed", c.Headline);
            Assert.Equal("", c.PassLine);
        }

        // ── What was changed ────────────────────────────────────────────────

        static ComputeSource Speaker(int id, double x, double y, Vec3? facing = null, double level = 90) => new ComputeSource
        {
            ElementId = id, Position = new Vec3(x, y, 3), FacingDirection = facing ?? new Vec3(0, 0, -1),
            Profile = new SpeakerProfileMapping { OnAxisSplDb = level }
        };

        static JobDifference Changes(List<ComputeSource> before, List<ComputeSource> now) =>
            JobDifference.Between(new AcousticJobInput { Sources = before }, new AcousticJobInput { Sources = now });

        [Fact]
        public void SpeakerChanges_ByElementThenByPlace()
        {
            JobDifference d = Changes(
                new List<ComputeSource> { Speaker(1, 0, 0), Speaker(2, 5, 0), Speaker(3, 10, 0), Speaker(4, 15, 0), Speaker(5, 20, 0) },
                new List<ComputeSource>
                {
                    Speaker(1, 0, 0), Speaker(2, 6, 0), Speaker(4, 15, 0, new Vec3(1, 0, 0)), Speaker(5, 20, 0, level: 96), Speaker(9, 30, 0)
                });
            Assert.Equal("1 speaker moved, 1 added, 1 removed, 1 turned, 1 with another level, coverage or response", d.SpeakerText);
            Assert.Equal(5, d.Moved.Single().From.X);
            Assert.Equal(6, d.Moved.Single().To.X);
            Assert.Equal(30, d.Added.Single().X);
            Assert.Equal(10, d.Removed.Single().X);

            // Placed again in the same place: another element, but the same layout
            d = Changes(new List<ComputeSource> { Speaker(1, 0, 0) }, new List<ComputeSource> { Speaker(7, 0.001, 0) });
            Assert.False(d.SpeakersDiffer);

            // Elements unknown: only the place counts
            d = Changes(new List<ComputeSource> { Speaker(0, 0, 0), Speaker(0, 5, 0) }, new List<ComputeSource> { Speaker(0, 5, 0), Speaker(0, 9, 0) });
            Assert.Equal("1 speaker added, 1 removed", d.SpeakerText);
        }

        [Fact]
        public void OtherInputs_AreNamed()
        {
            ComputeWall Wall(double y, int stc) => new ComputeWall { Start = new Vec2(0, y), End = new Vec2(5, y), StcRating = stc };
            var a = new AcousticJobInput { Walls = { Wall(0, 45), Wall(3, 45) }, Settings = new AnalysisSettings() };
            var b = new AcousticJobInput { Walls = { Wall(3, 45), Wall(0, 45) }, Settings = new AnalysisSettings() };
            Assert.Empty(JobDifference.Between(a, b).OtherInputs);   // their order means nothing

            b.Walls[0].StcRating = 30;
            b.Environment.BackgroundNoiseByBand[2] += 5;
            b.Environment.CeilingSurface = WallAbsorptionPreset.AcousticPanel;
            b.Settings.ReceiverHeightM = 1.6;
            Assert.Equal(new[] { "walls", "background noise", "floor and ceiling finishes", "listening height" }, JobDifference.Between(a, b).OtherInputs);
        }

        [Fact]
        public void DraftAgainstFull_IsNoted()
        {
            var before = Job(1, new R());
            before.Out.Quality = CalculationQuality.Draft;
            Assert.Contains(Compare(Job(1, new R()), before).Notes, n => n.StartsWith("“Floor 1” is only a quick preview and this area is calculated in full."));
        }

        // ── The difference map ──────────────────────────────────────────────

        [Fact]
        public void DifferenceSummary_CountsNoticeableChanges()
        {
            var now = Job(1, new R { Level = 73 }, new R { Level = 70.4 });
            AreaComparison c = Compare(now, Job(1, new R(), new R()));
            Assert.Equal("+1.7 dB on average, from +0.4 dB to +3.0 dB", c.DifferenceSummary(VisualizationMode.SPL_A).Average);
            Assert.Equal("At least 1 dB higher at 50 % of the points, lower at 0 %", c.DifferenceSummary(VisualizationMode.SPL_A).Shares);
            Assert.Equal("Less than 0.03 at every point", c.DifferenceSummary(VisualizationMode.STI).Shares);
            Assert.Equal("0.00 on average, from 0.00 to 0.00", c.DifferenceSummary(VisualizationMode.STI).Average);
        }

        [Theory]
        [InlineData(0.4, VisualizationMode.SPL, 1.0)]     // nothing noticeable: pale at the finest step, not blown up
        [InlineData(4.0, VisualizationMode.SPL, 1.0)]
        [InlineData(4.1, VisualizationMode.SPL, 1.5)]
        [InlineData(7.0, VisualizationMode.SPL, 2.0)]
        [InlineData(11.0, VisualizationMode.SPL_A, 3.0)]
        [InlineData(500.0, VisualizationMode.C80, 10.0)]
        [InlineData(0.01, VisualizationMode.STI, 0.03)]
        [InlineData(0.18, VisualizationMode.STI, 0.05)]
        public void DifferenceStep_FitsTheChange(double size, VisualizationMode mode, double step)
        {
            Assert.Equal(step, HeatmapMath.DifferenceStep(new[] { size, -size, 0, double.NaN }, mode));
        }

        [Fact]
        public void DifferenceStep_IgnoresAFewExtremePoints()
        {
            double[] d = Enumerable.Repeat(1.0, 99).Concat(new[] { -25.0 }).ToArray();
            Assert.Equal(1.0, HeatmapMath.DifferenceStep(d, VisualizationMode.SPL));
            Assert.Equal(1.0, HeatmapMath.DifferenceStep(new double[0], VisualizationMode.SPL));
        }

        [Fact]
        public void DifferenceColours_GreyBelowOneStep_StrongerWithEveryStep()
        {
            ColourBands c = ColourBands.OfDifference(VisualizationMode.SPL, new[] { -7.0, 7.0 });
            Assert.Equal(2, c.Step);
            Assert.Equal(new[] { -8.0, -6, -4, -2, 2, 4, 6, 8 }, c.Limits);
            Rgba none = c.ColourOf(0), lower = c.ColourOf(-50), higher = c.ColourOf(8);
            Assert.Equal(none.ToString(), c.ColourOf(1.9).ToString());
            Assert.Equal(none.ToString(), c.ColourOf(-1.9).ToString());
            Assert.True(lower.R > lower.B + 100 && higher.B > higher.R + 100, lower + " " + higher);
            for (int i = 0; i < 4; i++)
            {
                // Paler towards the middle, and as pale on both sides
                Assert.True(c.Colours[4 + i].R > c.Colours[5 + i].R && c.Colours[4 - i].B > c.Colours[3 - i].B);
            }
        }

        [Fact]
        public void DifferenceLegend_IsSymmetricAndSigned()
        {
            ColourBands c = ColourBands.OfDifference(VisualizationMode.SPL_A, new[] { -7.0, 7.0 });
            Assert.Equal(new[] { "≥ +8 dB", "+6 to +8 dB", "+4 to +6 dB", "+2 to +4 dB", "under 2 dB", "−2 to −4 dB", "−4 to −6 dB", "−6 to −8 dB", "≤ −8 dB" },
                c.Legend(new[] { -9.0, 9.0 }).Select(l => l.Label));
            Assert.Equal("≥ +0.12", ColourBands.OfDifference(VisualizationMode.STI, new double[0]).Label(8));
            Assert.Equal("−0.3 dB", HeatmapMath.SignedLabel(-0.31, VisualizationMode.SPL));
            Assert.Equal("0.0 dB", HeatmapMath.SignedLabel(-0.04, VisualizationMode.SPL));
        }

        [Fact]
        public void DifferencePicture_IsEmptyWithoutAPair_AndHasLinesOfEqualChange()
        {
            // The other layout has the first room only; there this one is −3 … +3 dB from left to right
            var before = Job(0.5, new R());
            var now = Job(0.5, new R(), new R());
            foreach (ReceiverResult r in now.Out.Results) r.SplDb = 70 + (r.Position.X < 4 ? r.Position.X * 2 - 4 : 0);
            foreach (ReceiverResult r in before.Out.Results) r.SplDb = 70;
            AreaComparison c = AreaComparison.Build("B", now.In, now.Out, "A", before.In, before.Out, null);
            PlanPicture p = PlanPicture.OfDifference(now.In, c, VisualizationMode.SPL);

            PlanSurface room = Assert.Single(p.Surfaces);
            Assert.Equal("Change, SPL dB", p.Title);
            Assert.Equal(new[] { "−2", "−1", "+1", "+2" }, p.Isolines().Select(l => l.Label));      // none at no change
            Assert.All(p.Isolines().Single(l => l.Level == 1).Lines.Single(), q => Assert.Equal(2.5, q.X, 2));
            Assert.Equal("−3.0 to +3.0 dB", room.Notes.Single());
            Assert.Contains("under 1 dB", p.Legend.Select(l => l.Label));
        }

        [Fact]
        public void SideBySide_BothLayoutsHaveTheSameColoursAndOneLegend()
        {
            var before = Job(0.5, new R());
            var now = Job(0.5, new R());
            for (int i = 0; i < now.Out.Results.Count; i++)
            {
                before.Out.Results[i].SplDb = 60 + i % 5;
                now.Out.Results[i].SplDb = 80 + i % 5;
            }
            AreaComparison c = AreaComparison.Build("B", now.In, now.Out, "A", before.In, before.Out, null);
            var (here, there) = PlanPicture.SideBySide(now.In, c, VisualizationMode.SPL);
            Assert.Equal(here.Colours.ColourOf(70).ToString(), there.Colours.ColourOf(70).ToString());
            Assert.Same(here.Legend, there.Legend);
            Assert.InRange(here.Legend.Count, 5, 9);
            Assert.Equal(60, there.Surfaces.Single().Min);
            Assert.Equal(84, here.Surfaces.Single().Max);

            var criteria = new ReportCriteria();
            var rooms = CriteriaEvaluator.AssessRooms(now.In, now.Out, criteria, new ReportText(ReportLanguage.English));
            var (judged, judgedThere) = PlanPicture.CriteriaSideBySide(now.In, c, rooms, criteria);
            Assert.True(judged.IsCriteria && judgedThere.IsCriteria);
            Assert.Same(judged.Legend, judgedThere.Legend);
            Assert.Equal(rooms.Single().Outcome, judged.Surfaces.Single().Outcome);
        }

        [Theory]
        [InlineData(20, 10, 1000, 800, false)]   // a wide plan goes on top
        [InlineData(10, 20, 1000, 800, true)]
        [InlineData(10, 10, 1000, 600, true)]
        [InlineData(10, 10, 600, 1000, false)]
        [InlineData(0, 0, 600, 1000, false)]
        public void TwoPlans_SplitTheViewForTheLargerPlans(double w, double h, double viewW, double viewH, bool beside)
        {
            Assert.Equal(beside, HeatmapMath.SplitSideBySide(w, h, viewW, viewH, 2));
        }

        [Fact]
        public void SideBySide_ThePlansStayClearOfTheLegend()
        {
            // Room enough: in the middle
            Assert.Equal((23.6, 500.0, 150.0), HeatmapMath.FitClearOfLegend(20, 10, 1000, 300, 32, 32, 32, 122, 180));

            foreach (var (w, h, vw, vh) in new[] { (20.0, 10.0, 577.0, 427.0), (20, 10, 400, 900), (10, 20, 300, 700), (40, 25, 640, 480), (20, 20, 800, 800) })
            {
                var f = HeatmapMath.FitClearOfLegend(w, h, vw, vh, 28, 60, 44, 122, 192);
                double left = f.X - w * f.Scale / 2, right = f.X + w * f.Scale / 2, top = f.Y - h * f.Scale / 2, bottom = f.Y + h * f.Scale / 2;
                Assert.True(right <= vw - 122 || top >= 192, $"{w}x{h} in {vw}x{vh} is under the legend");
                Assert.True(left >= 27.99 && top >= 59.99 && right <= vw - 27.99 && bottom <= vh - 43.99, $"{w}x{h} in {vw}x{vh} is cut off");
                Assert.True(w * f.Scale > vw / 3 || h * f.Scale > vh / 3, "too small");
            }
        }

        // ── The area ────────────────────────────────────────────────────────

        [Fact]
        public void ACopy_IsComparedWithItsOriginal_AndTheChoiceIsStored()
        {
            var a = new AnalysisArea { Name = "Floor 1", LastJobId = "job_1" };
            AnalysisArea copy = a.CloneAsNew("Floor 1 (2)");
            Assert.Equal(a.Id, copy.CompareAreaId);
            Assert.Equal("", a.CompareAreaId);
            // A copy of the copy compares with the copy, and the choice does not make results out of date
            Assert.Equal(copy.Id, copy.CloneAsNew("x").CompareAreaId);
            string before = AreaFingerprint.Compute(copy);
            copy.CompareAreaId = "";
            Assert.Equal(before, AreaFingerprint.Compute(copy));
        }
    }
}
