using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace SoundCalcs.Domain
{
    /// <summary>
    /// A wall's laboratory sound reduction index R per octave band (125 Hz … 8 kHz): its single-number rating, and
    /// reading the values of a datasheet or test report.
    /// </summary>
    public static class WallInsulation
    {
        /// <summary>The values accepted for one band, dB.</summary>
        public const double MinDb = 0, MaxDb = 90;

        /// <summary>ISO 717-1 reference values for airborne sound in octave bands, 125 Hz … 2 kHz (its own rating: 52 dB).</summary>
        private static readonly double[] ReferenceCurve = { 36, 45, 52, 55, 56 };
        private const int ReferenceRating = 52;

        /// <summary>Whether the array holds a usable value for each band.</summary>
        public static bool IsValid(double[] r) =>
            r != null && r.Length == OctaveBands.Count && r.All(v => v >= MinDb && v <= MaxDb);

        /// <summary>
        /// The weighted sound reduction index Rw of octave-band values (ISO 717-1): the reference curve is moved in
        /// 1 dB steps as high as possible while the values fall short of it by no more than 10.0 dB in total.
        /// Test reports rate 1/3-octave values, which can differ by a dB or two. At least 1 when any band insulates,
        /// so such a wall still counts as a wall; 0 when none does.
        /// </summary>
        public static int Rating(double[] r)
        {
            if (r == null || r.Length < ReferenceCurve.Length || r.All(v => v <= 0)) return 0;
            for (int rating = (int)MaxDb + 10; rating > 1; rating--)
            {
                double shortfall = 0;
                for (int k = 0; k < ReferenceCurve.Length; k++)
                    shortfall += Math.Max(0, ReferenceCurve[k] + rating - ReferenceRating - r[k]);
                if (shortfall <= 10.0 + 1e-9) return rating;
            }
            return 1;
        }

        /// <summary>R per band of a wall only its single number is known of: the contour that defines the rating.</summary>
        public static double[] FromRating(int rating) =>
            OctaveBands.StcBandOffsets.Select(o => rating > 0 ? Math.Max(0, rating + o) : 0).ToArray();

        // Nominal 1/3-octave frequencies test reports list, three per octave band, 50 Hz … 10 kHz
        private static readonly double[] ThirdOctaves =
        {
            50, 63, 80, 100, 125, 160, 200, 250, 315, 400, 500, 630, 800, 1000, 1250,
            1600, 2000, 2500, 3150, 4000, 5000, 6300, 8000, 10000
        };

        /// <summary>
        /// Octave-band values from text copied out of a datasheet or test report: 6 or 7 octave values from 125 Hz, 16 or
        /// more 1/3-octave values from 100 Hz, or two columns of frequency and value. 1/3 octaves are averaged as
        /// transmitted energy. A band above the last value given takes that value. Null, with what to paste in
        /// <paramref name="error"/>, when the text is none of these.
        /// </summary>
        public static double[] Parse(string text, out string error)
        {
            List<double> v = Numbers(text);
            error = null;

            var byFrequency = new Dictionary<double, double>();
            if (v.Count >= 10 && v.Count % 2 == 0 && ReadColumns(v, byFrequency))
            {
                // Octave steps, or 1/3-octave steps
                bool octaves = byFrequency.Keys.All(f => OctaveBands.CenterFrequencies.Contains(f) || f == 63);
                return Finish(OctaveBands.CenterFrequencies.Select(c => octaves ? At(byFrequency, c) : Average(byFrequency, c)), out error);
            }
            if (v.Count == 6 || v.Count == 7)
                return Finish(Enumerable.Range(0, OctaveBands.Count).Select(k => k < v.Count ? v[k] : (double?)null), out error);
            int first = Array.IndexOf(ThirdOctaves, 100.0);
            if (v.Count >= 16 && v.Count <= ThirdOctaves.Length - first)
            {
                for (int i = 0; i < v.Count; i++) byFrequency[ThirdOctaves[first + i]] = v[i];
                return Finish(OctaveBands.CenterFrequencies.Select(c => Average(byFrequency, c)), out error);
            }
            error = v.Count == 0
                ? "No numbers on the clipboard. Copy the R values of the datasheet first."
                : $"{v.Count} numbers on the clipboard. Copy 6 or 7 octave values from 125 Hz, or at least 16 values in 1/3 octaves from 100 Hz.";
            return null;
        }

        // A comma is a decimal comma ("38,5 41,2") unless commas are all that separates the numbers ("38,41,45")
        private static List<double> Numbers(string text)
        {
            string t = (text ?? "").Trim();
            t = Regex.IsMatch(t, @"[\s;]") ? Regex.Replace(t, @",(?=\s|$)", " ") : t.Replace(',', ' ');
            return Regex.Matches(t, @"(?<![\w.,])\d+(?:[.,]\d+)?(?![\w.,])").Cast<Match>()
                .Select(m => double.Parse(m.Value.Replace(',', '.'), CultureInfo.InvariantCulture)).ToList();
        }

        /// <summary>Reads frequency and value pairs, row by row or as a row of frequencies over a row of values.</summary>
        private static bool ReadColumns(List<double> v, Dictionary<double, double> byFrequency)
        {
            int n = v.Count / 2;
            foreach (bool rows in new[] { false, true })
            {
                List<double> f = Enumerable.Range(0, n).Select(i => rows ? v[i] : v[2 * i]).ToList();
                if (!f.All(x => ThirdOctaves.Contains(x)) || f.Zip(f.Skip(1), (a, b) => b > a).Contains(false)) continue;
                for (int i = 0; i < n; i++) byFrequency[f[i]] = rows ? v[n + i] : v[2 * i + 1];
                return true;
            }
            return false;
        }

        private static double? At(Dictionary<double, double> byFrequency, double f) =>
            byFrequency.TryGetValue(f, out double v) ? v : (double?)null;

        /// <summary>The octave band's R from its 1/3 octaves: the mean of the energy they let through.</summary>
        private static double? Average(Dictionary<double, double> byFrequency, double center)
        {
            int c = Array.IndexOf(ThirdOctaves, center);
            var thirds = ThirdOctaves.Skip(c - 1).Take(3).Where(byFrequency.ContainsKey).Select(f => byFrequency[f]).ToList();
            if (thirds.Count == 0) return null;
            return Math.Round(-10 * Math.Log10(thirds.Average(r => Math.Pow(10, -r / 10))), 1);
        }

        private static double[] Finish(IEnumerable<double?> bands, out string error)
        {
            error = null;
            var r = new double[OctaveBands.Count];
            double? last = null;
            int k = 0;
            foreach (double? b in bands)
            {
                last = b ?? last;
                // A gap at the bottom can't be filled in; only the top bands are commonly left out (reports end at 3150 or 5000 Hz)
                if (last == null || (b == null && k < 5)) { error = "The values must cover the bands from 125 Hz to 2 kHz."; return null; }
                r[k++] = last.Value;
            }
            if (!IsValid(r)) { error = $"The values must be from {MinDb:0} to {MaxDb:0} dB."; return null; }
            return r;
        }
    }
}
