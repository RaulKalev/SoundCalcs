using System;
using SoundCalcs.Domain;

namespace SoundCalcs.Compute
{
    /// <summary>
    /// A speaker whose opening angles differ between the horizontal and the vertical plane: columns, line arrays and
    /// rectangular horns, standing upright. The horizontal plane holds the axis, the vertical one the axis and the line up
    /// from it, so both tilt with the speaker.
    /// </summary>
    /// <remarks>
    /// A column is narrow around its own length and wide around it, so a direction is taken apart that way: α is its angle
    /// out of the wide plane, β its turn from the axis within that plane.
    /// <code>g = cos^n(α) · ((1 + cos β) / 2)^m</code>
    /// n and m follow from the sheet's angles: −6 dB at half of each. The second factor is a cardioid at 180° and reaches
    /// past it, as columns do (210° at 1 kHz); at 360° it is 1. Below −6 dB the level bends to the off-axis floor, as in
    /// <see cref="SimpleConeProvider"/>. A band with the same angle in both planes is that provider's cone.
    /// <para>
    /// Checked against the Q factors Bosch prints per octave for its LBC3200/00, LBC3201/00 and LBC3210/00 (TwoPlaneTests):
    /// with <see cref="SpeakerProfileMapping.ColumnOffAxisDb"/> the radiated power is right within 1.5 dB rms.
    /// </para>
    /// </remarks>
    public class TwoPlaneProvider : ISpeakerDirectivityProvider
    {
        /// <summary>From here on (full angle) a plane counts as all round, as in <see cref="SimpleConeProvider"/>.</summary>
        const double AllRoundDeg = 179;

        struct Band
        {
            /// <summary>The same angle in both planes, or all round in both: the cone knows it.</summary>
            public bool IsCone;
            /// <summary>The narrower plane is the vertical one (a standing column).</summary>
            public bool NarrowIsVertical;
            /// <summary>Exponents n (narrow plane) and m (wide plane).</summary>
            public double Narrow, Wide;
        }

        readonly SimpleConeProvider _cone;
        readonly Band[] _bands = new Band[OctaveBands.Count];
        readonly double _floor;

        public double OnAxisSplAtOneMeter { get; }

        /// <summary>Q at 1 kHz.</summary>
        public double DirectivityFactor { get; }

        /// <param name="onAxisSplDb">On-axis SPL at 1 m in dB.</param>
        /// <param name="offAxisAttenuationDb">Level outside the beam against the axis, dB (negative).</param>
        /// <param name="horizontalDeg">Full −6 dB opening angle per octave band in the horizontal plane.</param>
        /// <param name="verticalDeg">The same in the vertical plane.</param>
        public TwoPlaneProvider(double onAxisSplDb, double offAxisAttenuationDb, double[] horizontalDeg, double[] verticalDeg)
        {
            OnAxisSplAtOneMeter = onAxisSplDb;
            _floor = Math.Pow(10.0, Math.Min(0.0, offAxisAttenuationDb) / 20.0);
            _cone = new SimpleConeProvider(onAxisSplDb, 60, offAxisAttenuationDb, horizontalDeg);
            for (int k = 0; k < _bands.Length; k++)
            {
                double h = horizontalDeg[k], v = verticalDeg[k];
                double narrow = Math.Min(h, v), wide = Math.Max(h, v);
                _bands[k] = new Band
                {
                    IsCone = narrow >= AllRoundDeg || wide - narrow < 0.5,
                    NarrowIsVertical = v <= h,
                    Narrow = Math.Log(0.5) / Math.Log(Math.Cos(Math.Max(narrow / 2, 1) * Math.PI / 180)),
                    Wide = wide >= 359 ? 0 : Math.Log(0.5) / Math.Log((1 + Math.Cos(Math.Max(wide / 2, 1) * Math.PI / 180)) / 2)
                };
            }
            DirectivityFactor = SPLCalculator.DirectivityQ(this, new Vec3(1, 0, 0), 3);
        }

        public double GetDirectivityGain(Vec3 facingDirection, Vec3 toReceiver) => GetDirectivityGainForBand(facingDirection, toReceiver, 3);

        public double GetDirectivityGainForBand(Vec3 facingDirection, Vec3 toReceiver, int bandIndex)
        {
            Band band = _bands[bandIndex];
            if (band.IsCone) return _cone.GetDirectivityGainForBand(facingDirection, toReceiver, bandIndex);

            double ahead = Math.Max(-1.0, Math.Min(1.0, Vec3.Dot(facingDirection, toReceiver)));
            // To the side: along the horizontal line square to the axis. A speaker facing straight up or down has none of its
            // own; wall speakers never do (JobInputBuilder.ResolveFacing)
            double level = Math.Sqrt(facingDirection.X * facingDirection.X + facingDirection.Y * facingDirection.Y);
            double aside = level > 1e-6
                ? (toReceiver.X * facingDirection.Y - toReceiver.Y * facingDirection.X) / level
                : toReceiver.Y;

            // Out of the wide plane: squared, upwards for a standing column, sideways for a speaker narrower across
            double out2 = band.NarrowIsVertical ? 1 - ahead * ahead - aside * aside : aside * aside;
            double cosOut = Math.Sqrt(Math.Max(0, Math.Min(1, 1 - out2)));
            if (cosOut < 1e-6) return _floor;      // along the column itself, where β has no meaning
            double gain = Math.Pow(cosOut, band.Narrow);
            if (band.Wide > 0)
            {
                double cosTurn = Math.Max(-1.0, Math.Min(1.0, ahead / cosOut));
                gain *= Math.Pow((1 + cosTurn) / 2, band.Wide);
            }
            return SimpleConeProvider.BendToFloor(gain, _floor);
        }
    }
}
