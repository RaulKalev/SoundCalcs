using System.Collections.Generic;

namespace SoundCalcs.Domain
{
    /// <summary>
    /// Central constants for 7-octave-band acoustic analysis (125 Hz – 8 kHz).
    /// All arrays are indexed 0–6 corresponding to the seven standard octave bands.
    /// </summary>
    public static class OctaveBands
    {
        /// <summary>Number of octave bands.</summary>
        public const int Count = 7;

        /// <summary>Center frequencies in Hz.</summary>
        public static readonly double[] CenterFrequencies =
            { 125, 250, 500, 1000, 2000, 4000, 8000 };

        /// <summary>Short display labels for UI headers.</summary>
        public static readonly string[] Labels =
            { "125", "250", "500", "1k", "2k", "4k", "8k" };

        /// <summary>
        /// IEC 60268-16 modulation frequencies in Hz (14 values per octave band).
        /// </summary>
        public static readonly double[] ModulationFrequencies =
        {
            0.63, 0.80, 1.00, 1.25, 1.60, 2.00, 2.50,
            3.15, 4.00, 5.00, 6.30, 8.00, 10.0, 12.5
        };

        /// <summary>
        /// IEC 60268-16:2011 male-speech octave weighting factors α_k (Table A.1).
        /// STI = Σ α_k·MTI_k − Σ β_k·√(MTI_k·MTI_k+1); Σα − Σβ = 1.
        /// </summary>
        public static readonly double[] MaleAlpha =
            { 0.085, 0.127, 0.230, 0.233, 0.309, 0.224, 0.173 };

        /// <summary>IEC 60268-16:2011 male-speech redundancy factors β_k (6 adjacent-band pairs).</summary>
        public static readonly double[] MaleBeta =
            { 0.085, 0.078, 0.065, 0.011, 0.047, 0.095 };

        /// <summary>IEC 60268-16:2011 female-speech octave weighting factors α_k (125 Hz unused).</summary>
        public static readonly double[] FemaleAlpha =
            { 0.000, 0.117, 0.223, 0.216, 0.328, 0.250, 0.194 };

        /// <summary>IEC 60268-16:2011 female-speech redundancy factors β_k.</summary>
        public static readonly double[] FemaleBeta =
            { 0.000, 0.099, 0.066, 0.062, 0.025, 0.076 };

        /// <summary>
        /// IEC 60268-16:2011 standard male speech spectrum: octave-band levels in dB relative
        /// to the broadband speech level (125 Hz – 8 kHz). Used as the STI test signal.
        /// </summary>
        public static readonly double[] MaleSpeechSpectrumDb =
            { 2.9, 2.9, -0.8, -6.8, -12.8, -18.8, -24.8 };

        /// <summary>
        /// IEC 60268-16:2011 standard female speech spectrum (125 Hz is not part of female
        /// speech: effectively silent).
        /// </summary>
        public static readonly double[] FemaleSpeechSpectrumDb =
            { -100, 5.3, -1.9, -9.1, -15.8, -16.7, -18.0 };

        /// <summary>
        /// Fraction of broadband energy per band for a spectrum given as relative dB levels
        /// (null = flat). The fractions sum to 1, so a shape never changes the total level.
        /// </summary>
        public static double[] EnergyFractions(double[] relativeDb)
        {
            var w = new double[Count];
            double sum = 0;
            for (int k = 0; k < Count; k++)
            {
                w[k] = relativeDb != null && relativeDb.Length == Count ? System.Math.Pow(10.0, relativeDb[k] / 10.0) : 1.0;
                sum += w[k];
            }
            for (int k = 0; k < Count; k++)
                w[k] /= sum;
            return w;
        }

        /// <summary>
        /// IEC 60268-16:2011 absolute speech reception threshold per octave band, dB SPL
        /// (Table A.3). Adds to the effective noise so very quiet signals lose intelligibility.
        /// </summary>
        public static readonly double[] ReceptionThresholdDb =
            { 46, 27, 12, 6.5, 7.5, 8, 12 };

        /// <summary>
        /// IEC 60268-16:2011 level-dependent auditory masking: the band below masks band k
        /// with intensity I_{k-1}·10^(amdB/10), where amdB depends on that band's level L (dB).
        /// </summary>
        public static double AuditoryMaskingDb(double lowerBandLevelDb)
        {
            double l = lowerBandLevelDb;
            if (l < 63) return 0.5 * l - 65;
            if (l < 67) return 1.8 * l - 146.9;
            if (l < 100) return 0.5 * l - 59.8;
            return -10;
        }

        /// <summary>
        /// Per-band transmission loss of a wall relative to its single-number rating, in dB: the reference
        /// contour that defines the rating (ASTM E413 STC contour; the ISO 717-1 Rw reference curve has the same
        /// octave values), 0 at 500 Hz, flat above 1.25 kHz; 8 kHz continues the flat top.
        /// Used for walls only the rating is known of; the catalogue's wall types have their own values per band.
        /// </summary>
        public static readonly double[] StcBandOffsets =
            { -16, -7, 0, 3, 4, 4, 4 };

        /// <summary>
        /// A-weighting correction values in dB per octave band (IEC 61672-1).
        /// Apply before energy summation to obtain dBA from per-band SPL values.
        /// Values for 125 Hz – 8 kHz: [-16.1, -8.6, -3.2, 0.0, 1.2, 1.0, -1.1]
        /// </summary>
        public static readonly double[] AWeightingDb =
            { -16.1, -8.6, -3.2, 0.0, 1.2, 1.0, -1.1 };

        /// <summary>
        /// Air absorption coefficients in dB/m at 20 °C, 50 % RH (ISO 9613-1).
        /// </summary>
        public static readonly double[] AirAbsorption =
            { 0.001, 0.003, 0.006, 0.012, 0.026, 0.065, 0.175 };

        /// <summary>
        /// Default RT60 values in seconds (typical office / classroom).
        /// </summary>
        public static readonly double[] DefaultRT60 =
            { 0.8, 0.7, 0.6, 0.5, 0.5, 0.4, 0.4 };

        /// <summary>
        /// Default per-band background noise levels in dB SPL (NC-30 approximation).
        /// </summary>
        public static readonly double[] DefaultBackgroundNoise =
            { 52, 44, 38, 34, 30, 27, 25 };

        /// <summary>
        /// Offset to distribute a broadband SPL equally across 7 bands:
        /// perBandSpl = broadbandSpl + BroadbandToBandOffset.
        /// Equal energy split: -10*log10(7) ≈ -8.45 dB.
        /// </summary>
        public const double BroadbandToBandOffset = -8.4510;

        // --- Wall absorption presets (per-octave-band α coefficients) ---
        // Values from published acoustic data tables.

        /// <summary>
        /// Per-octave-band absorption coefficients for common wall surface materials.
        /// Key = <see cref="WallAbsorptionPreset"/>, Value = double[7] (125–8k Hz).
        /// </summary>
        public static readonly Dictionary<WallAbsorptionPreset, double[]> AbsorptionPresets =
            new Dictionary<WallAbsorptionPreset, double[]>
            {
                { WallAbsorptionPreset.Drywall,       new[] { 0.29, 0.10, 0.05, 0.04, 0.07, 0.09, 0.09 } },
                { WallAbsorptionPreset.Concrete,       new[] { 0.01, 0.01, 0.02, 0.02, 0.02, 0.03, 0.03 } },
                { WallAbsorptionPreset.Brick,          new[] { 0.03, 0.03, 0.03, 0.04, 0.05, 0.07, 0.07 } },
                { WallAbsorptionPreset.Glass,          new[] { 0.35, 0.25, 0.18, 0.12, 0.07, 0.05, 0.05 } },
                { WallAbsorptionPreset.AcousticPanel,  new[] { 0.20, 0.50, 0.80, 0.90, 0.85, 0.80, 0.75 } },
                { WallAbsorptionPreset.Carpet,         new[] { 0.02, 0.06, 0.14, 0.37, 0.60, 0.65, 0.65 } },
                { WallAbsorptionPreset.AcousticTile,   new[] { 0.50, 0.70, 0.60, 0.70, 0.70, 0.50, 0.50 } },
                { WallAbsorptionPreset.Custom,         new[] { 0.10, 0.10, 0.10, 0.10, 0.10, 0.10, 0.10 } },
                { WallAbsorptionPreset.Wood,           new[] { 0.14, 0.10, 0.06, 0.08, 0.10, 0.10, 0.10 } },
                { WallAbsorptionPreset.Curtain,        new[] { 0.07, 0.31, 0.49, 0.75, 0.70, 0.60, 0.60 } },
                // An opening absorbs everything that reaches it: no reflection
                { WallAbsorptionPreset.Open,           new[] { 1.00, 1.00, 1.00, 1.00, 1.00, 1.00, 1.00 } },
            };

        /// <summary>
        /// Compute ISO 9613-1 air absorption coefficients for given temperature and humidity.
        /// Returns dB/m for each of the 7 octave bands.
        /// </summary>
        public static double[] ComputeAirAbsorption(double temperatureC, double relativeHumidityPct = 50.0)
        {
            double T = temperatureC + 273.15; // Kelvin
            double T0 = 293.15;
            double Trel = T / T0;
            double h = relativeHumidityPct;

            // Saturation vapor pressure ratio (ISO 9613-1 Eq. 3)
            double psat = System.Math.Pow(10.0, -6.8346 * System.Math.Pow(273.16 / T, 1.261) + 4.6151);
            double hAbs = h * psat; // molar concentration of water vapor

            // Relaxation frequencies (ISO 9613-1 Eq. 4–5)
            double frO = 24.0 + 4.04e4 * hAbs * (0.02 + hAbs) / (0.391 + hAbs);
            double frN = System.Math.Pow(Trel, -0.5) * (9.0 + 280.0 * hAbs
                * System.Math.Exp(-4.170 * (System.Math.Pow(Trel, -1.0 / 3.0) - 1.0)));

            var result = new double[Count];
            for (int k = 0; k < Count; k++)
            {
                double f = CenterFrequencies[k];
                double f2 = f * f;

                // ISO 9613-1 Eq. 1: absorption in Np/m, converted to dB/m
                double alpha = 8.686 * f2 * (
                    1.84e-11 * System.Math.Pow(Trel, 0.5)
                    + System.Math.Pow(Trel, -2.5) * (
                        0.01275 * System.Math.Exp(-2239.1 / T) / (frO + f2 / frO)
                      + 0.1068  * System.Math.Exp(-3352.0 / T) / (frN + f2 / frN)
                    )
                );

                result[k] = System.Math.Max(alpha, 0.0001);
            }
            return result;
        }
    }

    /// <summary>
    /// Predefined wall surface absorption presets.
    /// </summary>
    public enum WallAbsorptionPreset
    {
        Drywall,
        Concrete,
        Brick,
        Glass,
        AcousticPanel,
        Carpet,
        AcousticTile,
        Custom,
        // Appended so existing serialized values keep their meaning
        Wood,
        Curtain,
        Open
    }
}
