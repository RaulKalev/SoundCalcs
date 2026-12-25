using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;

namespace SoundCalcs.Domain
{
    /// <summary>Where a product is made to be mounted. Stored as a number: append only.</summary>
    public enum SpeakerMounting
    {
        Unknown = 0,
        /// <summary>In or on a ceiling, aimed straight down.</summary>
        Ceiling = 1,
        /// <summary>On a wall or a bracket, aimed the way the family faces.</summary>
        Wall = 2,
        /// <summary>A cabinet for both: how it hangs is the project's choice.</summary>
        CeilingOrWall = 3
    }

    /// <summary>The kind of loudspeaker, as catalogues sort them. Stored as a number: append only.</summary>
    public enum SpeakerKind
    {
        Unknown = 0,
        /// <summary>Flush in a ceiling or a wall, only the grille shows.</summary>
        Recessed = 1,
        /// <summary>A cabinet on a ceiling or a wall.</summary>
        SurfaceMounted = 2,
        /// <summary>Hangs from the ceiling on its cable or a cord.</summary>
        Pendant = 3,
        SoundProjector = 4,
        /// <summary>Column or line array.</summary>
        Column = 5,
        Horn = 6,
        /// <summary>A loudspeaker for halls and sports grounds, louder and larger than a cabinet.</summary>
        PointSource = 7,
        /// <summary>Stands in a garden or park, looks like a stone or a bollard.</summary>
        Garden = 8
    }

    /// <summary>
    /// What a maker's data sheet says about a speaker. A value the sheet does not give stays null; it is never filled in
    /// here. <see cref="FillData"/> turns the sheet into the data the calculation uses.
    /// </summary>
    public class SpeakerSheet
    {
        /// <summary>"Metal cabinet loudspeaker, 6 W".</summary>
        public string Description { get; set; } = "";
        public SpeakerMounting Mounting { get; set; }
        public SpeakerKind Kind { get; set; }

        /// <summary>IP class as printed, with what it needs where it does: "IP65", "IP32 with fire dome LBC3080/01" (see <see cref="ProtectionClass"/>).</summary>
        public string Protection { get; set; } = "";

        /// <summary>
        /// The maker's sheet or product page says that the speaker is certified to EN 54-24 (voice alarm). False means that nothing
        /// says so, never that it is not certified.
        /// </summary>
        public bool En54 { get; set; }
        /// <summary>The number of the certificate or the declaration of performance, as printed: "1438-CPR-0550"; "" when there is none.</summary>
        public string En54Certificate { get; set; } = "";
        /// <summary>What the certificate holds only with: "fire dome LBC3081/02"; "" when it needs nothing.</summary>
        public string En54OnlyWith { get; set; } = "";

        public double? RatedPowerW { get; set; }
        public double? MaxPowerW { get; set; }

        /// <summary>Transformer taps in W, largest first.</summary>
        public double[] TapsW { get; set; }

        /// <summary>Limits of the frequency range (−10 dB) in Hz.</summary>
        public double? LowHz { get; set; }
        public double? HighHz { get; set; }

        /// <summary>dB at 1 m with 1 W at 1 kHz: the single number on most sheets.</summary>
        public double? Sensitivity1kDb { get; set; }

        /// <summary>
        /// dB at 1 m with 1 W of noise over the speaker's whole range (100 Hz to 10 kHz on most sheets that give it). Used only
        /// when there are no octave levels.
        /// </summary>
        public double? BroadbandDb { get; set; }

        /// <summary>dB at 1 m with 1 W in the octave band, 125 Hz … 8 kHz. Null, or null for a band, when not given.</summary>
        public double?[] OctaveSplDb { get; set; }

        /// <summary>Full opening angle (−6 dB) per octave band, horizontal, degrees; also the only one when the sheet gives one.</summary>
        public double?[] HorizontalDeg { get; set; }

        /// <summary>The vertical one; null when the sheet gives one angle for both.</summary>
        public double?[] VerticalDeg { get; set; }

        /// <summary>Where the values come from: "Bosch data sheet V9, 1 July 2015".</summary>
        public string Source { get; set; } = "";
        public string SourceUrl { get; set; } = "";

        /// <summary>Where the values are not simply the source's: converted ones, or some from another version. Shown with the assumptions.</summary>
        public string Note { get; set; } = "";

        public SpeakerSheet Clone()
        {
            var c = (SpeakerSheet)MemberwiseClone();
            c.TapsW = (double[])TapsW?.Clone();
            c.OctaveSplDb = (double?[])OctaveSplDb?.Clone();
            c.HorizontalDeg = (double?[])HorizontalDeg?.Clone();
            c.VerticalDeg = (double?[])VerticalDeg?.Clone();
            return c;
        }

        [JsonIgnore] public bool HasOctaveLevels => Any(OctaveSplDb);
        /// <summary>The single level the calculation takes when there are no octave levels.</summary>
        [JsonIgnore] public double? LevelDb => BroadbandDb ?? Sensitivity1kDb;
        [JsonIgnore] public bool HasCoverage => Any(HorizontalDeg) || Any(VerticalDeg);

        static bool Any(double?[] bands) => bands != null && bands.Length == OctaveBands.Count && bands.Any(b => b != null);

        // ------------------------------------------------------------------ the data the calculation uses

        /// <summary>Response of a band the sheet has no level for: as good as silent, because nothing is known of it.</summary>
        public const double NoLevelDb = -40;

        /// <summary>
        /// Level at 1 m with 1 W of pink noise over the seven bands: the mean energy of the octave levels, each of which is
        /// measured with 1 W in its own octave. A band without a level adds nothing.
        /// </summary>
        public static double? PinkNoiseLevelDb(double?[] octaveSplDb)
        {
            if (!Any(octaveSplDb)) return null;
            return 10 * Math.Log10(octaveSplDb.Sum(l => l == null ? 0 : Math.Pow(10, l.Value / 10)) / OctaveBands.Count);
        }

        /// <summary>Puts the sheet's values into <paramref name="m"/>. What the sheet does not give stays as it is there.</summary>
        public void FillData(SpeakerProfileMapping m)
        {
            if (HasOctaveLevels)
            {
                m.SensitivityDb = Math.Round(PinkNoiseLevelDb(OctaveSplDb).Value, 1);
                double reference = OctaveSplDb[3] ?? OctaveSplDb.Max().Value;
                m.SpectrumShapeByBand = OctaveSplDb.Select(l => l == null ? NoLevelDb : Math.Max(NoLevelDb, Math.Round(l.Value - reference, 1))).ToArray();
            }
            else if (LevelDb != null) m.SensitivityDb = LevelDb;

            if (HasCoverage)
            {
                bool wasColumn = m.IsColumn;
                m.CoverageAngleByBandDeg = EveryBand(Any(HorizontalDeg) ? HorizontalDeg : VerticalDeg);
                m.VerticalAngleByBandDeg = Any(HorizontalDeg) && Any(VerticalDeg) ? EveryBand(VerticalDeg) : null;
                if (!m.HasTwoPlanes) m.VerticalAngleByBandDeg = null;
                m.ConeHalfAngleDeg = Math.Min(m.MeanCoverageDeg()[3] / 2, 89);
                m.FitOffAxisToAngles(wasColumn);
            }
            if (RatedPowerW > 0) m.TapPowerW = RatedPowerW;
            // Without a power the level of 1 W is all that is known
            if (m.SensitivityDb != null && !(m.TapPowerW > 0)) m.OnAxisSplDb = m.SensitivityDb.Value;
            m.UpdateLevel();

            if (Mounting == SpeakerMounting.Wall) m.ProfileSource = ProfileSourceType.WallMounted;
            else if (Mounting == SpeakerMounting.Ceiling) m.ProfileSource = ProfileSourceType.SimpleConical;
            // An omni profile would ignore the angles
            else if (m.ProfileSource != ProfileSourceType.WallMounted && (Mounting == SpeakerMounting.CeilingOrWall || HasCoverage))
                m.ProfileSource = ProfileSourceType.SimpleConical;
        }

        /// <summary>
        /// One plane's full angle in every band. Between two bands with an angle the ones without are interpolated; beyond
        /// them the nearest is used.
        /// </summary>
        static double[] EveryBand(double?[] given)
        {
            int n = OctaveBands.Count;
            var angles = new double[n];
            for (int k = 0; k < n; k++)
            {
                int below = k, above = k;
                while (below >= 0 && given[below] == null) below--;
                while (above < n && given[above] == null) above++;
                double a = below < 0 ? given[above].Value : above >= n || above == below ? given[below].Value
                    : given[below].Value + (given[above].Value - given[below].Value) * (k - below) / (above - below);
                angles[k] = Math.Round(Math.Min(360, Math.Max(5, a)), 0);
            }
            return angles;
        }

        // ------------------------------------------------------------------ saying it

        /// <summary>
        /// What the calculation had to assume because the sheet does not say it, one sentence each; empty when nothing.
        /// <paramref name="data"/> is what the calculation gets of this speaker.
        /// </summary>
        public List<string> Assumptions(SpeakerProfileMapping data)
        {
            var said = new List<string>();
            if (!string.IsNullOrEmpty(Note)) said.Add(Note);
            if (HasOctaveLevels)
            {
                var silent = Bands(OctaveSplDb, l => l == null);
                if (silent.Count > 0) said.Add($"No level for {Names(silent)}: calculated as silent there.");
            }
            else if (data.SpectrumShapeByBand == null) said.Add("No levels per octave band: calculated as equally loud in every band.");
            if (!string.IsNullOrEmpty(data.DirectivityFilePath)) return said;
            if (data.ProfileSource == ProfileSourceType.SimpleOmni) said.Add("No opening angles: calculated as equally loud in every direction.");
            else if (!HasCoverage)
                said.Add($"No opening angles: calculated as a cone of {(2 * data.ConeHalfAngleDeg).ToString("0", CultureInfo.InvariantCulture)}° at 1 kHz that is narrower at higher frequencies.");
            else
            {
                List<int> h = Any(HorizontalDeg) ? Bands(HorizontalDeg, a => a == null) : null, v = Any(VerticalDeg) ? Bands(VerticalDeg, a => a == null) : null;
                if (h == null || v == null || h.SequenceEqual(v))
                {
                    if ((h ?? v).Count == OctaveBands.Count - 1)
                        said.Add("Only one opening angle: used for every band. " + (data.MeanCoverageDeg().Min() >= 179
                            ? "From 180° up a speaker is calculated as equally loud in every direction. A real one is narrower at high frequencies, so far to its side the result can be too good."
                            : "A real speaker opens wider at low frequencies, so in an echoing room the result can be too good."));
                    else if ((h ?? v).Count > 0) said.Add($"No opening angle for {Names(h ?? v)}: taken from the bands beside.");
                }
                else
                {
                    if (h.Count > 0) said.Add($"No horizontal angle for {Names(h)}: taken from the bands beside.");
                    if (v.Count > 0) said.Add($"No vertical angle for {Names(v)}: taken from the bands beside.");
                }
                if (data.HasTwoPlanes && Mounting != SpeakerMounting.Wall)
                    said.Add("The horizontal and vertical angles differ. Wall-mounted, the speaker is calculated with both, standing upright; on a ceiling with their mean, because its turn is not known.");
            }
            return said;
        }

        static List<int> Bands(double?[] v, Func<double?, bool> which) => Enumerable.Range(0, v.Length).Where(k => which(v[k])).ToList();

        static string Names(List<int> bands) => string.Join(", ", bands.Select(k => OctaveBands.Labels[k])) + " Hz";

        /// <summary>"6 / 3 / 1.5 / 0.75".</summary>
        public static string TapsText(double[] taps) =>
            taps == null ? "" : string.Join(" / ", taps.Select(t => t.ToString("0.##", CultureInfo.InvariantCulture)));

        /// <summary>
        /// The sheet of an entry saved without one (from a type on the Speakers page): the octave levels and angles its data
        /// stand for.
        /// </summary>
        public static SpeakerSheet FromData(SpeakerProfileMapping m)
        {
            var s = new SpeakerSheet
            {
                Mounting = m.ProfileSource == ProfileSourceType.WallMounted ? SpeakerMounting.Wall
                    : m.ProfileSource == ProfileSourceType.SimpleConical ? SpeakerMounting.Ceiling : SpeakerMounting.Unknown,
                RatedPowerW = m.TapPowerW
            };
            double[] shape = m.SpectrumShapeByBand;
            if (m.SensitivityDb is double level)
            {
                if (shape != null && shape.Length == OctaveBands.Count && shape.Any(v => v != 0))
                {
                    double mean = 10 * Math.Log10(shape.Average(v => Math.Pow(10, v / 10)));
                    s.OctaveSplDb = shape.Select(v => v <= NoLevelDb ? (double?)null : Math.Round(level + v - mean, 1)).ToArray();
                }
                else s.Sensitivity1kDb = level;
            }
            if (m.CoverageAngleByBandDeg != null && m.CoverageAngleByBandDeg.Length == OctaveBands.Count)
                s.HorizontalDeg = m.CoverageAngleByBandDeg.Select(v => (double?)v).ToArray();
            if (m.HasTwoPlanes) s.VerticalDeg = m.VerticalAngleByBandDeg.Select(v => (double?)v).ToArray();
            return s;
        }
    }
}
