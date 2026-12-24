using System;
using System.Collections.Generic;
using System.Linq;

namespace SoundCalcs.Domain
{
    /// <summary>A standard background-noise curve as octave-band levels, 125 Hz – 8 kHz.</summary>
    public class NoisePreset
    {
        public string Name { get; }
        public double[] Bands { get; }

        public NoisePreset(string name, double[] bands)
        {
            Name = name;
            Bands = bands;
        }

        public override string ToString() => Name;
    }

    /// <summary>
    /// NC curves (Beranek 1957, the usual printed table) and NR curves (ISO R 1996: L = a + b·N, rounded to 0.1 dB).
    /// A curve is an upper limit for every band, so using it as the noise spectrum is on the safe side.
    /// </summary>
    public static class NoisePresets
    {
        private static readonly double[] NrA = { 22.0, 12.0, 4.8, 0.0, -3.5, -6.1, -8.0 };
        private static readonly double[] NrB = { 0.870, 0.930, 0.974, 1.000, 1.015, 1.025, 1.030 };

        public static readonly List<NoisePreset> All = Build();

        private static List<NoisePreset> Build()
        {
            var list = new List<NoisePreset>
            {
                new NoisePreset("NC-15", new double[] { 36, 29, 22, 17, 14, 12, 11 }),
                new NoisePreset("NC-20", new double[] { 40, 33, 26, 22, 19, 17, 16 }),
                new NoisePreset("NC-25", new double[] { 44, 37, 31, 27, 24, 22, 21 }),
                new NoisePreset("NC-30", new double[] { 48, 41, 35, 31, 29, 28, 27 }),
                new NoisePreset("NC-35", new double[] { 52, 45, 40, 36, 34, 33, 32 }),
                new NoisePreset("NC-40", new double[] { 56, 50, 45, 41, 39, 38, 37 }),
                new NoisePreset("NC-45", new double[] { 60, 54, 49, 46, 44, 43, 42 }),
                new NoisePreset("NC-50", new double[] { 64, 58, 54, 51, 49, 48, 47 }),
                new NoisePreset("NC-55", new double[] { 67, 62, 58, 56, 54, 53, 52 }),
                new NoisePreset("NC-60", new double[] { 71, 67, 63, 61, 59, 58, 57 }),
                new NoisePreset("NC-65", new double[] { 75, 71, 68, 66, 64, 63, 62 })
            };
            for (int n = 15; n <= 65; n += 5) list.Add(new NoisePreset("NR-" + n, NrCurve(n)));
            return list;
        }

        /// <summary>The NR curve's octave-band levels, 125 Hz – 8 kHz.</summary>
        public static double[] NrCurve(double n) =>
            // decimal: 24.65 rounds up like in the printed tables
            NrA.Select((a, k) => (double)Math.Round((decimal)a + (decimal)NrB[k] * (decimal)n, 1, MidpointRounding.AwayFromZero)).ToArray();

        /// <summary>The preset with exactly these levels, or null (values typed by hand).</summary>
        public static NoisePreset Match(double[] bands) =>
            bands == null ? null : All.FirstOrDefault(p => p.Bands.Length == bands.Length
                && p.Bands.Zip(bands, (a, b) => Math.Abs(a - b)).All(d => d < 0.05));

        public static NoisePreset Find(string name) => All.FirstOrDefault(p => p.Name == name);
    }
}
