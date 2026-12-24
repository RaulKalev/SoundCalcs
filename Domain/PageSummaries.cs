using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SoundCalcs.Domain
{
    /// <summary>
    /// The short texts that say how things stand without opening anything: at the end of a folded row and in the row about the
    /// ceiling heights.
    /// </summary>
    public static class PageSummaries
    {
        private static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        /// <summary>Which rooms' ceiling height is known.</summary>
        public class Ceilings
        {
            public string Title { get; set; } = "";
            public string Detail { get; set; } = "";

            /// <summary>Whether a height is assumed somewhere, which the results depend on.</summary>
            public bool IsGuess { get; set; }
        }

        public static Ceilings CeilingHeights(IEnumerable<RoomPolygon> rooms, double assumedM)
        {
            List<RoomPolygon> all = (rooms ?? Enumerable.Empty<RoomPolygon>()).ToList();
            if (all.Count == 0) return new Ceilings { Title = "No rooms yet", Detail = "They appear here once the walls are detected on the Model page" };
            int assumed = all.Count(r => r.CeilingSource == CeilingHeightSource.Assumed);
            string high = $"counted as {N(assumedM)} m high";
            if (all.Count == 1)
                return assumed == 0
                    ? new Ceilings { Title = $"The ceiling is at {N(all[0].CeilingHeightM)} m", Detail = "Open the row below to change it" }
                    : new Ceilings { Title = "The height is not known", Detail = $"The room is {high}", IsGuess = true };
            if (assumed == 0) return new Ceilings { Title = $"Known for all {all.Count} rooms", Detail = "Open the row below to see or change them" };
            return new Ceilings
            {
                Title = assumed == all.Count ? $"Not known for any of the {all.Count} rooms" : $"Known for {all.Count - assumed} of {all.Count} rooms",
                Detail = (assumed == all.Count ? $"All are {high}" : assumed == 1 ? $"The other one is {high}" : $"The other {assumed} are {high}"),
                IsGuess = true
            };
        }

        public static string ListeningPoints(double spacingM, double heightM) => $"Every {N(spacingM)} m, {N(heightM)} m above the floor";

        /// <summary>The octave-band values in short, at 1 kHz. The reverberation is left out while every room gets its own.</summary>
        public static string Bands(double rt60At1k, double noiseAt1k, bool reverberationPerRoom) =>
            (reverberationPerRoom ? "Noise " : $"Reverberation {N(rt60At1k)} s, noise ") + $"{N(noiseAt1k)} dB at 1 kHz";
    }
}
