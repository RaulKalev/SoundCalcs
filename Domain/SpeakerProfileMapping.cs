using System;
using Newtonsoft.Json;

namespace SoundCalcs.Domain
{
    /// <summary>
    /// How the speaker directivity profile is sourced.
    /// </summary>
    /// <remarks>
    /// GllFile is only kept for projects made before it was withdrawn: GLL files can't be read, so it calculates a
    /// generic 140° cone. The UI no longer offers it.
    /// </remarks>
    public enum ProfileSourceType
    {
        SimpleOmni,
        SimpleConical,
        WallMounted,
        GllFile
    }

    /// <summary>
    /// Mapping between a speaker FamilyType and its acoustic profile.
    /// Serialized as part of plugin settings.
    /// </summary>
    public class SpeakerProfileMapping
    {
        /// <summary>A copy with its own band arrays.</summary>
        public SpeakerProfileMapping Clone()
        {
            var c = (SpeakerProfileMapping)MemberwiseClone();
            c.SpectrumShapeByBand = (double[])SpectrumShapeByBand?.Clone();
            c.CoverageAngleByBandDeg = (double[])CoverageAngleByBandDeg?.Clone();
            c.VerticalAngleByBandDeg = (double[])VerticalAngleByBandDeg?.Clone();
            return c;
        }


        /// <summary>
        /// The type key this mapping belongs to: "FamilyName : TypeName".
        /// </summary>
        public string TypeKey { get; set; } = "";

        public ProfileSourceType ProfileSource { get; set; } = ProfileSourceType.SimpleOmni;

        // --- GLL ---
        /// <summary>
        /// Path to GLL file on disk. Only used when ProfileSource == GllFile.
        /// </summary>
        public string GllFilePath { get; set; } = "";

        // --- Simple Omni ---
        /// <summary>
        /// On-axis Sound Pressure Level in dB at 1 meter.
        /// </summary>
        public double OnAxisSplDb { get; set; } = 90.0;

        /// <summary>Datasheet sensitivity: dB at 1 m with 1 W. Null = <see cref="OnAxisSplDb"/> was typed.</summary>
        public double? SensitivityDb { get; set; }

        /// <summary>Power the speaker is tapped at, W. Null = unknown.</summary>
        public double? TapPowerW { get; set; }

        /// <summary>Whether <see cref="OnAxisSplDb"/> is calculated from the sensitivity and the tap power.</summary>
        public bool LevelIsCalculated => SensitivityDb != null && TapPowerW > 0;

        /// <summary>Recalculates <see cref="OnAxisSplDb"/> when both values are there: sensitivity + 10·log₁₀(W).</summary>
        public void UpdateLevel()
        {
            if (LevelIsCalculated)
                OnAxisSplDb = Math.Round(SensitivityDb.Value + 10 * Math.Log10(TapPowerW.Value), 1);
        }

        /// <summary>
        /// Degrees a wall-mounted speaker of this type is tilted down from horizontal (negative = up). Other profiles
        /// aim straight down and ignore it.
        /// </summary>
        public double TiltDownDeg { get; set; }

        // --- Simple Conical ---
        /// <summary>
        /// Half-angle of the coverage cone in degrees.
        /// Only used when ProfileSource == SimpleConical.
        /// </summary>
        public double ConeHalfAngleDeg { get; set; } = 60.0;

        /// <summary>
        /// Attenuation in dB applied outside the cone boundary.
        /// Negative value (e.g., -12 dB). Only used when ProfileSource == SimpleConical.
        /// </summary>
        public double OffAxisAttenuationDb { get; set; } = DefaultOffAxisDb;

        /// <summary>
        /// Whether nothing acoustic was ever set for the type (the tap power and tilt say nothing about the product).
        /// </summary>
        public bool IsDefault => ProfileSource == new SpeakerProfileMapping().ProfileSource && !HasData;

        /// <summary>
        /// Whether the type has a speaker's data: chosen from the library, read from the family or typed. How it is mounted is
        /// not that, so choosing the ceiling or the wall does not make a guess look like data.
        /// </summary>
        [JsonIgnore]
        public bool HasData
        {
            get
            {
                var d = new SpeakerProfileMapping();
                return !(OnAxisSplDb == d.OnAxisSplDb && SensitivityDb == null
                    && ConeHalfAngleDeg == d.ConeHalfAngleDeg && OffAxisAttenuationDb == d.OffAxisAttenuationDb
                    && (SpectrumShapeByBand == null || Array.TrueForAll(SpectrumShapeByBand, v => v == 0))
                    && CoverageAngleByBandDeg == null && VerticalAngleByBandDeg == null && string.IsNullOrEmpty(DirectivityFilePath) && string.IsNullOrEmpty(GllFilePath));
            }
        }

        // --- Per-band spectrum shape ---
        /// <summary>
        /// Optional per-octave-band frequency response in dB relative to flat (7 elements,
        /// 125 Hz–8 kHz). Only the shape matters: it is normalised so the broadband on-axis
        /// level stays <see cref="OnAxisSplDb"/>. Null or all-zeros = flat.
        /// Example for speech: { -3, -1, 0, 0, -2, -5, -8 } emphasizing 500–1k Hz.
        /// </summary>
        public double[] SpectrumShapeByBand { get; set; }

        // --- Measured directivity (conical and wall-mounted profiles) ---
        /// <summary>
        /// Optional full coverage angle (−6 dB, degrees) per octave band, 125 Hz – 8 kHz, as on
        /// datasheets. ≥ 180° = omnidirectional in that band. Null = cone model from
        /// <see cref="ConeHalfAngleDeg"/> narrowing with frequency.
        /// </summary>
        public double[] CoverageAngleByBandDeg { get; set; }

        /// <summary>
        /// The same in the vertical plane, for a speaker narrower one way than the other (column, line array, rectangular
        /// horn); <see cref="CoverageAngleByBandDeg"/> is then the horizontal one. Null = one angle for both planes. Wall-mounted
        /// speakers are calculated with both, ceiling speakers with their mean (<see cref="MeanCoverageDeg"/>).
        /// </summary>
        public double[] VerticalAngleByBandDeg { get; set; }

        /// <summary>Whether the two planes have angles of their own and they differ.</summary>
        [JsonIgnore]
        public bool HasTwoPlanes
        {
            get
            {
                double[] h = CoverageAngleByBandDeg, v = VerticalAngleByBandDeg;
                if (h == null || v == null || h.Length != OctaveBands.Count || v.Length != OctaveBands.Count) return false;
                for (int k = 0; k < h.Length; k++)
                    if (h[k] != v[k]) return true;
                return false;
            }
        }

        /// <summary>One full angle per band for a pattern equal around the axis: the planes' geometric mean. Null without angles.</summary>
        public double[] MeanCoverageDeg()
        {
            if (!HasTwoPlanes) return CoverageAngleByBandDeg;
            var mean = new double[OctaveBands.Count];
            for (int k = 0; k < mean.Length; k++)
                mean[k] = Math.Round(Math.Sqrt(CoverageAngleByBandDeg[k] * VerticalAngleByBandDeg[k]));
            return mean;
        }

        /// <summary>
        /// Whether one plane is more than twice as wide as the other in some band: a column, whose beam holds almost all of
        /// its sound.
        /// </summary>
        [JsonIgnore]
        public bool IsColumn
        {
            get
            {
                if (!HasTwoPlanes) return false;
                for (int k = 0; k < OctaveBands.Count; k++)
                {
                    double h = Math.Min(180, CoverageAngleByBandDeg[k]), v = Math.Min(180, VerticalAngleByBandDeg[k]);
                    if (Math.Max(h, v) > 2 * Math.Min(h, v)) return true;
                }
                return false;
            }
        }

        /// <summary>Starting value of <see cref="OffAxisAttenuationDb"/>.</summary>
        public const double DefaultOffAxisDb = -12.0;

        /// <summary>
        /// The same for a column. Data sheets do not say how much a speaker radiates outside its beam, but Bosch prints the Q
        /// factor per octave for three of its line arrays: −20 dB meets them best (1.5 dB rms; −12 dB feeds the
        /// reverberant field up to 6 dB too much at 8 kHz).
        /// </summary>
        public const double ColumnOffAxisDb = -20.0;

        /// <summary>
        /// After new angles: the off-axis level's starting value follows them when they made the speaker a column, or no longer
        /// one (<paramref name="wasColumn"/>). A value the user chose stays.
        /// </summary>
        public void FitOffAxisToAngles(bool wasColumn)
        {
            if (IsColumn == wasColumn) return;
            if (OffAxisAttenuationDb == (wasColumn ? ColumnOffAxisDb : DefaultOffAxisDb))
                OffAxisAttenuationDb = wasColumn ? DefaultOffAxisDb : ColumnOffAxisDb;
        }

        /// <summary>
        /// Optional polar table CSV (see <c>PolarTable</c>). When set and readable it replaces the
        /// cone model and coverage angles for conical and wall-mounted profiles.
        /// </summary>
        public string DirectivityFilePath { get; set; } = "";

        // --- Where the data are from ---
        /// <summary>The library speaker the type was given (<see cref="SpeakerLibrary.Apply"/>), else null. Changes no result.</summary>
        public string Product { get; set; }

        /// <summary>The source its data named: "Bosch data sheet V9, 1 July 2015".</summary>
        public string ProductSource { get; set; }

        /// <summary>Its data as they were then, to tell whether the type's were changed since.</summary>
        public string ProductData { get; set; }
    }
}
