using System;
using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.Report;
using SoundCalcs.UI.ViewModels;

namespace SoundCalcs.Visualization
{
    /// <summary>The part of a surface with at least a value, filled over the lower ones.</summary>
    public sealed class PlanBand
    {
        public double Level { get; internal set; }
        public Rgba Colour { get; internal set; }
        /// <summary>Closed outlines (even-odd). They run past the surface, so it has to be clipped to <see cref="PlanSurface.Rings"/>.</summary>
        public List<List<Vec2>> Rings { get; internal set; }
    }

    /// <summary>The result of one room as drawn on a plan: its colours, isolines and values.</summary>
    public sealed class PlanSurface
    {
        /// <summary>The room's index in the job; -1 for points in no room.</summary>
        public int Room { get; internal set; }
        /// <summary>The room's outline and holes (even-odd), or the squares of the grid for points in no room.</summary>
        public List<List<Vec2>> Rings { get; internal set; }
        /// <summary>Whether <see cref="Rings"/> is an outline to be drawn; otherwise it is only the squares of the grid.</summary>
        public bool HasOutline { get; internal set; }
        /// <summary>Squares inside that have no result near them (even-odd); nothing is drawn there.</summary>
        public List<List<Vec2>> Gaps { get; internal set; } = new List<List<Vec2>>();
        /// <summary>Lowest and highest calculated value.</summary>
        public double Min { get; internal set; }
        public double Max { get; internal set; }
        /// <summary>The colour under all <see cref="Bands"/>.</summary>
        public Rgba Lowest { get; internal set; }
        public List<PlanBand> Bands { get; internal set; } = new List<PlanBand>();
        public List<FigureIsoline> Lines { get; internal set; } = new List<FigureIsoline>();
        /// <summary>The calculated values at their points.</summary>
        public List<FigureValue> Values { get; internal set; } = new List<FigureValue>();
        /// <summary>Distance of the calculation points, metres.</summary>
        public double Spacing { get; internal set; }

        /// <summary>The room's name; empty for points in no room.</summary>
        public string Name { get; internal set; } = "";
        /// <summary>"0.52 – 0.61", or what the room needs in a picture of the criteria.</summary>
        public List<string> Notes { get; internal set; } = new List<string>();
        /// <summary>Set in a picture of the criteria.</summary>
        public RoomOutcome? Outcome { get; internal set; }
        /// <summary>Where the name can go, best place first.</summary>
        public List<Vec2> NameAt { get; internal set; } = new List<Vec2>();

        /// <summary>The calculated values on a finer grid, carried on past the edge so colours and lines reach it.</summary>
        internal HeatmapGrid Fine;

        public bool Contains(Vec2 p) => PlanPicture.Inside(Rings, p) && !PlanPicture.Inside(Gaps, p);

        /// <summary>The colour the plan has at a point of the surface.</summary>
        public Rgba ColourAt(Vec2 p)
        {
            Rgba c = Lowest;
            foreach (PlanBand b in Bands) if (PlanPicture.Inside(b.Rings, p)) c = b.Colour;
            return c;
        }

        /// <summary>The value at a point of the surface as it is drawn.</summary>
        public double ValueAt(Vec2 p)
        {
            HeatmapGrid g = Fine;
            double x = Math.Max(0, Math.Min(g.Cols - 1, (p.X - g.XMin) / g.Spacing)), y = Math.Max(0, Math.Min(g.Rows - 1, (p.Y - g.YMin) / g.Spacing));
            int c = Math.Min(g.Cols - 2, (int)x), r = Math.Min(g.Rows - 2, (int)y);
            double fx = x - c, fy = y - r;
            int i = r * g.Cols + c;
            return (g.Values[i] * (1 - fx) + g.Values[i + 1] * fx) * (1 - fy) + (g.Values[i + g.Cols] * (1 - fx) + g.Values[i + g.Cols + 1] * fx) * fy;
        }
    }

    /// <summary>
    /// A result as it is drawn on a plan, for the plan viewer, the Revit view, the report and the harness. Every room has a
    /// surface of its own that ends at its walls, its colours change in steps exactly where an isoline of that value is, and
    /// the edges are lines, not pixels, so the picture is as sharp at any zoom.
    /// <para>
    /// Between two calculation points the values follow a curve that goes through both and never beyond them, so the picture
    /// shows no loud or quiet spot that was not calculated. Where a wall stands between two points the values jump there
    /// instead of blending through it, and nothing is drawn more than two grid steps from a point.
    /// </para>
    /// Drawn by <c>PlanPainter</c>; no Revit, WPF or SkiaSharp types.
    /// </summary>
    public sealed class PlanPicture
    {
        /// <summary>Cells of the finer grid of all rooms together, at most: a floor of 4800 points takes about 0.2 s to make and 15 ms to draw.</summary>
        const int MostFineCells = 1500000;

        public VisualizationMode Mode { get; private set; }
        public ColourBands Colours { get; private set; }
        public List<PlanSurface> Surfaces { get; } = new List<PlanSurface>();
        /// <summary>"STI", "dBA", "Criteria": the head of the legend.</summary>
        public string Title { get; private set; } = "";
        /// <summary>Distance of the calculation points, metres; 0 without results.</summary>
        public double Spacing { get; private set; }
        /// <summary>The colours that are in the picture, highest first.</summary>
        public List<LegendEntry> Legend { get; private set; } = new List<LegendEntry>();
        public bool IsCriteria { get; private set; }

        /// <summary>The isolines of all rooms by value, for a caption.</summary>
        public List<FigureIsoline> Isolines() => Surfaces.SelectMany(s => s.Lines).GroupBy(l => l.Label).Select(g => new FigureIsoline
            { Level = g.First().Level, Label = g.Key, IsStrong = g.First().IsStrong, Lines = g.SelectMany(l => l.Lines).ToList() }).OrderBy(l => l.Level).ToList();

        // ------------------------------------------------------------------ results

        /// <summary>
        /// The picture of a result, of all rooms or of one (<paramref name="room"/>, -1 for the points in none).
        /// <paramref name="input"/> (null = unknown) gives the walls that values do not blend through. Colours are those of
        /// the whole area either way. Points below <paramref name="minSpl"/> (dB SPL) are left out of a picture of levels.
        /// </summary>
        public static PlanPicture Of(AcousticJobInput input, AcousticJobOutput output, VisualizationMode mode, int? room = null, double? minSpl = null, ReportText text = null) =>
            Of(input, output, mode, room, minSpl, text ?? new ReportText(ReportLanguage.English), ColourBands.Of(mode, ValuesOf(output?.Results, mode)));

        static PlanPicture Of(AcousticJobInput input, AcousticJobOutput output, VisualizationMode mode, int? room, double? minSpl, ReportText text, ColourBands colours)
        {
            double[] values = ValuesOf(output?.Results, mode);
            bool hides = minSpl.HasValue && (mode == VisualizationMode.SPL || mode == VisualizationMode.SPL_A);
            double[] shown = hides ? values.Select((v, i) => output.Results[i].SplDb >= minSpl.Value ? v : double.NaN).ToArray() : values;
            var p = new PlanPicture { Mode = mode, Colours = colours, Title = ReportText.ModeShort(mode) };
            p.Add(input, output, shown, p.Colours, room, v => ReportText.Format(mode, v), text);
            foreach (PlanSurface s in p.Surfaces)
            {
                string low = ReportText.Format(mode, s.Min), high = ReportText.Format(mode, s.Max);
                s.Notes.Add(low == high ? low : low + " – " + high);
            }
            p.Paint(s => p.Colours);
            p.Legend = LegendOf(p.Colours, p.Surfaces, mode, text);
            return p;
        }

        static List<LegendEntry> LegendOf(ColourBands colours, IEnumerable<PlanSurface> surfaces, VisualizationMode mode, ReportText text) =>
            colours.Legend(surfaces.SelectMany(s => s.Values).Where(v => v.Text.Length > 0).Select(v => v.Value),
                mode == VisualizationMode.STI ? text.StiCategory : (Func<double, string>)null);

        /// <summary>A result's values; NaN for a point without one (octave bands missing in an old file).</summary>
        public static double[] ValuesOf(IEnumerable<ReceiverResult> results, VisualizationMode mode)
        {
            int band = HeatmapMath.GetOctaveBandIndex(mode);
            return (results ?? Enumerable.Empty<ReceiverResult>()).Select(r =>
                band >= 0 && (r.SplDbByBand == null || r.SplDbByBand.Length <= band) ? double.NaN : HeatmapMath.GetValue(r, mode)).ToArray();
        }

        // ------------------------------------------------------------------ two layouts

        /// <summary>Both layouts of a comparison in the same colours, with one legend for the two.</summary>
        public static (PlanPicture This, PlanPicture Other) SideBySide(AcousticJobInput input, AreaComparison c, VisualizationMode mode, double? minSpl = null, ReportText text = null)
        {
            text = text ?? new ReportText(ReportLanguage.English);
            ColourBands colours = ColourBands.Of(mode, ValuesOf(c.Output.Results, mode).Concat(ValuesOf(c.OtherOutput.Results, mode)));
            PlanPicture now = Of(input, c.Output, mode, null, minSpl, text, colours), other = Of(c.OtherInput, c.OtherOutput, mode, null, minSpl, text, colours);
            now.Legend = other.Legend = LegendOf(colours, now.Surfaces.Concat(other.Surfaces), mode, text);
            return (now, other);
        }

        /// <summary>Which rooms meet the criteria in each layout of a comparison, with one legend for the two.</summary>
        public static (PlanPicture This, PlanPicture Other) CriteriaSideBySide(AcousticJobInput input, AreaComparison c, List<RoomAssessment> rooms, ReportCriteria criteria, ReportText text = null)
        {
            text = text ?? new ReportText(ReportLanguage.English);
            PlanPicture now = OfCriteria(input, c.Output, rooms, criteria, text),
                other = OfCriteria(c.OtherInput, c.OtherOutput, CriteriaEvaluator.AssessRooms(c.OtherInput, c.OtherOutput, criteria ?? new ReportCriteria(), text), criteria, text);
            now.Legend = other.Legend = CriteriaLegend(now.Surfaces.Concat(other.Surfaces).ToList(), text);
            return (now, other);
        }

        /// <summary>
        /// What changed from the other layout to this one, at this one's points; nothing is drawn where the other has no value.
        /// </summary>
        public static PlanPicture OfDifference(AcousticJobInput input, AreaComparison c, VisualizationMode mode, ReportText text = null)
        {
            text = text ?? new ReportText(ReportLanguage.English);
            double[] differences = c.Differences(mode);
            var p = new PlanPicture { Mode = mode, Colours = ColourBands.OfDifference(mode, differences), Title = text.Change + ", " + ReportText.ModeShort(mode) };
            string Signed(double v) => HeatmapMath.SignedLabel(v, mode).Replace(" dB", "");
            p.Add(input, c.Output, differences, p.Colours, null, Signed, text);
            foreach (PlanSurface s in p.Surfaces)
            {
                string low = Signed(s.Min), high = HeatmapMath.SignedLabel(s.Max, mode);
                s.Notes.Add(low == Signed(s.Max) ? high : low + text.To + high);
            }
            p.Paint(s => p.Colours);
            // Also grey, so it is said what counts as no change
            p.Legend = p.Colours.Legend(p.Surfaces.SelectMany(s => s.Values).Select(v => v.Value).Concat(new[] { 0.0 }));
            return p;
        }

        // ------------------------------------------------------------------ criteria

        /// <summary>Colours of the picture of the criteria: rooms that meet them, rooms that do not, rooms not judged.</summary>
        public static readonly Rgba PassColour = new Rgba(0xB5, 0xDF, 0xB0), FailColour = new Rgba(0xF8, 0xCF, 0xC8), NotAssessedColour = new Rgba(0xDD, 0xDF, 0xE3);
        /// <summary>The part of a room whose points miss a limit: in a room that fails, and in one that passes because some points may.</summary>
        public static readonly Rgba MissColour = new Rgba(0xE4, 0x5B, 0x4B), AllowedMissColour = new Rgba(0xF6, 0xC8, 0x5F);

        /// <summary>
        /// Whether each room meets the project's criteria (<paramref name="rooms"/>, judged by <see cref="CriteriaEvaluator"/>),
        /// with the part of the room where points miss a limit marked.
        /// </summary>
        public static PlanPicture OfCriteria(AcousticJobInput input, AcousticJobOutput output, List<RoomAssessment> rooms, ReportCriteria criteria, ReportText text = null)
        {
            text = text ?? new ReportText(ReportLanguage.English);
            ReportCriteria c = criteria ?? new ReportCriteria();
            var byRoom = rooms.ToDictionary(r => r.Room.RoomIndex);
            var values = new double[output.Results.Count];
            for (int i = 0; i < values.Length; i++)
            {
                byRoom.TryGetValue(RoomStatisticsCalculator.RoomOf(output.Results[i], output.Rooms), out RoomAssessment a);
                values[i] = a == null || a.Outcome == RoomOutcome.NotAssessed ? 1 : CriteriaEvaluator.Margin(output.Results[i], a.Room, c);
            }
            ColourBands Bands(RoomOutcome? o) => ColourBands.Custom(new[] { 0.0 },
                o == RoomOutcome.Fail ? new[] { MissColour, FailColour } : o == RoomOutcome.Pass ? new[] { AllowedMissColour, PassColour } : new[] { NotAssessedColour, NotAssessedColour });

            var p = new PlanPicture { IsCriteria = true, Title = text.CriteriaPicture, Colours = Bands(RoomOutcome.Fail) };
            p.Add(input, output, values, p.Colours, null, v => "", text);
            foreach (PlanSurface s in p.Surfaces)
            {
                byRoom.TryGetValue(s.Room, out RoomAssessment a);
                s.Outcome = a?.Outcome ?? RoomOutcome.NotAssessed;
                if (s.Name.Length == 0) s.Name = a?.Room.Name ?? "";
                s.Notes.Add(CriteriaEvaluator.OutcomeText(s.Outcome.Value, text));
                if (a != null && s.Outcome == RoomOutcome.Fail)
                    s.Notes.AddRange(a.Results.Where(r => !r.Passed).Select(r => string.Format(text.NeedsFormat, r.ShortName, r.Value, r.Target)));
            }
            p.Paint(s => Bands(s.Outcome));
            p.Legend = CriteriaLegend(p.Surfaces, text);
            return p;
        }

        static List<LegendEntry> CriteriaLegend(List<PlanSurface> surfaces, ReportText text)
        {
            var legend = new List<LegendEntry>();
            void Entry(Rgba colour, string label, bool on) { if (on) legend.Add(new LegendEntry { Color = colour, Label = label }); }
            bool Has(RoomOutcome o) => surfaces.Any(s => s.Outcome == o);
            Entry(PassColour, text.LegendPass, Has(RoomOutcome.Pass));
            Entry(AllowedMissColour, text.LegendAllowedMiss, surfaces.Any(s => s.Outcome == RoomOutcome.Pass && s.Min < 0));
            Entry(FailColour, text.LegendFail, Has(RoomOutcome.Fail));
            Entry(MissColour, text.LegendMiss, surfaces.Any(s => s.Outcome == RoomOutcome.Fail && s.Min < 0));
            Entry(NotAssessedColour, text.LegendNotAssessed, Has(RoomOutcome.NotAssessed));
            return legend;
        }

        // ------------------------------------------------------------------ the rooms

        void Add(AcousticJobInput input, AcousticJobOutput output, double[] values, ColourBands colours, int? only, Func<double, string> valueText, ReportText text)
        {
            if (output?.Results == null || output.Results.Count == 0) return;
            Spacing = HeatmapMath.ViewerGridSpacing(output.Results);
            List<RoomPolygon> rooms = output.Rooms ?? new List<RoomPolygon>();
            List<PlanWall> walls = PlanWall.Partitions(input?.Walls);
            int k = (int)Math.Max(1, Math.Min(12, Math.Min(Math.Ceiling(Spacing / 0.04), Math.Floor(Math.Sqrt(MostFineCells / (double)output.Results.Count)))));
            var byRoom = Enumerable.Range(0, values.Length).GroupBy(i => RoomStatisticsCalculator.RoomOf(output.Results[i], rooms)).Where(g => !only.HasValue || g.Key == only.Value)
                .OrderBy(g => g.Key < 0 ? int.MaxValue : g.Key).ToList();
            Surfaces.AddRange(byRoom.AsParallel().AsOrdered().Select(g =>
            {
                RoomPolygon room = g.Key >= 0 ? rooms[g.Key] : null;
                PlanSurface s = Surface(room, output, g.ToList(), values, Spacing, k, walls, colours, valueText);
                if (s == null) return null;
                s.Room = g.Key;
                if (room != null)
                {
                    s.Name = PlanFigureBuilder.RoomDisplayName(room.Name, text);
                    s.NameAt.Add(PlanFigureBuilder.LabelPoint(room, output, g.Key));
                    s.NameAt.AddRange(room.InteriorPoints(6));
                }
                return s;
            }).Where(s => s != null));
        }

        static PlanSurface Surface(RoomPolygon room, AcousticJobOutput output, List<int> mine, double[] values, double spacing, int k, List<PlanWall> walls, ColourBands colours, Func<double, string> valueText)
        {
            List<int> finite = mine.Where(i => !double.IsNaN(values[i]) && !double.IsInfinity(values[i])).ToList();
            if (finite.Count == 0) return null;
            HeatmapGrid grid = HeatmapMath.BuildGrid(mine.Select(i => output.Results[i]).ToList(), mine.Select(i => values[i]).ToArray(), spacing);
            var s = new PlanSurface { Min = finite.Min(i => values[i]), Max = finite.Max(i => values[i]), Spacing = spacing };

            s.HasOutline = room != null && room.Vertices.Count >= 3;
            if (s.HasOutline) s.Rings = room.Rings().Where(r => r.Count >= 3).Select(r => r.ToList()).ToList();
            else s.Rings = Squares(grid, i => grid.Filled[i]);

            // Far enough past the last points that the edge of the surface is inside
            double left = s.Rings.Min(q => q.Min(v => v.X)), right = s.Rings.Max(q => q.Max(v => v.X)), low = s.Rings.Min(q => q.Min(v => v.Y)), high = s.Rings.Max(q => q.Max(v => v.Y));
            double most = new[] { grid.XMin - left, right - grid.XMax, grid.YMin - low, high - grid.YMax, 0 }.Max();
            HeatmapGrid padded = HeatmapMath.Pad(grid, (int)Math.Ceiling(most / spacing) + 1);
            bool[] calculated = padded.Values.Select(v => !double.IsNaN(v)).ToArray();
            s.Gaps = Squares(padded, i => !IsNear(padded, calculated, i));

            List<PlanWall> between = walls.Where(w => Math.Max(w.A.X, w.B.X) > left && Math.Min(w.A.X, w.B.X) < right && Math.Max(w.A.Y, w.B.Y) > low && Math.Min(w.A.Y, w.B.Y) < high
                && (!s.HasOutline || w.StandsIn(s.Rings))).ToList();
            var refined = new PlanRefiner(Fill(padded), calculated, k, between, s.HasOutline ? s.Rings : null);
            s.Fine = refined.Values;
            for (int i = 0; i < s.Fine.Values.Length; i++) s.Fine.Values[i] = Math.Max(s.Min, Math.Min(s.Max, s.Fine.Values[i]));

            List<double> levels = colours.Isolines(s.Min, s.Max);
            List<List<List<Vec2>>> all = HeatmapMath.Contours(s.Fine, levels, refined.Crossed);
            for (int l = 0; l < levels.Count; l++)
            {
                List<List<Vec2>> lines = all[l].SelectMany(x => Inside(x, s)).Where(x => Length(x) > spacing * 0.25).Select(x => Simplify(x, spacing * 0.004)).ToList();
                if (lines.Count > 0) s.Lines.Add(new FigureIsoline { Level = levels[l], Label = colours.LineLabel(levels[l]), IsStrong = colours.IsStrong(levels[l]), Lines = lines });
            }
            int lowest = finite.OrderBy(i => values[i]).First(), highest = finite.OrderByDescending(i => values[i]).First();
            foreach (int i in mine)
                s.Values.Add(new FigureValue
                {
                    Position = new Vec2(output.Results[i].Position.X, output.Results[i].Position.Y), Value = values[i], Text = double.IsNaN(values[i]) ? "" : valueText(values[i]),
                    Col = HeatmapMath.Quantise(output.Results[i].Position.X, grid.XMin, spacing), Row = HeatmapMath.Quantise(output.Results[i].Position.Y, grid.YMin, spacing),
                    IsMin = i == lowest, IsMax = i == highest && i != lowest
                });
            return s;
        }

        /// <summary>Whether a calculated point is at most two grid steps away, across and along. A hidden point's own square never is.</summary>
        static bool IsNear(HeatmapGrid g, bool[] calculated, int i)
        {
            if (g.Hidden[i]) return false;
            int c = i % g.Cols, r = i / g.Cols;
            for (int y = Math.Max(0, r - 2); y <= Math.Min(g.Rows - 1, r + 2); y++)
                for (int x = Math.Max(0, c - 2); x <= Math.Min(g.Cols - 1, c + 2); x++)
                    if (calculated[y * g.Cols + x]) return true;
            return false;
        }

        /// <summary>The squares of the grid's chosen points, a row at a time.</summary>
        static List<List<Vec2>> Squares(HeatmapGrid g, Func<int, bool> wanted)
        {
            var rings = new List<List<Vec2>>();
            double h = g.Spacing / 2;
            for (int r = 0; r < g.Rows; r++)
                for (int c = 0; c < g.Cols; c++)
                {
                    if (!wanted(r * g.Cols + c)) continue;
                    int from = c;
                    while (c + 1 < g.Cols && wanted(r * g.Cols + c + 1)) c++;
                    double x0 = g.XMin + from * g.Spacing - h, x1 = g.XMin + c * g.Spacing + h, y = g.YMin + r * g.Spacing;
                    rings.Add(new List<Vec2> { new Vec2(x0, y - h), new Vec2(x1, y - h), new Vec2(x1, y + h), new Vec2(x0, y + h) });
                }
            return rings;
        }

        /// <summary>
        /// Gives every empty point a value, step by step outwards: the values go on as they were between the last two points, ever
        /// slower, so lines do not bend before they reach the wall.
        /// </summary>
        static HeatmapGrid Fill(HeatmapGrid g)
        {
            int cols = g.Cols, rows = g.Rows;
            double[] v = g.Values;
            var edge = new List<int>();
            var queued = new bool[v.Length];
            // Takes a neighbour and the one behind it (-1 beyond the grid)
            void Around(int i, Action<int, int> visit)
            {
                int c = i % cols, r = i / cols;
                if (c > 0) visit(i - 1, c > 1 ? i - 2 : -1);
                if (c + 1 < cols) visit(i + 1, c + 2 < cols ? i + 2 : -1);
                if (r > 0) visit(i - cols, r > 1 ? i - 2 * cols : -1);
                if (r + 1 < rows) visit(i + cols, r + 2 < rows ? i + 2 * cols : -1);
            }
            void Queue(int i, List<int> to) => Around(i, (j, behind) => { if (double.IsNaN(v[j]) && !queued[j]) { queued[j] = true; to.Add(j); } });
            for (int i = 0; i < v.Length; i++) if (!double.IsNaN(v[i])) Queue(i, edge);
            for (double goesOn = 1; edge.Count > 0; goesOn *= goesOn > 0.2 ? 0.7 : 0)
            {
                var next = new List<int>();
                double[] found = edge.Select(i =>
                {
                    double sum = 0; int n = 0;
                    Around(i, (j, behind) =>
                    {
                        if (double.IsNaN(v[j])) return;
                        sum += v[j] + (behind >= 0 && !double.IsNaN(v[behind]) ? goesOn * (v[j] - v[behind]) : 0);
                        n++;
                    });
                    return sum / n;
                }).ToArray();
                for (int j = 0; j < edge.Count; j++) v[edge[j]] = found[j];
                foreach (int i in edge) Queue(i, next);
                edge = next;
            }
            return g;
        }

        // ------------------------------------------------------------------ colours

        void Paint(Func<PlanSurface, ColourBands> coloursOf)
        {
            Surfaces.AsParallel().ForAll(s =>
            {
                ColourBands colours = coloursOf(s);
                s.Lowest = colours.ColourOf(s.Min);
                HeatmapGrid f = s.Fine;
                // Nothing beyond the last row, so every outline closes
                var closed = new HeatmapGrid { Cols = f.Cols, Rows = f.Rows, XMin = f.XMin, YMin = f.YMin, XMax = f.XMax, YMax = f.YMax, Spacing = f.Spacing, Values = (double[])f.Values.Clone() };
                for (int c = 0; c < f.Cols; c++) closed.Values[c] = closed.Values[(f.Rows - 1) * f.Cols + c] = -1e30;
                for (int r = 0; r < f.Rows; r++) closed.Values[r * f.Cols] = closed.Values[r * f.Cols + f.Cols - 1] = -1e30;
                int from = colours.BandOf(s.Min) + 1, to = colours.BandOf(s.Max);
                List<double> limits = Enumerable.Range(from, Math.Max(0, to - from + 1)).Select(i => colours.Limits[i - 1]).ToList();
                List<List<List<Vec2>>> rings = HeatmapMath.Contours(closed, limits, null);
                for (int i = 0; i < limits.Count; i++)
                    s.Bands.Add(new PlanBand { Level = limits[i], Colour = colours.Colours[from + i], Rings = rings[i].Select(r => Simplify(r, s.Spacing * 0.004)).ToList() });
                // Black lines cannot be read beside the darkest colours
                foreach (FigureIsoline l in s.Lines) l.IsOnDark = ColourBands.IsDark(colours.ColourOf(l.Level)) || ColourBands.IsDark(colours.ColourOf(l.Level - 1e-6));
            });
        }

        // ------------------------------------------------------------------ inside and outside

        internal static bool Inside(List<List<Vec2>> rings, Vec2 p)
        {
            bool inside = false;
            foreach (List<Vec2> r in rings)
                for (int i = 0, j = r.Count - 1; i < r.Count; j = i++)
                    if ((r[i].Y > p.Y) != (r[j].Y > p.Y) && p.X < (r[j].X - r[i].X) * (p.Y - r[i].Y) / (r[j].Y - r[i].Y) + r[i].X) inside = !inside;
            return inside;
        }

        /// <summary>The parts of a line on the surface, ending at its edge.</summary>
        static IEnumerable<List<Vec2>> Inside(List<Vec2> line, PlanSurface s)
        {
            bool[] on = line.Select(s.Contains).ToArray();
            if (on.All(x => x)) return new[] { line };
            Vec2 Edge(Vec2 a, Vec2 b)                                      // from a on it to b off it
            {
                for (int k = 0; k < 14; k++) { Vec2 m = (a + b) * 0.5; if (s.Contains(m)) a = m; else b = m; }
                return a;
            }
            var parts = new List<List<Vec2>>();
            List<Vec2> part = null;
            for (int i = 0; i < line.Count; i++)
            {
                if (on[i])
                {
                    if (part == null) { part = new List<Vec2>(); if (i > 0) part.Add(Edge(line[i], line[i - 1])); }
                    part.Add(line[i]);
                }
                else if (part != null) { part.Add(Edge(line[i - 1], line[i])); parts.Add(part); part = null; }
            }
            if (part != null) parts.Add(part);
            // A closed line that starts on the surface is cut at its first point: join its two ends
            if (parts.Count > 1 && on[0] && on[line.Count - 1] && Vec2.Distance(line[0], line[line.Count - 1]) < 1e-6)
            {
                List<Vec2> last = parts[parts.Count - 1];
                last.AddRange(parts[0].Skip(1));
                parts.RemoveAt(0);
            }
            return parts;
        }

        internal static double Length(List<Vec2> line)
        {
            double sum = 0;
            for (int i = 1; i < line.Count; i++) sum += Vec2.Distance(line[i - 1], line[i]);
            return sum;
        }

        /// <summary>The line without the points that lie on it anyway to within <paramref name="tolerance"/> (Douglas and Peucker).</summary>
        static List<Vec2> Simplify(List<Vec2> line, double tolerance)
        {
            if (line.Count < 4) return line;
            var keep = new bool[line.Count];
            keep[0] = keep[line.Count - 1] = true;
            var parts = new Stack<(int From, int To)>();
            // A closed line is held at two points, or it would shrink to one
            int far = 0;
            for (int i = 1; i < line.Count; i++) if (Vec2.Distance(line[i], line[0]) > Vec2.Distance(line[far], line[0])) far = i;
            keep[far] = true;
            parts.Push((0, far));
            parts.Push((far, line.Count - 1));
            while (parts.Count > 0)
            {
                var (a, b) = parts.Pop();
                int worst = -1;
                double most = tolerance;
                for (int i = a + 1; i < b; i++)
                {
                    double d = HeatmapMath.DistanceToSegment(line[i].X, line[i].Y, line[a].X, line[a].Y, line[b].X, line[b].Y);
                    if (d > most) { most = d; worst = i; }
                }
                if (worst < 0) continue;
                keep[worst] = true;
                parts.Push((a, worst));
                parts.Push((worst, b));
            }
            return line.Where((p, i) => keep[i]).ToList();
        }
    }

    /// <summary>The value written on an isoline: where its middle is and which way it runs.</summary>
    public struct LineLabel
    {
        public Vec2 At;
        /// <summary>Radians, never upside down.</summary>
        public double Angle;
    }

    /// <summary>Places the values along isolines, the same on paper, on the screen and in the Revit view.</summary>
    public static class LineLabels
    {
        /// <summary>
        /// Labels <paramref name="width"/> x <paramref name="height"/> beside a line, about <paramref name="every"/> apart. All lengths
        /// in the line's own unit. <paramref name="isFree"/> takes the middle of a label and the way from there to its end, and says
        /// whether it may go there.
        /// </summary>
        public static List<LineLabel> Along(List<Vec2> line, double width, double height, double every, Func<Vec2, Vec2, bool> isFree)
        {
            var labels = new List<LineLabel>();
            double total = PlanPicture.Length(line);
            if (line.Count < 2 || total < width * 1.3) return labels;
            int n = (int)Math.Max(1, Math.Round(total / every));
            var at = new double[line.Count];
            for (int i = 1; i < line.Count; i++) at[i] = at[i - 1] + Vec2.Distance(line[i - 1], line[i]);
            Vec2 On(double d)
            {
                int i = Array.BinarySearch(at, d);
                if (i < 0) i = ~i;
                i = Math.Max(1, Math.Min(line.Count - 1, i));
                double step = at[i] - at[i - 1];
                return step > 0 ? line[i - 1] + (line[i] - line[i - 1]) * Math.Max(0, Math.Min(1, (d - at[i - 1]) / step)) : line[i];
            }
            for (int k = 0; k < n; k++)
                foreach (double shift in new[] { 0, 0.12, -0.12, 0.25, -0.25, 0.38, -0.38 })
                {
                    double d = (k + 0.5 + shift) * total / n;
                    if (d < width * 0.6 || d > total - width * 0.6) continue;
                    Vec2 a = On(d - width / 2), b = On(d + width / 2), u = b - a;
                    if (u.Length < width * 0.8) continue;                       // the line turns too sharply here
                    if (u.X < 0 || (Math.Abs(u.X) < 1e-9 && u.Y < 0)) u = u * -1;
                    u = u.Normalized();
                    // Above the line, so it does not run through the digits
                    Vec2 up = new Vec2(-u.Y, u.X), p = (a + b) * 0.25 + On(d) * 0.5 + up * (height * 0.75);
                    if (!isFree(p, u * (width / 2))) continue;
                    labels.Add(new LineLabel { At = p, Angle = Math.Atan2(u.Y, u.X) });
                    break;
                }
            return labels;
        }
    }
}
