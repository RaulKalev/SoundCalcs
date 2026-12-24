using System;
using SoundCalcs.Domain;

namespace SoundCalcs.Compute
{
    /// <summary>
    /// Stands in for GLL files, which can't be read: a generic 140° cone. Only projects that still have the
    /// withdrawn GLL profile get here, and the run checklist warns about it.
    /// </summary>
    public class GllStubProvider : ISpeakerDirectivityProvider
    {
        public double OnAxisSplAtOneMeter { get; }
        public double DirectivityFactor => _fallback.DirectivityFactor;

        private readonly SimpleConeProvider _fallback;

        /// <param name="onAxisSplDb">On-axis SPL at 1m in dB.</param>
        /// <param name="gllFilePath">Path stored for reference; not parsed in MVP.</param>
        public GllStubProvider(double onAxisSplDb = 90.0, string gllFilePath = "")
        {
            OnAxisSplAtOneMeter = onAxisSplDb;
            // Stub: use a reasonable default cone as approximation
            _fallback = new SimpleConeProvider(onAxisSplDb, 70.0, -10.0);

            if (!string.IsNullOrEmpty(gllFilePath))
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[SoundCalcs] GLL stub loaded for: {gllFilePath} (real parsing not yet implemented)");
            }
        }

        public double GetDirectivityGain(Vec3 facingDirection, Vec3 toReceiver)
        {
            return _fallback.GetDirectivityGain(facingDirection, toReceiver);
        }

        public double GetDirectivityGainForBand(Vec3 facingDirection, Vec3 toReceiver, int bandIndex)
        {
            return _fallback.GetDirectivityGainForBand(facingDirection, toReceiver, bandIndex);
        }
    }
}
