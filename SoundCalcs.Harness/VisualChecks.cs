using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;
using SoundCalcs.Domain;
using SoundCalcs.Report;
using SoundCalcs.UI.ViewModels;
using SoundCalcs.Visualization;

namespace SoundCalcs.Harness
{
    /// <summary>
    /// Invariants every job must satisfy, independent of the scenario:
    /// result bookkeeping, finite values, and that both ways to draw a result
    /// (the picture of the viewer, the Revit view and the report, and Revit's filled regions)
    /// show every receiver exactly once in the colour its value maps to.
    /// </summary>
    public static class VisualChecks
    {
        public static readonly VisualizationMode[] AllModes =
            (VisualizationMode[])Enum.GetValues(typeof(VisualizationMode));

        public static void Run(AcousticJobInput input, AcousticJobOutput output,
            CheckContext ctx)
        {
            var results = output.Results;

            // ---- Compute bookkeeping -------------------------------------------------
            ctx.Assert("compute: one result per receiver", results.Count == input.Receivers.Count,
                $"{results.Count} results for {input.Receivers.Count} receivers");
            if (results.Count == 0) return;

            bool sorted = results.Select((r, i) => r.ReceiverIndex == input.Receivers[i].Index).All(b => b);
            ctx.Assert("compute: results ordered by receiver index", sorted, "");

            int nonFinite = results.Count(r =>
                !IsFinite(r.SplDb) || !IsFinite(r.SplDbA) || !IsFinite(r.Sti) ||
                !IsFinite(r.C80Db) || !IsFinite(r.D50) ||
                r.SplDbByBand == null || r.SplDbByBand.Length != OctaveBands.Count ||
                r.SplDbByBand.Any(v => !IsFinite(v)));
            ctx.Assert("compute: all values finite, 7 bands", nonFinite == 0, $"{nonFinite} bad receivers");

            int stiOut = results.Count(r => r.Sti < 0 || r.Sti > 1);
            int d50Out = results.Count(r => r.D50 < 0 || r.D50 > 1);
            ctx.Assert("compute: STI and D50 within [0,1]", stiOut == 0 && d50Out == 0,
                $"STI out of range: {stiOut}, D50 out of range: {d50Out}");

            double worstBandSum = results.Max(r =>
                Math.Abs(r.SplDb - 10 * Math.Log10(r.SplDbByBand.Sum(b => Math.Pow(10, b / 10)))));
            ctx.Assert("compute: broadband SPL = energy sum of bands", worstBandSum <= 0.05,
                $"worst mismatch {CheckContext.F(worstBandSum)} dB");

            double worstA = results.Max(r =>
                Math.Abs(r.SplDbA - 10 * Math.Log10(r.SplDbByBand
                    .Select((b, k) => Math.Pow(10, (b + OctaveBands.AWeightingDb[k]) / 10)).Sum())));
            ctx.Assert("compute: dBA = A-weighted energy sum of bands", worstA <= 0.05,
                $"worst mismatch {CheckContext.F(worstA)} dB");

            // ---- No isolated hot spots (leaks through walls show up as single loud cells) --
            double spacing = HeatmapMath.EstimateGridSpacing(results);
            var byCell = new Dictionary<(long, long), ReceiverResult>();
            foreach (var r in results)
                byCell[((long)Math.Round(r.Position.X / spacing), (long)Math.Round(r.Position.Y / spacing))] = r;
            var spikes = new List<string>();
            foreach (var kv in byCell)
            {
                var r = kv.Value;
                if (input.Sources.Any(src => Math.Sqrt(Math.Pow(src.Position.X - r.Position.X, 2) +
                                                       Math.Pow(src.Position.Y - r.Position.Y, 2)) < 2.0)) continue;
                var (cx, cy) = kv.Key;
                var neighbours = new[] { (cx + 1, cy), (cx - 1, cy), (cx, cy + 1), (cx, cy - 1) }
                    .Where(byCell.ContainsKey).Select(k => byCell[k].SplDb).ToList();
                if (neighbours.Count == 4 && neighbours.All(n => r.SplDb > n + 3.0))
                    spikes.Add($"{r.Position} {CheckContext.F(r.SplDb - neighbours.Max())} dB above all neighbours");
            }
            ctx.Assert("compute: no isolated hot spots away from speakers (> 3 dB above all 4 neighbours)",
                spikes.Count == 0, $"{spikes.Count}: " + string.Join("; ", spikes.Take(4)));

            // ---- Per-mode heatmap checks ---------------------------------------------
            var pictureFailures = new List<string>();
            var revitFailures = new List<string>();
            var legendFailures = new List<string>();

            foreach (VisualizationMode mode in AllModes)
            {
                double[] vals = results.Select(r => HeatmapMath.GetValue(r, mode)).ToArray();
                CheckPicture(input, output, vals, mode, pictureFailures, legendFailures);
                CheckRevit(results, vals, mode, revitFailures);
            }

            ctx.Assert("picture: every receiver is shown once, in the colour and with the value it was calculated with (all modes)",
                pictureFailures.Count == 0, string.Join("; ", pictureFailures.Take(6)));
            ctx.Assert("revit: filled-region strips tile every receiver cell exactly once in its band (all modes)",
                revitFailures.Count == 0, string.Join("; ", revitFailures.Take(6)));
            ctx.Assert("legend: round limits without gaps, a colour for every value, STI categories per IEC (all modes)",
                legendFailures.Count == 0, string.Join("; ", legendFailures.Take(6)));
            var (edge, wrong) = EdgeColours(input, output);
            ctx.Assert("picture: no other colour shows at a room's edge", wrong <= edge * 0.1, $"{wrong} of {edge} edge pixels");
        }

        /// <summary>
        /// Rooms are painted colour over colour, so the lower ones must not show at the smoothed edge. Returns how many edge pixels
        /// were looked at and how many are not a mix of the paper and the one colour beside them.
        /// </summary>
        static (int Edge, int Wrong) EdgeColours(AcousticJobInput input, AcousticJobOutput output)
        {
            const int size = 420;
            PlanPicture picture = PlanPicture.Of(input, output, VisualizationMode.SPL);
            var pure = new HashSet<SKColor>(picture.Colours.Colours.Select(PlanPainter.Sk));
            using (var bitmap = new SKBitmap(size, size))
            using (var painter = new PlanPainter(picture) { ShowsLines = false })
            {
                using (var canvas = new SKCanvas(bitmap))
                {
                    canvas.Clear(SKColors.White);
                    // Points this close to each other are not dots yet
                    painter.DrawSurfaces(canvas, Pictures.Fit(Pictures.ContentPoints(input, output), new SKRect(20.3f, 20.3f, size - 20.3f, size - 20.3f)), PlanDisplay.Colours, 100);
                }
                SKColor[] px = bitmap.Pixels;
                int edge = 0, wrong = 0;
                for (int y = 1; y < size - 1; y++)
                    for (int x = 1; x < size - 1; x++)
                    {
                        SKColor c = px[y * size + x];
                        if (c == SKColors.White || pure.Contains(c)) continue;
                        var around = new HashSet<SKColor>();
                        for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) if (dx != 0 || dy != 0) around.Add(px[(y + dy) * size + x + dx]);
                        List<SKColor> beside = around.Where(pure.Contains).ToList();
                        if (!around.Contains(SKColors.White) || beside.Count != 1) continue;
                        edge++;
                        // As much of the colour in each channel
                        SKColor b = beside[0];
                        double t = (765.0 - c.Red - c.Green - c.Blue) / (765.0 - b.Red - b.Green - b.Blue);
                        double Off(byte has, byte full) => Math.Abs(255 - (255 - full) * t - has);
                        if (new[] { Off(c.Red, b.Red), Off(c.Green, b.Green), Off(c.Blue, b.Blue) }.Max() > 8) wrong++;
                    }
                return (edge, wrong);
            }
        }

        static void CheckPicture(AcousticJobInput input, AcousticJobOutput output, double[] vals, VisualizationMode mode, List<string> failures, List<string> legendFailures)
        {
            List<ReceiverResult> results = output.Results;
            PlanPicture p = PlanPicture.Of(input, output, mode);
            int points = p.Surfaces.Sum(s => s.Values.Count), outside = 0, wrongColour = 0, wrongValue = 0, beyond = 0, unlisted = 0;
            var listed = new HashSet<(byte, byte, byte)>(p.Legend.Select(e => (e.Color.R, e.Color.G, e.Color.B)));
            foreach (PlanSurface s in p.Surfaces)
            {
                foreach (FigureValue v in s.Values)
                {
                    if (!s.Contains(v.Position)) { outside++; continue; }
                    // Lines are drawn to within 0.4 % of the grid step: a value that close to a limit may fall on either side
                    double slope = 0.02 * Math.Max(1e-3, s.Max - s.Min);
                    if (Math.Abs(s.ValueAt(v.Position) - v.Value) > slope) wrongValue++;
                    Rgba c = s.ColourAt(v.Position);
                    var near = new[] { v.Value, v.Value - slope, v.Value + slope }.Select(p.Colours.ColourOf);
                    if (!near.Any(n => n.R == c.R && n.G == c.G && n.B == c.B)) wrongColour++;
                    Rgba own = p.Colours.ColourOf(v.Value);
                    if (!listed.Contains((own.R, own.G, own.B))) unlisted++;
                }
                // No loud or quiet spot that was not calculated
                beyond += s.Fine.Values.Count(v => v < s.Min - 1e-9 || v > s.Max + 1e-9);
            }
            if (points != results.Count || outside + wrongColour + wrongValue + beyond > 0)
                failures.Add($"{mode}: {points} of {results.Count} points, {outside} outside their room, {wrongColour} in another colour, {wrongValue} with another value, {beyond} places beyond the calculated range");

            ColourBands b = p.Colours;
            bool ok = b.Colours.Length == b.Limits.Length + 1 && unlisted == 0 && p.Legend.Count > 0;
            for (int i = 0; i < b.Limits.Length; i++)
            {
                double inSteps = b.Limits[i] / b.Step;
                ok &= Math.Abs(inSteps - Math.Round(inSteps)) < 1e-6 && (i == 0 || Math.Abs(b.Limits[i] - b.Limits[i - 1] - b.Step) < 1e-9);
            }
            ok &= p.Surfaces.SelectMany(s => s.Lines).All(l => l.Lines.All(x => x.Count > 1) && l.Label.Length > 0);
            if (mode == VisualizationMode.STI)
            {
                ok &= b.Limits.First() == 0.3 && b.Limits.Last() == 0.75;
                for (int i = 0; i < b.Colours.Length; i++)
                {
                    double middle = i == 0 ? 0.2 : i == b.Limits.Length ? 0.9 : (b.Limits[i - 1] + b.Limits[i]) / 2;
                    LegendEntry e = p.Legend.FirstOrDefault(x => x.Label == b.Label(i));
                    ok &= e == null || e.Note == new ReportText(ReportLanguage.English).StiCategory(middle);
                }
            }
            if (!ok) legendFailures.Add($"{mode}: [{string.Join(" | ", p.Legend.Select(l => l.Label + " " + l.Note))}] for {vals.Min():F2}..{vals.Max():F2}, {unlisted} values without an entry");
        }

        static void CheckRevit(List<ReceiverResult> results, double[] vals, VisualizationMode mode,
            List<string> failures)
        {
            FilledRegionPlan plan = HeatmapMath.PlanFilledRegions(results, mode, null);
            if (plan == null) { failures.Add($"{mode}: nothing planned"); return; }

            double s = plan.GridSpacingM;
            var strips = plan.Strips.SelectMany(kv => kv.Value.Select(r => (Band: kv.Key, Rect: r))).ToList();

            double area = strips.Sum(x => (x.Rect.x1 - x.Rect.x0) * (x.Rect.y1 - x.Rect.y0));
            double expected = plan.Results.Count * s * s;
            if (Math.Abs(area - expected) > 1e-6 * Math.Max(1, expected))
                failures.Add($"{mode}: strip area {area:F3} m² != {plan.Results.Count} cells × {s}² = {expected:F3} m²");

            int uncovered = 0, multi = 0, wrongBand = 0;
            for (int i = 0; i < plan.Results.Count; i++)
            {
                double x = plan.Results[i].Position.X, y = plan.Results[i].Position.Y;
                int hits = 0, band = -1;
                foreach (var st in strips)
                {
                    if (x > st.Rect.x0 && x < st.Rect.x1 && y > st.Rect.y0 && y < st.Rect.y1)
                    { hits++; band = st.Band; }
                }
                if (hits == 0) uncovered++;
                else if (hits > 1) multi++;
                else if (band != plan.BandIndex[i]) wrongBand++;

                int expectBand = plan.Colours.BandOf(vals[i]);
                if (expectBand != plan.BandIndex[i]) wrongBand++;
            }
            if (uncovered + multi + wrongBand > 0)
                failures.Add($"{mode}: {uncovered} receivers uncovered, {multi} covered twice, {wrongBand} in wrong band");

            CheckOutlines(plan, mode, failures);
        }

        /// <summary>The outlines Revit gets cover the same cells as the bands, and none of a band touch each other.</summary>
        static void CheckOutlines(FilledRegionPlan plan, VisualizationMode mode, List<string> failures)
        {
            var bands = plan.Areas.ToDictionary(kv => kv.Key, kv => kv.Value.SelectMany(a => a.Loops).ToList());
            int wrong = 0;
            for (int i = 0; i < plan.Results.Count; i++)
            {
                double x = plan.Results[i].Position.X, y = plan.Results[i].Position.Y;
                foreach (var kv in bands)
                {
                    bool inside = false;
                    foreach (var loop in kv.Value)
                        for (int a = 0, b = loop.Count - 1; a < loop.Count; b = a++)
                            if (loop[a].Y > y != loop[b].Y > y &&
                                x < loop[a].X + (loop[b].X - loop[a].X) * (y - loop[a].Y) / (loop[b].Y - loop[a].Y))
                                inside = !inside;
                    if (inside != (kv.Key == plan.BandIndex[i])) wrong++;
                }
            }
            // Outlines follow the grid lines, so two of them can only touch in a shared corner
            int touching = bands.Values.Sum(loops => loops.Sum(l => l.Count) -
                loops.SelectMany(l => l).Select(p => (Math.Round(p.X, 5), Math.Round(p.Y, 5))).Distinct().Count());
            if (wrong + touching > 0)
                failures.Add($"{mode}: band outlines: {wrong} receivers on the wrong side, {touching} touching corners");
        }

        static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }
}
