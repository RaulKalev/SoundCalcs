using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using SoundCalcs.Domain;
using SoundCalcs.UI.ViewModels;
using SoundCalcs.Visualization;

namespace SoundCalcs.Tests
{
    /// <summary>
    /// Tests for <see cref="HeatmapMath"/>, the colour mapping and grid geometry shared by
    /// the in-panel viewer and the Revit FilledRegion renderer, and for
    /// <see cref="JobInputBuilder"/>, the Revit-free steps of building a job input.
    /// </summary>
    public class HeatmapMathTests
    {
        private static List<ReceiverResult> Grid(int cols, int rows, double spacing,
            Func<int, int, double> spl, double x0 = 0, double y0 = 0)
        {
            var list = new List<ReceiverResult>();
            int idx = 0;
            for (int c = 0; c < cols; c++)
                for (int r = 0; r < rows; r++)
                {
                    double v = spl(c, r);
                    list.Add(new ReceiverResult
                    {
                        ReceiverIndex = idx++,
                        Position = new Vec3(x0 + c * spacing, y0 + r * spacing, 1.2),
                        SplDb = v,
                        SplDbA = v - 3,
                        Sti = Math.Max(0, Math.Min(1, v / 100)),
                        C80Db = v / 10 - 5,
                        SplDbByBand = Enumerable.Repeat(v - 8.45, 7).ToArray()
                    });
                }
            return list;
        }

        // ---------------------------------------------------------------------------
        // Viewer gradient
        // ---------------------------------------------------------------------------

        [Fact]
        public void SampleGradient_EndsAreRedAndGreen_AndClamped()
        {
            Rgba lo = HeatmapMath.SampleGradient(0), hi = HeatmapMath.SampleGradient(1);
            Assert.Equal((0xCC, 0x00, 0x00), (lo.R, lo.G, lo.B));
            Assert.Equal((0x00, 0xAA, 0x00), (hi.R, hi.G, hi.B));
            Assert.Equal(lo.ToString(), HeatmapMath.SampleGradient(-5).ToString());
            Assert.Equal(hi.ToString(), HeatmapMath.SampleGradient(7).ToString());
            Assert.Equal(HeatmapMath.ViewerHeatAlpha, HeatmapMath.SampleGradient(0.3).A);
        }

        [Fact]
        public void SampleGradient_RedFallsAndGreenRisesMonotonically()
        {
            // Red channel never increases past the yellow midpoint; green never decreases before it.
            Rgba prev = HeatmapMath.SampleGradient(0);
            for (int i = 1; i <= 100; i++)
            {
                double t = i / 100.0;
                Rgba c = HeatmapMath.SampleGradient(t);
                if (t <= 0.5) Assert.True(c.G >= prev.G, $"green dropped at t={t}");
                else Assert.True(c.R <= prev.R, $"red rose at t={t}");
                prev = c;
            }
        }

        [Fact]
        public void ViewerLegendColors_AreEightOpaqueSamplesLowToHigh()
        {
            Rgba[] colors = HeatmapMath.ViewerLegendColors();
            Assert.Equal(8, colors.Length);
            Assert.All(colors, c => Assert.Equal(255, c.A));
            Assert.Equal(0xCC, colors[0].R);
            Assert.Equal(0xAA, colors[7].G);
        }

        [Fact]
        public void ViewerLegendLabel_NarrowBandsGetADecimal()
        {
            Assert.Equal("60 \u2013 65 dB", HeatmapMath.ViewerLegendLabel(60, 65, VisualizationMode.SPL));
            Assert.Equal("85.5 \u2013 86.0 dB", HeatmapMath.ViewerLegendLabel(85.5, 86.0, VisualizationMode.SPL));
            Assert.Equal("70 \u2013 75 dBA", HeatmapMath.ViewerLegendLabel(70, 75, VisualizationMode.SPL_A));
            Assert.Equal("0.40 \u2013 0.45", HeatmapMath.ViewerLegendLabel(0.4, 0.45, VisualizationMode.STI));
        }

        // ---------------------------------------------------------------------------
        // Viewer range and grid
        // ---------------------------------------------------------------------------

        [Fact]
        public void ComputeViewerRange_UsesPercentiles_IgnoringOutliers()
        {
            var vals = Enumerable.Range(0, 100).Select(i => (double)i).ToArray();
            vals[0] = -1000; vals[99] = 1000;
            var (min, max) = HeatmapMath.ComputeViewerRange(vals, VisualizationMode.SPL);
            Assert.Equal(2, min);
            Assert.Equal(98, max);
        }

        [Theory]
        [InlineData(VisualizationMode.SPL, 70.0, 55.0, 85.0)]
        [InlineData(VisualizationMode.STI, 0.5, 0.25, 0.75)]
        [InlineData(VisualizationMode.C80, 2.0, -3.0, 7.0)]
        public void ComputeViewerRange_WidensFlatFields(VisualizationMode mode, double v, double lo, double hi)
        {
            var (min, max) = HeatmapMath.ComputeViewerRange(Enumerable.Repeat(v, 20).ToArray(), mode);
            Assert.Equal(lo, min, 6);
            Assert.Equal(hi, max, 6);
        }

        [Fact]
        public void BuildViewerGrid_OnePixelPerReceiver_RowZeroIsLowestY()
        {
            var results = Grid(6, 4, 0.5, (c, r) => 60 + r * 10, x0: -1.0, y0: 2.0);
            double[] vals = results.Select(r => r.SplDb).ToArray();
            HeatmapGrid g = HeatmapMath.BuildViewerGrid(results, vals, 60, 30, 0.5);

            Assert.Equal(6, g.Cols);
            Assert.Equal(4, g.Rows);
            Assert.Equal(0, g.Collisions);
            Assert.Equal(0, g.OutOfBounds);
            Assert.Equal(results.Count, g.Filled.Count(f => f));
            Assert.Equal(0xCC, g.Pixels[0].R);                         // row 0 = y 2.0 = quietest
            Assert.Equal(0xAA, g.Pixels[3 * g.Cols].G);                // row 3 = loudest
            Assert.Equal(-1.25, g.WorldLeft, 9);
            Assert.Equal(1.75, g.WorldBottom, 9);
            Assert.Equal(1.75, g.WorldRight, 9);
            Assert.Equal(3.75, g.WorldTop, 9);
        }

        [Fact]
        public void BuildViewerGrid_WithCoarserSpacingThanResults_ReportsCollisions()
        {
            var results = Grid(10, 10, 0.5, (c, r) => 60 + c);
            double[] vals = results.Select(r => r.SplDb).ToArray();
            HeatmapGrid g = HeatmapMath.BuildViewerGrid(results, vals, 60, 10, 1.0);
            Assert.True(g.Collisions > 0);
        }

        // ---------------------------------------------------------------------------
        // Revit filled-region plan
        // ---------------------------------------------------------------------------

        [Fact]
        public void PlanFilledRegions_StripsTileEveryCellOnceInTheRightBand()
        {
            var results = Grid(12, 9, 0.5, (c, r) => 50 + 3 * c + (r % 3));
            FilledRegionPlan plan = HeatmapMath.PlanFilledRegions(results, VisualizationMode.SPL, null);

            Assert.NotNull(plan);
            Assert.Equal(0.5, plan.GridSpacingM, 9);
            Assert.Equal(results.Min(r => r.SplDb), plan.MinVal);
            Assert.Equal(results.Max(r => r.SplDb), plan.MaxVal);

            var strips = plan.Strips.SelectMany(kv => kv.Value.Select(s => (Band: kv.Key, S: s))).ToList();
            double area = strips.Sum(x => (x.S.x1 - x.S.x0) * (x.S.y1 - x.S.y0));
            Assert.Equal(results.Count * 0.25, area, 9);
            Assert.True(strips.Count < results.Count, "strips should merge cells");

            for (int i = 0; i < plan.Results.Count; i++)
            {
                var p = plan.Results[i].Position;
                var hits = strips.Where(x => p.X > x.S.x0 && p.X < x.S.x1 && p.Y > x.S.y0 && p.Y < x.S.y1).ToList();
                Assert.Single(hits);
                Assert.Equal(plan.BandIndex[i], hits[0].Band);
            }
        }

        [Fact]
        public void BandImage_CoversTheCellsAndLeavesGapsTransparent()
        {
            var results = Grid(3, 2, 0.5, (c, r) => 60 + 10 * r);
            results.RemoveAt(results.FindIndex(r => r.Position.X > results[0].Position.X + 0.9 && r.SplDb == 70));   // top right cell
            BandImage img = HeatmapMath.BuildBandImage(HeatmapMath.PlanFilledRegions(results, VisualizationMode.SPL, null));
            Assert.Equal((48, 32), (img.Width, img.Height));
            Assert.Equal(1.5, img.X1 - img.X0, 9);
            Assert.Equal(1.0, img.Y1 - img.Y0, 9);
            Assert.Equal(results.Min(r => r.Position.X) - 0.25, img.X0, 9);
            var (_, _, topGreen, _) = HeatmapMath.RevitBandColors[7];
            Assert.Equal(topGreen, img.Pixels[0].G);             // loud row at the top
            Assert.Equal(HeatmapMath.BandImageAlpha, img.Pixels[0].A);
            Assert.Equal(0, img.Pixels[47].A);                   // removed cell
            Assert.Equal(210, img.Pixels[31 * 48 + 47].R);       // quiet row at the bottom
        }

        // Rows from the top: '#' loud, '.' quiet
        private static List<List<BandArea>> AreasOf(params string[] rows)
        {
            var results = Grid(rows[0].Length, rows.Length, 0.5, (c, r) => rows[rows.Length - 1 - r][c] == '#' ? 80 : 60);
            FilledRegionPlan plan = HeatmapMath.PlanFilledRegions(results, VisualizationMode.SPL, null);
            return new List<List<BandArea>> { plan.Areas[0], plan.Areas[plan.NumBands - 1] };
        }

        private static double SignedArea(List<Vec2> loop)
        {
            double a = 0;
            for (int i = 0; i < loop.Count; i++)
            {
                Vec2 p = loop[i], q = loop[(i + 1) % loop.Count];
                a += (p.X * q.Y - q.X * p.Y) / 2;
            }
            return a;
        }

        [Fact]
        public void BandAreas_RingHasOuterOutlineAndHole()
        {
            var areas = AreasOf("###", "#.#", "###");
            BandArea ring = Assert.Single(areas[1]);
            Assert.Equal(2, ring.Loops.Count);
            Assert.All(ring.Loops, l => Assert.Equal(4, l.Count));
            Assert.Equal(new[] { -0.25, 2.25 }, ring.Loops.Select(SignedArea).OrderBy(a => a).Select(a => Math.Round(a, 9)));
            Assert.Equal(2.0, ring.Rectangles.Sum(r => (r.x1 - r.x0) * (r.y1 - r.y0)), 9);
            Assert.Equal(0.25, SignedArea(Assert.Single(Assert.Single(areas[0]).Loops)), 9);
        }

        [Fact]
        public void BandAreas_CellsMeetingAtACornerDoNotTouch()
        {
            // Two areas meeting at a corner, and (second case) one area whose own outline and holes meet at corners
            foreach (var rows in new[] { new[] { "#.", ".#" }, new[] { "####", "#.##", "##.#", "####" } })
                foreach (List<BandArea> band in AreasOf(rows))
                {
                    var pts = band.SelectMany(a => a.Loops).SelectMany(l => l).ToList();
                    for (int i = 0; i < pts.Count; i++)
                        for (int j = 0; j < i; j++)
                            Assert.True(Vec2.Distance(pts[i], pts[j]) > HeatmapMath.CornerCutM,
                                $"{pts[i].X},{pts[i].Y} and {pts[j].X},{pts[j].Y}");
                }
            Assert.Equal(2, AreasOf("#.", ".#")[1].Count);
        }

        [Fact]
        public void PlanFilledRegions_SplThresholdDropsQuietReceiversAndSetsMin()
        {
            var results = Grid(10, 1, 1.0, (c, r) => 50 + c * 5);
            FilledRegionPlan plan = HeatmapMath.PlanFilledRegions(results, VisualizationMode.SPL, 65);
            Assert.Equal(7, plan.Results.Count);
            Assert.Equal(65, plan.MinVal);
            Assert.Null(HeatmapMath.PlanFilledRegions(results, VisualizationMode.SPL, 1000));
        }

        [Fact]
        public void PlanFilledRegions_PerBandModeUsesThatBand()
        {
            var results = Grid(4, 4, 1.0, (c, r) => 60);
            for (int i = 0; i < results.Count; i++) results[i].SplDbByBand[5] = i;
            FilledRegionPlan plan = HeatmapMath.PlanFilledRegions(results, VisualizationMode.SPL_4k, null);
            Assert.Equal(5, plan.OctaveBandIndex);
            Assert.Equal(0, plan.MinVal);
            Assert.Equal(results.Count - 1, plan.MaxVal);
        }

        [Theory]
        [InlineData(0.0, 0)]
        [InlineData(12.4, 0)]
        [InlineData(12.5, 1)]
        [InlineData(99.9, 7)]
        [InlineData(100.0, 7)]
        [InlineData(150.0, 7)]
        [InlineData(-5.0, 0)]
        public void ValueToBand_EightEqualBinsClamped(double v, int band)
        {
            Assert.Equal(band, HeatmapMath.ValueToBand(v, 0, 100, 8));
        }

        [Fact]
        public void LegendBands_HighestFirst_ContiguousAndSpanRange()
        {
            var bands = HeatmapMath.GetLegendBands(40, 80);
            Assert.Equal(8, bands.Count);
            Assert.Equal(7, bands[0].Band);
            Assert.Equal("75.0 – 80.0 dB", bands[0].Label);
            Assert.Equal("40.0 – 45.0 dB", bands[7].Label);
            Assert.Equal("#D20000", bands[7].ColorHex);

            // Categories follow the STI value (IEC 60268-16), not the colour position
            var sti = HeatmapMath.GetStiLegendBands(0.2, 0.6);
            Assert.EndsWith("(Fair)", sti[0].Label);      // 0.55–0.60
            Assert.EndsWith("(Bad)", sti[7].Label);       // 0.20–0.25
            var high = HeatmapMath.GetStiLegendBands(0.74, 0.83);
            Assert.All(high.Take(7), b => Assert.EndsWith("(Excellent)", b.Label));
            Assert.EndsWith("(Good)", high[7].Label);     // 0.740–0.751
        }

        [Fact]
        public void GetValue_AndOctaveBandIndex_CoverEveryMode()
        {
            var r = Grid(1, 1, 1, (c, rr) => 70)[0];
            r.SplDbByBand = new[] { 1.0, 2, 3, 4, 5, 6, 7 };
            foreach (VisualizationMode mode in Enum.GetValues(typeof(VisualizationMode)))
            {
                int band = HeatmapMath.GetOctaveBandIndex(mode);
                double v = HeatmapMath.GetValue(r, mode);
                if (band >= 0) Assert.Equal(band + 1, v);
            }
            Assert.Equal(r.Sti, HeatmapMath.GetValue(r, VisualizationMode.STI));
            Assert.Equal(r.SplDbA, HeatmapMath.GetValue(r, VisualizationMode.SPL_A));
            Assert.Equal(r.C80Db, HeatmapMath.GetValue(r, VisualizationMode.C80));
        }

        // ---------------------------------------------------------------------------
        // JobInputBuilder
        // ---------------------------------------------------------------------------

        [Fact]
        public void ResolveFacing_WallMountedIsHorizontal_OthersPointDown()
        {
            Vec3 wall = JobInputBuilder.ResolveFacing(ProfileSourceType.WallMounted, new Vec3(0, 3, -1));
            Assert.Equal(new Vec3(0, 1, 0), wall);
            Assert.Equal(new Vec3(1, 0, 0), JobInputBuilder.ResolveFacing(ProfileSourceType.WallMounted, new Vec3(0, 0, -1)));
            Assert.Equal(new Vec3(0, 0, -1), JobInputBuilder.ResolveFacing(ProfileSourceType.SimpleConical, new Vec3(1, 0, 0)));
            Assert.Equal(new Vec3(0, 0, -1), JobInputBuilder.ResolveFacing(ProfileSourceType.SimpleOmni, new Vec3(1, 0, 0)));
        }

        [Fact]
        public void IsAimAdjustable_OnlyForWallMounted()
        {
            Assert.True(JobInputBuilder.IsAimAdjustable(ProfileSourceType.WallMounted));
            Assert.False(JobInputBuilder.IsAimAdjustable(ProfileSourceType.SimpleConical));
            Assert.False(JobInputBuilder.IsAimAdjustable(ProfileSourceType.SimpleOmni));
            Assert.False(JobInputBuilder.IsAimAdjustable(ProfileSourceType.GllFile));
        }

        [Fact]
        public void ToComputeWall_ExtendsBothEnds_AndSetsHalfThickness()
        {
            var seg = new WallSegment2D { Start = new Vec2(0, 0), End = new Vec2(4, 0), ThicknessM = 0.3 };
            ComputeWall w = JobInputBuilder.ToComputeWall(seg, 52);
            Assert.Equal(new Vec2(-0.1, 0), w.Start);
            Assert.Equal(new Vec2(4.1, 0), w.End);
            Assert.Equal(52, w.StcRating);
            Assert.Equal(0.15, w.HalfThicknessM, 9);
            Assert.Equal(0.05, JobInputBuilder.ToComputeWall(
                new WallSegment2D { Start = new Vec2(0, 0), End = new Vec2(0, 1), ThicknessM = 0.02 }, 40).HalfThicknessM, 9);
        }

        [Fact]
        public void ToComputeWall_WithWallType_CarriesStcAndSurfaceMaterial()
        {
            var seg = new WallSegment2D { Start = new Vec2(0, 0), End = new Vec2(4, 0), ThicknessM = 0.1 };
            ComputeWall glass = JobInputBuilder.ToComputeWall(seg, WallTypeCatalog.FindByKey("glass_double"));
            Assert.Equal(33, glass.StcRating);
            Assert.Equal(OctaveBands.AbsorptionPresets[WallAbsorptionPreset.Glass], glass.AbsorptionByBand);

            ComputeWall none = JobInputBuilder.ToComputeWall(seg, (WallTypeInfo)null);
            Assert.Equal(0, none.StcRating);
            Assert.Null(none.AbsorptionByBand);

            Assert.True(JobInputBuilder.IsOpening(WallTypeCatalog.FindByKey("open")));
            Assert.False(JobInputBuilder.IsOpening(WallTypeCatalog.FindByKey("curtain_fabric")));
        }

        [Fact]
        public void SurfaceCatalog_DefaultsExist_AndAverageAbsorptionWeightsSurfaces()
        {
            Assert.Equal(WallAbsorptionPreset.Concrete,
                SurfaceMaterialCatalog.Find(SurfaceMaterialCatalog.FloorOptions, SurfaceMaterialCatalog.DefaultFloor).Preset);
            Assert.Equal(WallAbsorptionPreset.Drywall,
                SurfaceMaterialCatalog.Find(SurfaceMaterialCatalog.CeilingOptions, SurfaceMaterialCatalog.DefaultCeiling).Preset);
            // Unknown preset falls back to the first option
            Assert.Equal(SurfaceMaterialCatalog.FloorOptions[0],
                SurfaceMaterialCatalog.Find(SurfaceMaterialCatalog.FloorOptions, WallAbsorptionPreset.Glass));

            // 10 m² floor, 10 m² ceiling, 20 m² walls: α = (10·0.1 + 10·0.5 + 20·0.2)/40 = 0.25
            double[] Flat(double v) => Enumerable.Repeat(v, 7).ToArray();
            double[] avg = SoundCalcs.Compute.RoomAcoustics.AverageAbsorption(
                10, 40, new[] { (5.0, Flat(0.2)) }, Flat(0.1), Flat(0.5), Flat(0.9));
            Assert.All(avg, a => Assert.Equal(0.25, a, 9));
        }

        [Fact]
        public void SpeakerResponsePresets_RoundTripAndParse()
        {
            foreach (var (name, values) in SpeakerResponsePresets.All)
            {
                Assert.Equal(name, SpeakerResponsePresets.NameFor(values));
                Assert.True(SpeakerResponsePresets.TryParse(SpeakerResponsePresets.Format(values), out var parsed));
                Assert.Equal(values, parsed);
            }
            Assert.Equal("Flat", SpeakerResponsePresets.NameFor(null));
            Assert.Equal(SpeakerResponsePresets.CustomName, SpeakerResponsePresets.NameFor(new double[] { 1, 0, 0, 0, 0, 0, 0 }));
            Assert.Null(SpeakerResponsePresets.Find(SpeakerResponsePresets.CustomName));

            Assert.True(SpeakerResponsePresets.TryParse("-6; -1; 0; 0; 0; -2.5; -6", out var p));
            Assert.Equal(-2.5, p[5]);
            Assert.False(SpeakerResponsePresets.TryParse("0 0 0", out _));        // wrong count
            Assert.False(SpeakerResponsePresets.TryParse("0 0 0 0 0 0 abc", out _));
            Assert.False(SpeakerResponsePresets.TryParse("0 0 0 0 0 0 99", out _)); // out of range
        }

        private static WallSegment2D Seg(double x1, double y1, double x2, double y2) =>
            new WallSegment2D { Start = new Vec2(x1, y1), End = new Vec2(x2, y2), ThicknessM = 0.1 };

        private static RoomPolygon Box(double x0, double y0, double x1, double y1) => new RoomPolygon
        {
            Vertices = { new Vec2(x0, y0), new Vec2(x1, y0), new Vec2(x1, y1), new Vec2(x0, y1) },
            Name = "Boundary"
        };

        [Fact]
        public void BuildRoomsAndReceivers_SplitsWalledRooms_AndAssignsReceivers()
        {
            var segs = new List<WallSegment2D>
            {
                Seg(0, 0, 16, 0), Seg(16, 0, 16, 8), Seg(16, 8, 0, 8), Seg(0, 8, 0, 0), Seg(10, 0, 10, 8)
            };
            var settings = new AnalysisSettings { GridSpacingM = 1.0, BoundaryOffsetM = 0.3 };
            var (rooms, receivers) = JobInputBuilder.BuildRoomsAndReceivers(new[] { Box(0, 0, 16, 8) }, segs, settings);

            Assert.Equal(2, rooms.Count);
            Assert.Contains(rooms, r => Math.Abs(r.EffectiveAreaM2 - 80) < 0.5);
            Assert.Contains(rooms, r => Math.Abs(r.EffectiveAreaM2 - 48) < 0.5);
            Assert.All(receivers, rc => Assert.True(
                rooms[rc.RoomIndex].ContainsPoint(new Vec2(rc.Position.X, rc.Position.Y))));
            Assert.Equal(Enumerable.Range(0, receivers.Count), receivers.Select(r => r.Index));
        }

        [Fact]
        public void BuildRoomsAndReceivers_OpenRemainderAndSingleRoom()
        {
            // One enclosed 4×4 m room inside a 16×8 m boundary: room + "Open area" of 112 m²
            var segs = new List<WallSegment2D> { Seg(0, 0, 4, 0), Seg(4, 0, 4, 4), Seg(4, 4, 0, 4), Seg(0, 4, 0, 0) };
            var settings = new AnalysisSettings { GridSpacingM = 1.0 };
            var (rooms, receivers) = JobInputBuilder.BuildRoomsAndReceivers(new[] { Box(0, 0, 16, 8) }, segs, settings);
            Assert.Equal(2, rooms.Count);
            Assert.Equal(16, rooms[0].EffectiveAreaM2, 1);
            Assert.Equal(112, rooms[1].EffectiveAreaM2, 1);
            Assert.EndsWith("Open area", rooms[1].Name);
            Assert.Contains(receivers, r => r.RoomIndex == 0);
            Assert.Contains(receivers, r => r.RoomIndex == 1);

            // A boundary that is itself the only room stays unchanged
            var box = Box(0, 0, 10, 8);
            var single = JobInputBuilder.BuildRoomsAndReceivers(new[] { box },
                new List<WallSegment2D> { Seg(0, 0, 10, 0), Seg(10, 0, 10, 8), Seg(10, 8, 0, 8), Seg(0, 8, 0, 0) }, settings);
            Assert.Single(single.Rooms);
            Assert.Equal(box.Vertices, single.Rooms[0].Vertices);
            Assert.NotSame(box, single.Rooms[0]);   // the job's heights must not end up on the stored boundary
            Assert.All(single.Receivers, r => Assert.Equal(0, r.RoomIndex));
        }

        [Fact]
        public void ApplyRoomSettings_UsesTallestSpeakerInRoom()
        {
            var room = new RoomPolygon
            {
                Vertices = { new Vec2(0, 0), new Vec2(5, 0), new Vec2(5, 5), new Vec2(0, 5) }
            };
            var speakers = new[]
            {
                new SpeakerInstance { Position = new Vec3(1, 1, 2.7), ElevationFromLevelM = 2.7 },
                new SpeakerInstance { Position = new Vec3(2, 2, 3.1), ElevationFromLevelM = 3.1 },
                new SpeakerInstance { Position = new Vec3(9, 9, 6.0), ElevationFromLevelM = 6.0 },  // outside
            };
            JobInputBuilder.ApplyRoomSettings(new[] { room }, speakers, null);
            Assert.Equal(3.1, room.CeilingHeightM, 9);
        }

        [Fact]
        public void ConvexHull_DropsInteriorAndDuplicatePoints()
        {
            var pts = new List<Vec2>
            {
                new Vec2(0, 0), new Vec2(4, 0), new Vec2(4, 3), new Vec2(0, 3),
                new Vec2(2, 1), new Vec2(4, 0), new Vec2(1, 2)
            };
            var hull = JobInputBuilder.ConvexHull(pts);
            Assert.Equal(4, hull.Count);
            Assert.Equal(12, new RoomPolygon { Vertices = hull }.Area, 9);
        }

        // ── Plan viewer wall picking ─────────────────────────────────────

        [Fact]
        public void DistanceToSegment_PerpendicularEndsAndDegenerate()
        {
            // Perpendicular foot inside the segment
            Assert.Equal(2.0, HeatmapMath.DistanceToSegment(5, 2, 0, 0, 10, 0), 9);
            // Beyond the end: distance to the end point
            Assert.Equal(5.0, HeatmapMath.DistanceToSegment(13, 4, 0, 0, 10, 0), 9);
            // Before the start
            Assert.Equal(1.0, HeatmapMath.DistanceToSegment(-1, 0, 0, 0, 10, 0), 9);
            // Zero-length segment is a point
            Assert.Equal(5.0, HeatmapMath.DistanceToSegment(3, 4, 0, 0, 0, 0), 9);
        }

        [Fact]
        public void NearestWallSegment_PicksClosestWithinTolerance()
        {
            var segs = new List<WallSegment2D>
            {
                new WallSegment2D { Start = new Vec2(0, 0), End = new Vec2(10, 0) },   // horizontal at y=0
                new WallSegment2D { Start = new Vec2(0, 1), End = new Vec2(10, 1) },   // horizontal at y=1
                new WallSegment2D { Start = new Vec2(20, 0), End = new Vec2(20, 10) }, // vertical at x=20
            };

            Assert.Equal(0, HeatmapMath.NearestWallSegment(segs, 5, 0.3, 0.4));
            Assert.Equal(1, HeatmapMath.NearestWallSegment(segs, 5, 0.7, 0.4));
            Assert.Equal(2, HeatmapMath.NearestWallSegment(segs, 19.8, 5, 0.4));
            // Too far from everything
            Assert.Equal(-1, HeatmapMath.NearestWallSegment(segs, 15, 5, 0.4));
            // Past a segment's end counts the distance to the end point
            Assert.Equal(-1, HeatmapMath.NearestWallSegment(segs, 10.5, 0, 0.4));
            Assert.Equal(-1, HeatmapMath.NearestWallSegment(new List<WallSegment2D>(), 0, 0, 1));
            Assert.Equal(-1, HeatmapMath.NearestWallSegment(null, 0, 0, 1));
        }

        [Fact]
        public void WallSurfaceLabel_SplitsWords()
        {
            Assert.Equal("Acoustic panel", HeatmapMath.WallSurfaceLabel(WallAbsorptionPreset.AcousticPanel));
            Assert.Equal("Concrete", HeatmapMath.WallSurfaceLabel(WallAbsorptionPreset.Concrete));
        }
    }
}
