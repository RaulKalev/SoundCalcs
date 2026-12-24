using System;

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
        public double OffAxisAttenuationDb { get; set; } = -12.0;

        /// <summary>
        /// Whether nothing acoustic was ever set for the type (the tap power and tilt say nothing about the product).
        /// </summary>
        public bool IsDefault
        {
            get
            {
                var d = new SpeakerProfileMapping();
                return ProfileSource == d.ProfileSource && OnAxisSplDb == d.OnAxisSplDb && SensitivityDb == null
                    && ConeHalfAngleDeg == d.ConeHalfAngleDeg && OffAxisAttenuationDb == d.OffAxisAttenuationDb
                    && (SpectrumShapeByBand == null || Array.TrueForAll(SpectrumShapeByBand, v => v == 0))
                    && CoverageAngleByBandDeg == null && string.IsNullOrEmpty(DirectivityFilePath) && string.IsNullOrEmpty(GllFilePath);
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
