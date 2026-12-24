using System;
using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Compute;
using SoundCalcs.Domain;

namespace SoundCalcs.Report
{
    /// <summary>How much quieter a speaker is off its axis in one octave band.</summary>
    public class SpeakerPolarCurve
    {
        public int Band { get; set; }
        /// <summary>"500", "1k", as in the tables.</summary>
        public string Label { get; set; } = "";
        /// <summary>Attenuation in dB (0 or less) at 0°, 2°, … 180° off the axis; to the side when <see cref="VerticalDb"/> is there.</summary>
        public double[] AttenuationDb { get; set; }
        /// <summary>The same up and down from the axis; null when the pattern is equal all around it.</summary>
        public double[] VerticalDb { get; set; }
    }

    /// <summary>
    /// A speaker's polar diagram: what the calculation really uses, whether it comes from opening angles, a cone or a
    /// polar table file. The same on both sides of the axis, as the calculation is; a speaker with angles of its own in the
    /// horizontal and the vertical plane has a curve for each.
    /// </summary>
    public class SpeakerPolar
    {
        public const double StepDeg = 2;

        /// <summary>The outer ring is 0 dB, the centre this.</summary>
        public const double CentreDb = -30;
        public const double RingDb = 6;

        /// <summary>500 Hz to 8 kHz: below that almost every speaker is as loud all round.</summary>
        static readonly int[] Bands = { 2, 3, 4, 5, 6 };

        public List<SpeakerPolarCurve> Curves { get; } = new List<SpeakerPolarCurve>();

        /// <summary>Whether the curves have a <see cref="SpeakerPolarCurve.VerticalDb"/>.</summary>
        public bool HasTwoPlanes => Curves.Any(c => c.VerticalDb != null);

        public static SpeakerPolar Of(SpeakerProfileMapping data)
        {
            ISpeakerDirectivityProvider p = DirectivityProviderFactory.Create(data);
            bool twoPlanes = p is TwoPlaneProvider;
            var polar = new SpeakerPolar();
            foreach (int k in Bands)
            {
                int n = (int)(180 / StepDeg) + 1;
                polar.Curves.Add(new SpeakerPolarCurve
                {
                    Band = k,
                    Label = OctaveBands.Labels[k],
                    AttenuationDb = Enumerable.Range(0, n).Select(i => AttenuationDb(p, k, i * StepDeg)).ToArray(),
                    VerticalDb = twoPlanes ? Enumerable.Range(0, n).Select(i => AttenuationDb(p, k, i * StepDeg, true)).ToArray() : null
                });
            }
            return polar;
        }

        /// <param name="vertical">Off the axis upwards instead of to the side.</param>
        public static double AttenuationDb(ISpeakerDirectivityProvider p, int band, double offAxisDeg, bool vertical = false)
        {
            double a = offAxisDeg * Math.PI / 180, off = Math.Sin(a);
            double gain = p.GetDirectivityGainForBand(new Vec3(1, 0, 0), new Vec3(Math.Cos(a), vertical ? 0 : off, vertical ? off : 0), band);
            return gain > 0 ? 20 * Math.Log10(gain) : double.NegativeInfinity;
        }
    }
}
