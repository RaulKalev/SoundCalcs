using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.Report;
using SoundCalcs.UI.ViewModels;

namespace SoundCalcs.Visualization
{
    /// <summary>
    /// The colour scale of a plan: a few flat colours that change at round values, red (low) to green (high). The plan
    /// viewer, the Revit view, the report and their legends all use the same one, so a colour means one thing everywhere.
    /// STI has a fixed scale (0.05 steps on the IEC 60268-16 category limits); levels and C80 get a round dB step that
    /// suits the area's results. No Revit, WPF or SkiaSharp types.
    /// </summary>
    public sealed class ColourBands
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Red (low) to green (high) by lightness as well as by hue: the middle is the palest.</summary>
        static readonly Rgba[] Ramp =
        {
            new Rgba(0xA5, 0x00, 0x26), new Rgba(0xD7, 0x30, 0x27), new Rgba(0xF4, 0x6D, 0x43), new Rgba(0xFD, 0xAE, 0x61),
            new Rgba(0xFE, 0xD5, 0x75), new Rgba(0xFF, 0xF5, 0x94), new Rgba(0xD3, 0xEC, 0x7E), new Rgba(0xA0, 0xD6, 0x65),
            new Rgba(0x60, 0xBA, 0x5E), new Rgba(0x1A, 0x98, 0x50), new Rgba(0x00, 0x68, 0x37)
        };

        /// <summary>Ground of the plan where no colours are shown (isolines, values).</summary>
        public static readonly Rgba Paper = new Rgba(0xFD, 0xFD, 0xF0);

        /// <summary>IEC 60268-16 category limits, drawn as stronger lines.</summary>
        static readonly double[] StiLimits = { 0.30, 0.45, 0.60, 0.75 };

        /// <summary>Colour i + 1 starts at limit i; the first and the last colour are open-ended.</summary>
        public double[] Limits { get; private set; }

        /// <summary>One more than <see cref="Limits"/>, lowest first.</summary>
        public Rgba[] Colours { get; private set; }

        /// <summary>Distance between two limits, and of the isolines unless a room is too even for it.</summary>
        public double Step { get; private set; }

        /// <summary>Finer distances for the isolines of an even room, coarsest first; each divides the one before.</summary>
        double[] _finer;
        double[] _strong = new double[0];
        string _format, _unit;
        /// <summary>Limits are changes with a sign, on both sides of "under one step".</summary>
        bool _isDifference;

        ColourBands() { }

        // ------------------------------------------------------------------ making one

        /// <summary>The scale for the values of <paramref name="mode"/> in one area (all its rooms, so they can be compared).</summary>
        public static ColourBands Of(VisualizationMode mode, IEnumerable<double> values)
        {
            if (mode == VisualizationMode.STI)
                return new ColourBands
                {
                    Limits = Enumerable.Range(6, 10).Select(i => i * 5 / 100.0).ToArray(), Colours = (Rgba[])Ramp.Clone(),
                    Step = 0.05, _finer = new double[0], _strong = StiLimits, _format = "0.00", _unit = ""
                };

            double[] v = values.Where(x => !double.IsNaN(x) && !double.IsInfinity(x)).ToArray();
            var range = v.Length > 0 ? HeatmapMath.ComputeViewerRange(v, mode) : (Min: 0.0, Max: 1.0);
            // The smallest round step that needs no more than nine colours
            double step = new[] { 1.0, 2, 3, 5, 10, 20 }.FirstOrDefault(s => LimitsBetween(range.Min, range.Max, s).Count <= 8);
            if (step <= 0) step = 50;
            List<double> limits = LimitsBetween(range.Min, range.Max, step);
            if (limits.Count == 0) limits.Add(Math.Round((range.Min + range.Max) / 2 / step) * step);
            return new ColourBands
            {
                Limits = limits.ToArray(), Colours = Spread(limits.Count + 1), Step = step,
                _finer = new[] { 5.0, 2, 1 }.Where(s => s < step && Math.Abs(Math.IEEERemainder(step, s)) < 1e-9).ToArray(),
                _format = "0.#", _unit = mode == VisualizationMode.SPL_A ? " dBA" : " dB"
            };
        }

        // Two hues that stay apart for colour-blind eyes, neither of them a colour of the results (red, yellow, green) or of the
        // speakers (blue). They say lower and higher, not worse and better: a lower level can be what was wanted.
        static readonly Rgba Lower = new Rgba(0xE8, 0x71, 0x0A), Higher = new Rgba(0x0E, 0x9F, 0x9A), NoChange = new Rgba(0xEA, 0xEA, 0xED);

        /// <summary>Limits on each side of "no change" in the scale of a difference.</summary>
        public const int DifferenceSteps = 4;

        /// <summary>
        /// The scale for the change from one layout to another: grey below one step, then stronger with every step
        /// (<see cref="HeatmapMath.DifferenceStep"/>), orange where the values are lower and teal where they are higher.
        /// </summary>
        public static ColourBands OfDifference(VisualizationMode mode, double[] differences)
        {
            double step = HeatmapMath.DifferenceStep(differences, mode);
            List<int> steps = Enumerable.Range(-DifferenceSteps, 2 * DifferenceSteps + 1).ToList();
            return new ColourBands
            {
                Limits = steps.Where(k => k != 0).Select(k => Math.Round(k * step, 6)).ToArray(),
                // It grows fastest at first, so the first step already stands out from no change
                Colours = steps.Select(k => Blend(NoChange, k < 0 ? Lower : Higher, Math.Pow(Math.Abs(k) / (double)DifferenceSteps, 0.7))).ToArray(),
                Step = step, _finer = new double[0], _format = mode == VisualizationMode.STI ? "0.00" : "0.#", _unit = mode == VisualizationMode.STI ? "" : " dB",
                _isDifference = true
            };
        }

        static Rgba Blend(Rgba a, Rgba b, double t)
        {
            byte Mix(byte p, byte q) => (byte)Math.Round(p + (q - p) * t);
            return new Rgba(Mix(a.R, b.R), Mix(a.G, b.G), Mix(a.B, b.B));
        }

        /// <summary>A scale with limits of its own, for pictures of something other than a result (points that miss a target).</summary>
        public static ColourBands Custom(double[] limits, Rgba[] colours) => new ColourBands
        {
            Limits = limits, Colours = colours, Step = double.PositiveInfinity, _finer = new double[0], _format = "0.##", _unit = ""
        };

        static List<double> LimitsBetween(double min, double max, double step)
        {
            var l = new List<double>();
            for (double k = Math.Ceiling(min / step - 1e-9); k * step < max - 1e-9; k++)
                if (k * step > min + 1e-9) l.Add(k * step);
            return l;
        }

        /// <summary><paramref name="n"/> colours over the ramp, without its two darkest ends when there are fewer than it has.</summary>
        static Rgba[] Spread(int n)
        {
            if (n == 1) return new[] { Ramp[Ramp.Length / 2] };
            return Enumerable.Range(0, n).Select(i =>
            {
                double at = 1 + (Ramp.Length - 3) * (double)i / (n - 1);
                int lo = Math.Min(Ramp.Length - 2, (int)at);
                return Blend(Ramp[lo], Ramp[lo + 1], at - lo);
            }).ToArray();
        }

        // ------------------------------------------------------------------ colours

        /// <summary>Index of the colour of a value: a value on a limit belongs to the higher colour.</summary>
        public int BandOf(double value)
        {
            int i = 0;
            while (i < Limits.Length && value >= Limits[i] - 1e-9) i++;
            return i;
        }

        public Rgba ColourOf(double value) => Colours[BandOf(value)];

        /// <summary>Whether a line on this colour has to be white to be seen.</summary>
        public static bool IsDark(Rgba c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B < 90;

        // ------------------------------------------------------------------ text

        /// <summary>"70 – 72 dB", "&lt; 60 dB", "≥ 90 dB"; of a difference "+2 to +3 dB", "under 1 dB".</summary>
        public string Label(int band)
        {
            string T(double v) => LineLabel(v);
            if (_isDifference)
                return (band == DifferenceSteps ? "under " + Step.ToString(_format, Inv)
                    : band == 0 ? "≤ " + T(Limits[0]) : band == Limits.Length ? "≥ " + T(Limits[band - 1])
                    : band < DifferenceSteps ? T(Limits[band]) + " to " + T(Limits[band - 1]) : T(Limits[band - 1]) + " to " + T(Limits[band])) + _unit;
            return (band == 0 ? "< " + T(Limits[0]) : band == Limits.Length ? "≥ " + T(Limits[band - 1])
                : T(Limits[band - 1]) + " – " + T(Limits[band])) + _unit;
        }

        /// <summary>
        /// Name of the Revit filled region type of a band: "SC_SPL_70-72 dB #3 of 9", "SC_STI_0.45-0.50 #5 of 11". The number
        /// keeps types apart that have the same values in another colour. Has no characters that Revit refuses in names.
        /// </summary>
        public string RegionTypeName(VisualizationMode mode, int band)
        {
            int octave = HeatmapMath.GetOctaveBandIndex(mode);
            string prefix = mode == VisualizationMode.STI ? "SC_STI_" : mode == VisualizationMode.C80 ? "SC_SPL_C80_" : octave >= 0 ? "SC_SPL_" + OctaveBands.Labels[octave] + "_" : "SC_SPL_";
            string range = Label(band).Replace(" – ", "-").Replace("< ", "below ").Replace("≥ ", "from ");
            return prefix + range + " #" + (band + 1).ToString(Inv) + " of " + Colours.Length.ToString(Inv);
        }

        /// <summary>"72"; of a difference "+2", "−2".</summary>
        public string LineLabel(double level) => !_isDifference ? level.ToString(_format, Inv) : (level < 0 ? "−" : "+") + Math.Abs(level).ToString(_format, Inv);

        /// <summary>
        /// The colours that are in the picture, highest first. For STI <paramref name="category"/> names what a value means.
        /// </summary>
        public List<LegendEntry> Legend(IEnumerable<double> values, Func<double, string> category = null)
        {
            var used = new HashSet<int>(values.Where(v => !double.IsNaN(v)).Select(BandOf));
            var legend = new List<LegendEntry>();
            if (used.Count == 0) return legend;
            // Colours between two that are there stay in, so the steps read on
            for (int i = used.Max(); i >= used.Min(); i--)
                legend.Add(new LegendEntry { Color = Colours[i], Label = Label(i), Note = category?.Invoke(i == 0 ? Limits[0] - 1e-6 : Limits[i - 1] + 1e-6) ?? "" });
            return legend;
        }

        // ------------------------------------------------------------------ isolines

        /// <summary>
        /// The values at which a room with results from <paramref name="min"/> to <paramref name="max"/> gets isolines:
        /// every limit where its colours change. A room too even for two of them gets the round values between (whole dB
        /// at the finest), because its colours alone would not show where it is louder.
        /// </summary>
        public List<double> Isolines(double min, double max)
        {
            if (!(max > min) || double.IsInfinity(Step)) return new List<double>();
            List<double> lines = Limits.Where(l => l > min + 1e-9 && l < max - 1e-9).ToList();
            // Less than a step is no real change, so there is nothing finer to show
            if (lines.Count >= 2 || _isDifference) return lines;
            // Also a room that lies outside of the area's range
            List<double> own = LimitsBetween(min, max, Step);
            foreach (double s in _finer)
            {
                if (own.Count >= 3) break;
                List<double> finer = LimitsBetween(min, max, s);
                if (finer.Count > 7) break;
                own = finer;
            }
            return (own.Count <= 7 ? own : lines).Union(lines).OrderBy(l => l).ToList();
        }

        /// <summary>Whether the line at this value is one of the STI category limits.</summary>
        public bool IsStrong(double level) => _strong.Any(s => Math.Abs(s - level) < 1e-6);
    }
}
