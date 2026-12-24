using System;
using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.UI.ViewModels;

namespace SoundCalcs.Visualization
{
    /// <summary>Plain RGBA colour, independent of SkiaSharp / Revit colour types.</summary>
    public struct Rgba
    {
        public readonly byte R, G, B, A;

        public Rgba(byte r, byte g, byte b, byte a = 255)
        {
            R = r; G = g; B = b; A = a;
        }

        public override string ToString() => $"#{R:X2}{G:X2}{B:X2}{A:X2}";
    }

    /// <summary>The calculated values on their grid, one cell per receiver.</summary>
    public class HeatmapGrid
    {
        public int Cols { get; set; }
        public int Rows { get; set; }
        public double XMin { get; set; }
        public double YMin { get; set; }
        public double XMax { get; set; }
        public double YMax { get; set; }
        public double Spacing { get; set; }

        /// <summary>Whether a cell holds a receiver (row-major, index = row * Cols + col; row 0 = lowest Y).</summary>
        public bool[] Filled { get; set; }

        /// <summary>Whether a cell's receiver has no value to show.</summary>
        public bool[] Hidden { get; set; }

        /// <summary>Row-major values of the receivers on each cell; NaN where there is none.</summary>
        public double[] Values { get; set; }

        /// <summary>Receivers that landed on a cell already taken by another receiver.</summary>
        public int Collisions { get; set; }
    }

    /// <summary>
    /// Everything the FilledRegion renderer decides before touching the Revit API:
    /// colours, band per receiver and the merged areas per band.
    /// </summary>
    public class FilledRegionPlan
    {
        public List<ReceiverResult> Results { get; set; }
        public int[] BandIndex { get; set; }
        public double GridSpacingM { get; set; }
        /// <summary>The colour of each band, the same as in the plan viewer and its legend.</summary>
        public ColourBands Colours { get; set; }
        public int NumBands => Colours.Colours.Length;
        public Dictionary<int, List<(double x0, double y0, double x1, double y1, double z)>> Strips { get; set; }
        /// <summary>The connected areas of each band. All areas of a band go into one filled region.</summary>
        public Dictionary<int, List<BandArea>> Areas { get; set; }
        /// <summary>Elevation the outlines are drawn at (metres).</summary>
        public double Z { get; set; }
    }

    /// <summary>One connected area (cells sharing an edge) of a colour band.</summary>
    public class BandArea
    {
        /// <summary>
        /// Closed outlines in metres, first point not repeated: the outer edge counter-clockwise, holes clockwise.
        /// No outline touches itself or another one of its band.
        /// </summary>
        public List<List<Vec2>> Loops { get; } = new List<List<Vec2>>();
        /// <summary>The same area as simple rectangles, for when Revit refuses the outline.</summary>
        public List<(double x0, double y0, double x1, double y1, double z)> Rectangles { get; } =
            new List<(double x0, double y0, double x1, double y1, double z)>();
    }

    /// <summary>
    /// Pure range, grid and contour maths behind <see cref="ColourBands"/> and <see cref="PlanPicture"/>, and the outlines
    /// of the Revit <c>FilledRegionRenderer</c>. No Revit, WPF or SkiaSharp types.
    /// </summary>
    public static class HeatmapMath
    {
        /// <summary>
        /// IEC 60268-16 intelligibility category of an STI value:
        /// Bad &lt; 0.30 ≤ Poor &lt; 0.45 ≤ Fair &lt; 0.60 ≤ Good &lt; 0.75 ≤ Excellent.
        /// </summary>
        public static string StiQuality(double sti)
        {
            if (sti < 0.30) return "Bad";
            if (sti < 0.45) return "Poor";
            if (sti < 0.60) return "Fair";
            if (sti < 0.75) return "Good";
            return "Excellent";
        }

        // -------------------------------------------------------------------
        // Mode helpers
        // -------------------------------------------------------------------

        /// <summary>The quantity's name without its unit, for a legend title or a sentence.</summary>
        public static string QuantityName(VisualizationMode mode)
        {
            switch (mode)
            {
                case VisualizationMode.SPL: return "SPL";
                case VisualizationMode.SPL_A: return "A-weighted level";
                case VisualizationMode.STI: return "STI";
                case VisualizationMode.C80: return "C80";
                default: return "SPL " + OctaveBands.Labels[GetOctaveBandIndex(mode)] + " Hz";
            }
        }

        /// <summary>
        /// Maps per-band VisualizationMode values to their OctaveBands index (0-6).
        /// Returns -1 for non-band modes (SPL, SPL_A, STI, C80).
        /// </summary>
        public static int GetOctaveBandIndex(VisualizationMode mode)
        {
            switch (mode)
            {
                case VisualizationMode.SPL_125: return 0;
                case VisualizationMode.SPL_250: return 1;
                case VisualizationMode.SPL_500: return 2;
                case VisualizationMode.SPL_1k:  return 3;
                case VisualizationMode.SPL_2k:  return 4;
                case VisualizationMode.SPL_4k:  return 5;
                case VisualizationMode.SPL_8k:  return 6;
                default: return -1;
            }
        }

        /// <summary>The scalar a receiver contributes to the heatmap in the given mode.</summary>
        public static double GetValue(ReceiverResult r, VisualizationMode mode)
        {
            switch (mode)
            {
                case VisualizationMode.STI:   return r.Sti;
                case VisualizationMode.SPL_A: return r.SplDbA;
                case VisualizationMode.C80:   return r.C80Db;
                case VisualizationMode.SPL:   return r.SplDb;
                default:
                    return r.SplDbByBand[GetOctaveBandIndex(mode)];
            }
        }

        // -------------------------------------------------------------------
        // Range and grid
        // -------------------------------------------------------------------

        /// <summary>
        /// Range the colours of an area span: 2nd–98th percentile of the values,
        /// widened around the midpoint when the spread is too small to be meaningful.
        /// </summary>
        public static (double Min, double Max) ComputeViewerRange(double[] vals, VisualizationMode mode)
        {
            bool isSti = mode == VisualizationMode.STI;
            bool isC80 = mode == VisualizationMode.C80;

            var sorted = (double[])vals.Clone();
            Array.Sort(sorted);
            double min = sorted[Math.Max(0, (int)(sorted.Length * 0.02))];
            double max = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.98))];
            double minRange = isSti ? 0.05 : (isC80 ? 1.0 : 3.0);
            double halfRange = isSti ? 0.25 : (isC80 ? 5.0 : 15.0);
            if (max - min < minRange)
            {
                double mid = (min + max) * 0.5;
                min = mid - halfRange;
                max = mid + halfRange;
            }
            return (min, max);
        }

        /// <summary>
        /// Distance of the calculation points: derived from the receiver positions
        /// so it always matches the spacing the results were computed with.
        /// </summary>
        public static double ViewerGridSpacing(List<ReceiverResult> results) => EstimateGridSpacing(results);

        // ── Plan viewer: wall picking ──────────────────────────────────────

        /// <summary>Distance from (px, py) to the segment (ax, ay)–(bx, by); a zero-length segment is a point.</summary>
        public static double DistanceToSegment(double px, double py, double ax, double ay, double bx, double by)
        {
            double dx = bx - ax, dy = by - ay;
            double len2 = dx * dx + dy * dy;
            double t = len2 > 1e-18 ? ((px - ax) * dx + (py - ay) * dy) / len2 : 0.0;
            t = Math.Max(0.0, Math.Min(1.0, t));
            double cx = ax + t * dx - px, cy = ay + t * dy - py;
            return Math.Sqrt(cx * cx + cy * cy);
        }

        /// <summary>
        /// Index of the wall segment nearest to the world point (wx, wy) that lies within
        /// <paramref name="maxDist"/> (world units), or -1 when none does. Ties keep the first segment.
        /// </summary>
        public static int NearestWallSegment(IList<WallSegment2D> segments, double wx, double wy, double maxDist)
        {
            if (segments == null) return -1;
            int best = -1;
            double bestD = maxDist;
            for (int i = 0; i < segments.Count; i++)
            {
                var s = segments[i];
                if (s == null) continue;
                double d = DistanceToSegment(wx, wy, s.Start.X, s.Start.Y, s.End.X, s.End.Y);
                if (d <= bestD && (best < 0 || d < bestD)) { bestD = d; best = i; }
            }
            return best;
        }

        /// <summary>Readable name of a wall surface material ("AcousticPanel" → "Acoustic panel").</summary>
        public static string WallSurfaceLabel(WallAbsorptionPreset preset)
        {
            string name = preset.ToString();
            var sb = new System.Text.StringBuilder(name.Length + 4);
            for (int i = 0; i < name.Length; i++)
            {
                char ch = name[i];
                if (i > 0 && char.IsUpper(ch)) { sb.Append(' '); sb.Append(char.ToLowerInvariant(ch)); }
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        // ── Comparing two layouts ──────────────────────────────────────────

        /// <summary>
        /// The step of the difference map's colours and isolines. The first step is the smallest change worth looking
        /// at (1 dB, 0.03 STI), so a map without a real change stays pale; wider steps follow when the 98th percentile of
        /// the changes does not fit in <see cref="ColourBands.DifferenceSteps"/> of them.
        /// </summary>
        public static double DifferenceStep(double[] differences, VisualizationMode mode)
        {
            double[] steps = mode == VisualizationMode.STI ? new[] { Report.CriteriaEvaluator.StiStep, 0.05, 0.1, 0.2 } : new[] { Report.CriteriaEvaluator.LevelStepDb, 1.5, 2, 3, 5, 10 };
            double[] sizes = differences.Where(d => !double.IsNaN(d) && !double.IsInfinity(d)).Select(Math.Abs).OrderBy(d => d).ToArray();
            if (sizes.Length == 0) return steps[0];
            double size = sizes[Math.Min(sizes.Length - 1, (int)(sizes.Length * 0.98))];
            foreach (double s in steps)
                if (size <= s * ColourBands.DifferenceSteps) return s;
            return steps[steps.Length - 1];
        }

        /// <summary>
        /// A change with its sign: "+2.0 dB", "−0.05". Changes of a level are in dB, also for dBA.
        /// </summary>
        public static string SignedLabel(double value, VisualizationMode mode)
        {
            if (double.IsNaN(value)) return "\u2013";
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            bool sti = mode == VisualizationMode.STI;
            string number = Math.Abs(value).ToString(sti ? "0.00" : "0.0", inv);
            bool zero = number.All(ch => ch == '0' || ch == '.');
            return (zero ? "" : value < 0 ? "\u2212" : "+") + number + (sti ? "" : " dB");
        }

        /// <summary>
        /// Whether two plans of the given size are larger next to each other than above each other in a view of the given
        /// size (any units, <paramref name="gap"/> between them in the view's).
        /// </summary>
        public static bool SplitSideBySide(double planWidth, double planHeight, double viewWidth, double viewHeight, double gap)
        {
            if (planWidth <= 0 || planHeight <= 0) return viewWidth >= viewHeight;
            double beside = Math.Min((viewWidth - gap) / 2 / planWidth, viewHeight / planHeight);
            double above = Math.Min(viewWidth / planWidth, (viewHeight - gap) / 2 / planHeight);
            return beside >= above;
        }

        /// <summary>
        /// Fits a plan into a view with a legend in its top right corner: scale and the plan's centre in the view. The plan
        /// is in the middle when it clears the legend there; otherwise it goes left of the legend or below it, where it is
        /// larger. <paramref name="side"/>, <paramref name="top"/> and <paramref name="bottom"/> stay free (tools, scale bar);
        /// the legend's size is counted from the view's corner.
        /// </summary>
        public static (double Scale, double X, double Y) FitClearOfLegend(double planWidth, double planHeight,
            double viewWidth, double viewHeight, double side, double top, double bottom, double legendWidth, double legendHeight)
        {
            (double Scale, double X, double Y) Fit(double x0, double y0, double x1) =>
                (Math.Min((x1 - x0) / planWidth, (viewHeight - bottom - y0) / planHeight), (x0 + x1) / 2, (y0 + viewHeight - bottom) / 2);

            double gap = side / 2;
            var whole = Fit(side, top, viewWidth - side);
            if (whole.X + planWidth * whole.Scale / 2 <= viewWidth - legendWidth - gap || whole.Y - planHeight * whole.Scale / 2 >= legendHeight + gap)
                return whole;
            var left = Fit(side, top, viewWidth - legendWidth - gap);
            var below = Fit(side, Math.Max(top, legendHeight + gap), viewWidth - side);
            return left.Scale >= below.Scale ? left : below;
        }

        // -------------------------------------------------------------------
        // Grid
        // -------------------------------------------------------------------

        /// <summary>The receivers and their values (NaN = not shown) on the grid they were calculated on; null without results.</summary>
        public static HeatmapGrid BuildGrid(List<ReceiverResult> results, double[] vals, double spacing)
        {
            if (results.Count == 0) return null;
            if (spacing <= 0) spacing = 1.0;

            double xMin = results.Min(r => r.Position.X), xMax = results.Max(r => r.Position.X);
            double yMin = results.Min(r => r.Position.Y), yMax = results.Max(r => r.Position.Y);
            int cols = Math.Max(1, Quantise(xMax, xMin, spacing) + 1);
            int rows = Math.Max(1, Quantise(yMax, yMin, spacing) + 1);
            var grid = new HeatmapGrid
            {
                Cols = cols, Rows = rows, XMin = xMin, YMin = yMin, XMax = xMax, YMax = yMax, Spacing = spacing,
                Filled = new bool[cols * rows], Hidden = new bool[cols * rows], Values = Enumerable.Repeat(double.NaN, cols * rows).ToArray()
            };
            for (int i = 0; i < results.Count; i++)
            {
                int idx = Quantise(results[i].Position.Y, yMin, spacing) * cols + Quantise(results[i].Position.X, xMin, spacing);
                if (grid.Filled[idx]) grid.Collisions++;
                bool shown = !double.IsNaN(vals[i]) && !double.IsInfinity(vals[i]);
                grid.Filled[idx] = true;
                grid.Hidden[idx] = !shown;
                grid.Values[idx] = shown ? vals[i] : double.NaN;
            }
            return grid;
        }

        // -------------------------------------------------------------------
        // Revit FilledRegion pipeline
        // -------------------------------------------------------------------

        /// <summary>
        /// Decide the colours, each receiver's band and the merged rectangles of the Revit heatmap.
        /// Returns null when nothing is left to draw after filtering.
        /// </summary>
        public static FilledRegionPlan PlanFilledRegions(
            List<ReceiverResult> allResults,
            VisualizationMode mode,
            double? minSplThreshold)
        {
            var results = allResults;
            int octaveBandIdx = GetOctaveBandIndex(mode);
            bool isPerBand = octaveBandIdx >= 0;

            // Filter out points below the minimum SPL threshold
            // (a level in dB SPL: in dBA mode it hides the same receivers but doesn't set the dBA range)
            if ((mode == VisualizationMode.SPL || mode == VisualizationMode.SPL_A) && minSplThreshold.HasValue)
                results = results.Where(r => r.SplDb >= minSplThreshold.Value).ToList();

            // For per-band modes, filter out results without band data
            if (isPerBand)
                results = results.Where(r =>
                    r.SplDbByBand != null && r.SplDbByBand.Length > octaveBandIdx).ToList();

            if (results.Count == 0)
                return null;

            double gridSpacingM = EstimateGridSpacing(results);
            double halfM = gridSpacingM * 0.5;

            // The same colours as in the plan viewer: from all of the area's results, whatever the threshold hides
            ColourBands colours = ColourBands.Of(mode, PlanPicture.ValuesOf(allResults, mode));
            int[] bandIndex = results.Select(r => colours.BandOf(GetValue(r, mode))).ToArray();
            int numBands = colours.Colours.Length;

            // Stable grid origin for consistent quantisation across all bands
            double originX = results.Min(r => r.Position.X);
            double originY = results.Min(r => r.Position.Y);

            // Simple rectangles: what the renderer falls back to if Revit refuses an outline
            var strips = BuildRowStrips(results, bandIndex, originX, originY,
                gridSpacingM, halfM, numBands);
            MergeStripsVertically(strips, numBands);

            return new FilledRegionPlan
            {
                Results = results,
                BandIndex = bandIndex,
                GridSpacingM = gridSpacingM,
                Colours = colours,
                Strips = strips,
                Areas = BuildBandAreas(results, bandIndex, strips, originX, originY, gridSpacingM, numBands),
                Z = results[0].Position.Z
            };
        }

        /// <summary>
        /// Build row-strip rectangles: for each grid row, merge consecutive
        /// same-band cells into a single rectangle. Returns strips grouped by band.
        /// Each strip is (x0, y0, x1, y1, z) in metres — ready for CurveLoop.
        /// </summary>
        public static Dictionary<int, List<(double x0, double y0, double x1, double y1, double z)>>
            BuildRowStrips(
                List<ReceiverResult> results,
                int[] bandIndex,
                double originX, double originY,
                double gridSpacingM, double halfM,
                int numBands)
        {
            // Map each receiver to (col, row, band, z)
            var cellMap = new Dictionary<(int col, int row), (int band, double z)>(results.Count);

            for (int i = 0; i < results.Count; i++)
            {
                ReceiverResult r = results[i];
                int col = Quantise(r.Position.X, originX, gridSpacingM);
                int row = Quantise(r.Position.Y, originY, gridSpacingM);
                cellMap[(col, row)] = (bandIndex[i], r.Position.Z);
            }

            // Group cells by row
            var byRow = new SortedDictionary<int, SortedDictionary<int, (int band, double z)>>();
            foreach (var kv in cellMap)
            {
                int row = kv.Key.row;
                int col = kv.Key.col;
                if (!byRow.TryGetValue(row, out var rowCells))
                {
                    rowCells = new SortedDictionary<int, (int band, double z)>();
                    byRow[row] = rowCells;
                }
                rowCells[col] = kv.Value;
            }

            // Scan each row: merge consecutive same-band columns into strips
            var strips = new Dictionary<int, List<(double x0, double y0, double x1, double y1, double z)>>();
            for (int b = 0; b < numBands; b++)
                strips[b] = new List<(double, double, double, double, double)>();

            foreach (var rowKv in byRow)
            {
                int row = rowKv.Key;
                double yCenter = originY + row * gridSpacingM;
                double y0 = yCenter - halfM;
                double y1 = yCenter + halfM;

                var cols = rowKv.Value;
                int runBand = -1;
                int runStartCol = 0;
                int runEndCol = 0;
                double runZ = 0;
                bool inRun = false;

                foreach (var colKv in cols)
                {
                    int col = colKv.Key;
                    int band = colKv.Value.band;
                    double z = colKv.Value.z;

                    if (inRun && band == runBand && col == runEndCol + 1)
                    {
                        // Extend current run
                        runEndCol = col;
                    }
                    else
                    {
                        // Flush previous run
                        if (inRun)
                        {
                            double x0 = originX + runStartCol * gridSpacingM - halfM;
                            double x1 = originX + runEndCol * gridSpacingM + halfM;
                            strips[runBand].Add((x0, y0, x1, y1, runZ));
                        }

                        // Start new run
                        runBand = band;
                        runStartCol = col;
                        runEndCol = col;
                        runZ = z;
                        inRun = true;
                    }
                }

                // Flush final run
                if (inRun)
                {
                    double x0 = originX + runStartCol * gridSpacingM - halfM;
                    double x1 = originX + runEndCol * gridSpacingM + halfM;
                    strips[runBand].Add((x0, y0, x1, y1, runZ));
                }
            }

            return strips;
        }

        /// <summary>
        /// Second pass over row-strips: merge vertically adjacent strips that share
        /// the same x0 and x1 into taller rectangles. Reduces element count
        /// roughly 5–10× compared to row-strips alone while keeping all regions
        /// as simple rectangles (no complex boundary extraction).
        /// </summary>
        public static void MergeStripsVertically(
            Dictionary<int, List<(double x0, double y0, double x1, double y1, double z)>> strips,
            int numBands)
        {
            const double eps = 1e-6;

            for (int b = 0; b < numBands; b++)
            {
                if (!strips.ContainsKey(b) || strips[b].Count <= 1) continue;

                // Sort by x0, x1, then y0 so vertically stackable strips are adjacent
                strips[b].Sort((a, c) =>
                {
                    int cmpX0 = a.x0.CompareTo(c.x0);
                    if (cmpX0 != 0) return cmpX0;
                    int cmpX1 = a.x1.CompareTo(c.x1);
                    if (cmpX1 != 0) return cmpX1;
                    return a.y0.CompareTo(c.y0);
                });

                var merged = new List<(double x0, double y0, double x1, double y1, double z)>();
                var list = strips[b];

                var cur = list[0];
                for (int i = 1; i < list.Count; i++)
                {
                    var next = list[i];

                    // Same column span and vertically touching?
                    if (Math.Abs(cur.x0 - next.x0) < eps &&
                        Math.Abs(cur.x1 - next.x1) < eps &&
                        Math.Abs(cur.y1 - next.y0) < eps)
                    {
                        // Extend current strip downward (merge)
                        cur = (cur.x0, cur.y0, cur.x1, next.y1, cur.z);
                    }
                    else
                    {
                        merged.Add(cur);
                        cur = next;
                    }
                }
                merged.Add(cur);

                strips[b] = merged;
            }
        }

        /// <summary>How far two outline corners that meet in one point are cut back (metres).</summary>
        public const double CornerCutM = 0.005;

        /// <summary>
        /// Outlines of the connected areas of each band, so a whole band fits in one filled region. Where two cells of a
        /// band meet only at a corner, both corners are cut by <see cref="CornerCutM"/>: Revit does not accept
        /// outlines that touch.
        /// </summary>
        public static Dictionary<int, List<BandArea>> BuildBandAreas(
            List<ReceiverResult> results, int[] bandIndex,
            Dictionary<int, List<(double x0, double y0, double x1, double y1, double z)>> rectangles,
            double originX, double originY, double gridSpacingM, int numBands)
        {
            var bandOf = new Dictionary<(int c, int r), int>(results.Count);
            for (int i = 0; i < results.Count; i++)
                bandOf[(Quantise(results[i].Position.X, originX, gridSpacingM),
                        Quantise(results[i].Position.Y, originY, gridSpacingM))] = bandIndex[i];

            var areas = new Dictionary<int, List<BandArea>>();
            for (int b = 0; b < numBands; b++) areas[b] = new List<BandArea>();

            // Connected cells (4 neighbours) of the same band
            var areaOf = new Dictionary<(int c, int r), BandArea>(bandOf.Count);
            var queue = new Queue<(int c, int r)>();
            foreach (var kv in bandOf)
            {
                if (areaOf.ContainsKey(kv.Key)) continue;
                var area = new BandArea();
                areas[kv.Value].Add(area);
                areaOf[kv.Key] = area;
                queue.Enqueue(kv.Key);
                while (queue.Count > 0)
                {
                    var (c, r) = queue.Dequeue();
                    for (int d = 0; d < 4; d++)
                    {
                        var next = (c + StepX[d], r + StepY[d]);
                        if (areaOf.ContainsKey(next) || !bandOf.TryGetValue(next, out int nb) || nb != kv.Value) continue;
                        areaOf[next] = area;
                        queue.Enqueue(next);
                    }
                }
            }

            foreach (var kv in rectangles)
                foreach (var rect in kv.Value)
                    areaOf[(Quantise(rect.x0 + gridSpacingM * 0.5, originX, gridSpacingM),
                            Quantise(rect.y0 + gridSpacingM * 0.5, originY, gridSpacingM))].Rectangles.Add(rect);

            // Follow the edges with the band on the left. An edge is its start corner and direction (0 = +X, 1 = +Y,
            // 2 = -X, 3 = -Y); corner (c, r) is the lower left corner of cell (c, r).
            bool Filled(int c, int r, int band) => bandOf.TryGetValue((c, r), out int b) && b == band;
            bool IsEdge(int c, int r, int d, int band)
            {
                switch (d)
                {
                    case 0: return Filled(c, r, band) && !Filled(c, r - 1, band);
                    case 1: return Filled(c - 1, r, band) && !Filled(c, r, band);
                    case 2: return Filled(c - 1, r - 1, band) && !Filled(c - 1, r, band);
                    default: return Filled(c, r - 1, band) && !Filled(c - 1, r - 1, band);
                }
            }

            double cut = Math.Min(CornerCutM, gridSpacingM * 0.1);
            var used = new HashSet<(int c, int r, int d)>();
            foreach (var cell in bandOf)
            {
                int band = cell.Value;
                for (int side = 0; side < 4; side++)
                {
                    // Start corner of the cell's bottom, right, top and left side
                    int c = cell.Key.c + (side == 1 || side == 2 ? 1 : 0);
                    int r = cell.Key.r + (side >= 2 ? 1 : 0);
                    int d = side;
                    if (!IsEdge(c, r, d, band) || used.Contains((c, r, d))) continue;

                    var loop = new List<Vec2>();
                    while (used.Add((c, r, d)))
                    {
                        c += StepX[d];
                        r += StepY[d];
                        // Left turn first: at a corner shared by two diagonal cells this stays on the same cell
                        int left = (d + 1) % 4, right = (d + 3) % 4;
                        int turn = IsEdge(c, r, left, band) ? left : IsEdge(c, r, d, band) ? d : right;
                        double x = originX + (c - 0.5) * gridSpacingM, y = originY + (r - 0.5) * gridSpacingM;
                        if (turn == left && IsEdge(c, r, right, band))
                        {
                            loop.Add(new Vec2(x - StepX[d] * cut, y - StepY[d] * cut));
                            loop.Add(new Vec2(x + StepX[turn] * cut, y + StepY[turn] * cut));
                        }
                        else if (turn != d)
                            loop.Add(new Vec2(x, y));
                        d = turn;
                    }
                    areaOf[cell.Key].Loops.Add(loop);
                }
            }
            return areas;
        }

        private static readonly int[] StepX = { 1, 0, -1, 0 };
        private static readonly int[] StepY = { 0, 1, 0, -1 };

        // -------------------------------------------------------------------
        // Contour lines
        // -------------------------------------------------------------------

        /// <summary>The grid with <paramref name="cells"/> empty cells added on every side (room to grow into).</summary>
        public static HeatmapGrid Pad(HeatmapGrid grid, int cells)
        {
            int cols = grid.Cols + 2 * cells, rows = grid.Rows + 2 * cells;
            var g = new HeatmapGrid
            {
                Cols = cols, Rows = rows, Spacing = grid.Spacing,
                XMin = grid.XMin - cells * grid.Spacing, YMin = grid.YMin - cells * grid.Spacing,
                XMax = grid.XMax + cells * grid.Spacing, YMax = grid.YMax + cells * grid.Spacing,
                Filled = new bool[cols * rows], Hidden = new bool[cols * rows], Values = new double[cols * rows],
                Collisions = grid.Collisions
            };
            for (int i = 0; i < g.Values.Length; i++) g.Values[i] = double.NaN;
            for (int r = 0; r < grid.Rows; r++)
                for (int c = 0; c < grid.Cols; c++)
                {
                    int from = r * grid.Cols + c, to = (r + cells) * cols + c + cells;
                    g.Filled[to] = grid.Filled[from];
                    g.Hidden[to] = grid.Hidden[from];
                    g.Values[to] = grid.Values[from];
                }
            return g;
        }

        /// <summary>Contour lines at one level: see <see cref="Contours"/>.</summary>
        public static List<List<Vec2>> Contour(HeatmapGrid grid, double level) => Contours(grid, new[] { level }, null)[0];

        /// <summary>
        /// Contour lines of <see cref="HeatmapGrid.Values"/> at each of <paramref name="levels"/> (ascending) by marching
        /// squares over the cells whose four corners have a value (no line crosses a gap in the grid) and that are not in
        /// <paramref name="skip"/> (by their lower left corner; null = none). Segments are joined into polylines in world
        /// coordinates (metres); closed contours repeat their first point at the end.
        /// </summary>
        public static List<List<List<Vec2>>> Contours(HeatmapGrid grid, IList<double> levels, bool[] skip)
        {
            var segments = levels.Select(l => new List<(Vec2 A, Vec2 B)>()).ToList();
            if (grid?.Values == null || levels.Count == 0) return segments.Select(x => new List<List<Vec2>>()).ToList();
            int cols = grid.Cols, rows = grid.Rows;
            double sp = grid.Spacing;
            double[] values = grid.Values;
            Vec2 Cross(double level, int c0, int r0, double v0, int c1, int r1, double v1)
            {
                double t = Math.Abs(v1 - v0) < 1e-12 ? 0.5 : (level - v0) / (v1 - v0);
                t = t < 0 ? 0 : t > 1 ? 1 : t;
                return new Vec2(grid.XMin + (c0 + (c1 - c0) * t) * sp, grid.YMin + (r0 + (r1 - r0) * t) * sp);
            }

            for (int r = 0; r + 1 < rows; r++)
            {
                for (int c = 0; c + 1 < cols; c++)
                {
                    int i = r * cols + c;
                    double v00 = values[i], v10 = values[i + 1], v11 = values[i + cols + 1], v01 = values[i + cols];
                    if (double.IsNaN(v00) || double.IsNaN(v10) || double.IsNaN(v11) || double.IsNaN(v01)) continue;
                    double low = Math.Min(Math.Min(v00, v10), Math.Min(v11, v01)), high = Math.Max(Math.Max(v00, v10), Math.Max(v11, v01));
                    if (high < levels[0] || low >= levels[levels.Count - 1] || (skip != null && skip[i])) continue;
                    for (int k = 0; k < levels.Count; k++)
                    {
                        double level = levels[k];
                        if (level > high) break;
                        if (level <= low) continue;
                        int code = (v00 >= level ? 1 : 0) | (v10 >= level ? 2 : 0) | (v11 >= level ? 4 : 0) | (v01 >= level ? 8 : 0);
                        // Edge crossings: bottom (00-10), right (10-11), top (01-11), left (00-01)
                        Vec2 bottom = Cross(level, c, r, v00, c + 1, r, v10);
                        Vec2 right = Cross(level, c + 1, r, v10, c + 1, r + 1, v11);
                        Vec2 top = Cross(level, c, r + 1, v01, c + 1, r + 1, v11);
                        Vec2 left = Cross(level, c, r, v00, c, r + 1, v01);
                        bool centreHigh = (v00 + v10 + v11 + v01) * 0.25 >= level;
                        List<(Vec2, Vec2)> to = segments[k];
                        switch (code)
                        {
                            case 1: case 14: to.Add((left, bottom)); break;
                            case 2: case 13: to.Add((bottom, right)); break;
                            case 3: case 12: to.Add((left, right)); break;
                            case 4: case 11: to.Add((right, top)); break;
                            case 6: case 9: to.Add((bottom, top)); break;
                            case 7: case 8: to.Add((left, top)); break;
                            case 5:   // 00 and 11 high
                                if (centreHigh) { to.Add((left, top)); to.Add((bottom, right)); }
                                else { to.Add((left, bottom)); to.Add((right, top)); }
                                break;
                            case 10:  // 10 and 01 high
                                if (centreHigh) { to.Add((left, bottom)); to.Add((right, top)); }
                                else { to.Add((left, top)); to.Add((bottom, right)); }
                                break;
                        }
                    }
                }
            }
            return segments.Select(s => JoinSegments(s, sp * 1e-6)).ToList();
        }

        /// <summary>Joins segments that share end points (within <paramref name="tol"/>) into polylines.</summary>
        public static List<List<Vec2>> JoinSegments(List<(Vec2 A, Vec2 B)> segments, double tol)
        {
            double q = tol > 0 ? 1.0 / tol : 1e6;
            (long, long) Key(Vec2 p) => ((long)Math.Round(p.X * q), (long)Math.Round(p.Y * q));
            var ends = new Dictionary<(long, long), List<int>>();
            for (int i = 0; i < segments.Count; i++)
            {
                foreach (Vec2 p in new[] { segments[i].A, segments[i].B })
                {
                    var k = Key(p);
                    if (!ends.TryGetValue(k, out List<int> l)) ends[k] = l = new List<int>();
                    l.Add(i);
                }
            }
            var used = new bool[segments.Count];
            var lines = new List<List<Vec2>>();
            for (int i = 0; i < segments.Count; i++)
            {
                if (used[i]) continue;
                used[i] = true;
                var line = new LinkedList<Vec2>();
                line.AddLast(segments[i].A);
                line.AddLast(segments[i].B);
                // Grow at the end, then at the start
                for (int pass = 0; pass < 2; pass++)
                {
                    while (true)
                    {
                        Vec2 tip = pass == 0 ? line.Last.Value : line.First.Value;
                        int next = -1;
                        foreach (int j in ends[Key(tip)])
                            if (!used[j]) { next = j; break; }
                        if (next < 0) break;
                        used[next] = true;
                        Vec2 other = Key(segments[next].A).Equals(Key(tip)) ? segments[next].B : segments[next].A;
                        if (pass == 0) line.AddLast(other); else line.AddFirst(other);
                    }
                }
                lines.Add(line.ToList());
            }
            return lines;
        }

        // -------------------------------------------------------------------
        // Misc utilities
        // -------------------------------------------------------------------

        public static int Quantise(double value, double origin, double spacing)
            => (int)Math.Round((value - origin) / spacing);

        public static double EstimateGridSpacing(List<ReceiverResult> results)
        {
            if (results.Count < 2) return 1.0;

            var sorted = results
                .OrderBy(r => r.Position.X)
                .ThenBy(r => r.Position.Y)
                .ToList();

            double minDelta = double.MaxValue;
            int limit = Math.Min(sorted.Count, 500);

            for (int i = 1; i < limit; i++)
            {
                double dx = Math.Abs(sorted[i].Position.X - sorted[i - 1].Position.X);
                double dy = Math.Abs(sorted[i].Position.Y - sorted[i - 1].Position.Y);
                double d = Math.Max(dx, dy);
                if (d > 1e-4 && d < minDelta)
                    minDelta = d;
            }

            return minDelta < double.MaxValue ? minDelta : 1.0;
        }
    }
}
