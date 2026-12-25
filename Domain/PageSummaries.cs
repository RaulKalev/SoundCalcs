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

        /// <summary>"1 room", "14 rooms".</summary>
        public static string Count(int n, string one, string many = null) => n == 1 ? "1 " + one : $"{n} {many ?? one + "s"}";

        /// <summary>Two lines about something, as in the first row of a card.</summary>
        public class Row
        {
            public string Title { get; set; } = "";
            public string Detail { get; set; } = "";
        }

        /// <summary>Where the walls came from, and how much there is.</summary>
        /// <param name="fromModel">Read from the models, not drawn as lines.</param>
        /// <param name="insideLines">The outline is still the one of lines drawn around a part of the floor.</param>
        public static Row Walls(IEnumerable<WallLineGroup> walls, double areaM2, int rooms, bool fromModel, string levelName, bool insideLines = false)
        {
            int pieces = (walls ?? Enumerable.Empty<WallLineGroup>()).Sum(w => w.SegmentCount);
            string area = areaM2.ToString("F0", CultureInfo.InvariantCulture) + " m²";
            if (pieces == 0 && areaM2 <= 0) return new Row { Title = "No walls yet", Detail = "Open the floor's plan view in Revit first" };
            if (pieces == 0) return new Row { Title = "Only the outline of the floor", Detail = $"{area}, no walls" };
            return new Row
            {
                Title = !fromModel ? "Walls from the lines you drew" : string.IsNullOrEmpty(levelName) ? "Walls read from the model" : $"Walls read from {levelName}",
                Detail = Count(pieces, "piece of wall", "pieces of wall") + (rooms > 0 ? ", " + Count(rooms, "room") : "") + (areaM2 > 0 ? ", " + area : "")
                    + (fromModel && insideLines ? ". Only the part inside the lines you drew counts: Clear and detect again for the whole floor." : "")
            };
        }

        /// <summary>What reading the walls gave, in the status line: "308 walls found on 2.korrus. 14 of the 53 types need a look."</summary>
        /// <param name="toCheck">Wall types whose material is a guess.</param>
        public static string WallsFound(int walls, int types, int toCheck, string floor) =>
            Count(walls, "wall") + " found" + (string.IsNullOrEmpty(floor) ? "" : " on " + floor) + "."
            + (toCheck == 0 ? "" : types == 1 ? (walls == 1 ? " Its type needs a look." : " Their type needs a look.") : toCheck == types ? $" {(types == 2 ? "Both" : "All " + types)} types need a look."
                : $" {toCheck} of the {types} types need{(toCheck == 1 ? "s" : "")} a look.");

        /// <summary>Which models the walls are read from.</summary>
        public static string Models(int used, int all, int missingFiles) =>
            (all <= 1 && used == 1 ? "This model" : used == 0 ? "None is ticked" : $"{used} of {all} ticked")
            + (missingFiles == 0 ? "" : missingFiles == 1 ? ", an .ifc file is missing" : $", {missingFiles} .ifc files are missing");

        /// <summary>Why the listed wall types should be looked at, and what became of the others.</summary>
        public static string WallTypesToCheck(IEnumerable<WallLineGroup> walls, bool fromModel)
        {
            List<WallLineGroup> all = (walls ?? Enumerable.Empty<WallLineGroup>()).ToList();
            int open = all.Count(w => w.NeedsCheck), others = all.Count - open;
            if (open == 0) return "";
            if (!fromModel) return "A line does not say what its wall is made of. Choose it for each line style.";
            return (open == 1 ? "Its name does not say what it is made of, so the type was guessed from the thickness."
                    : "Their names do not say what they are made of, so the type was guessed from the thickness.")
                + (others == 0 ? "" : others == 1 ? " The other one is known." : $" The other {others} are known.");
        }

        /// <summary>The selected walls in short: how high they are and how much sound they stop.</summary>
        public static string SelectedWall(WallLineGroup wall)
        {
            if (wall == null) return "";
            return (wall.HeightM > 0 ? $"{N(wall.HeightM)} m high, " : "Full height, ") + wall.RatingText;
        }

        /// <summary>What is known about the rooms' ceilings.</summary>
        public class Ceilings
        {
            public string Title { get; set; } = "";
            public string Detail { get; set; } = "";

            /// <summary>Whether something is assumed that the results depend on.</summary>
            public bool IsGuess { get; set; }

            /// <summary>Nothing was found, and nothing has to be done.</summary>
            public bool IsOpen { get; set; }
        }

        /// <summary>Which rooms' ceiling height is known.</summary>
        public static Ceilings CeilingHeights(IEnumerable<RoomPolygon> rooms, double assumedM)
        {
            List<RoomPolygon> all = (rooms ?? Enumerable.Empty<RoomPolygon>()).ToList();
            if (all.Count == 0) return new Ceilings { Title = "No rooms yet", Detail = "They appear here once the walls are detected on the Model page" };
            int assumed = all.Count(r => r.CeilingSource == CeilingHeightSource.Assumed);
            string high = $"counted as {N(assumedM)} m high";
            if (all.Count == 1)
                return assumed == 0
                    ? new Ceilings { Title = $"The ceiling is at {N(all[0].CeilingHeightM)} m", Detail = "Open the last row to change it" }
                    : new Ceilings { Title = "The height is not known", Detail = $"The room is {high}", IsGuess = true };
            if (assumed == 0) return new Ceilings { Title = $"Height known for all {all.Count} rooms", Detail = "Open the last row to see or change them" };
            return new Ceilings
            {
                Title = assumed == all.Count ? $"Height not known for any of the {all.Count} rooms" : $"Height known for {all.Count - assumed} of {all.Count} rooms",
                Detail = (assumed == all.Count ? $"All are {high}" : assumed == 1 ? $"The other one is {high}" : $"The other {assumed} are {high}"),
                IsGuess = true
            };
        }

        /// <summary>What is known about the rooms' ceiling material.</summary>
        /// <param name="types">The ceilings read from the model.</param>
        /// <param name="wasRead">The model was read since the area was opened.</param>
        public static Ceilings CeilingMaterials(IEnumerable<RoomPolygon> rooms, IEnumerable<CeilingTypeUse> types, bool wasRead)
        {
            List<RoomPolygon> all = (rooms ?? Enumerable.Empty<RoomPolygon>()).ToList();
            List<CeilingTypeUse> read = (types ?? Enumerable.Empty<CeilingTypeUse>()).ToList();
            int unknown = read.Count(t => t.IsUnknown), known = all.Count(r => r.CeilingParts != null);
            if (unknown > 0)
                return new Ceilings
                {
                    Title = unknown == 1 ? "1 ceiling type is not known" : $"{unknown} ceiling types are not known",
                    Detail = (unknown == 1 ? "Its name does not say what it is made of. Choose it below. " : "Their names do not say what they are made of. Choose it below. ")
                        + "Until then the ceiling chosen above counts.",
                    IsGuess = true
                };
            if (known == 0)
                return read.Count == 0 && !wasRead
                    ? new Ceilings { Title = "Material not read yet", Detail = "Read from model looks for it. Until then the ceiling chosen above counts.", IsOpen = true }
                    : new Ceilings { Title = read.Count == 0 ? "The model does not tell the material" : "Material as chosen above", Detail = "The ceiling chosen above counts", IsOpen = read.Count == 0 };
            if (known == all.Count)
                return all.Count == 1
                    ? new Ceilings { Title = SurfaceMaterialCatalog.CeilingText(all[0].CeilingParts, "as chosen above"),
                        Detail = all[0].CeilingSurfaceSource == CeilingSurfaceSource.Entered ? "Chosen for the room" : "Read from the model" }
                    : new Ceilings { Title = $"Material known for all {all.Count} rooms", Detail = "Open the rows below to see or change it" };
            return new Ceilings
            {
                Title = $"Material known for {known} of {all.Count} rooms",
                Detail = all.Count - known == 1 ? "The other one counts as the ceiling chosen above" : $"The other {all.Count - known} count as the ceiling chosen above"
            };
        }

        /// <summary>Which rooms the area's own ceiling counts for.</summary>
        public static string CeilingCountsFor(IEnumerable<RoomPolygon> rooms)
        {
            List<RoomPolygon> all = (rooms ?? Enumerable.Empty<RoomPolygon>()).ToList();
            int used = all.Count(r => r.CeilingParts == null || r.CeilingParts.Any(p => p.Surface == null));
            return used == all.Count ? "Where the model does not tell it" : used == 0 ? "Not used, every ceiling is known"
                : $"For {used} of {all.Count} rooms, see Ceilings";
        }

        /// <summary>The ceilings read from the model, at the end of their folded row.</summary>
        public static string CeilingTypes(int count, int unknown) => Count(count, "type") + (unknown > 0 ? $", {unknown} not known" : "");

        public static string ListeningPoints(double spacingM, double heightM) => $"Every {N(spacingM)} m, {N(heightM)} m above the floor";

        /// <summary>The octave-band values in short, at 1 kHz. The reverberation is left out while every room gets its own.</summary>
        public static string Bands(double rt60At1k, double noiseAt1k, bool reverberationPerRoom) =>
            (reverberationPerRoom ? "Noise " : $"Reverberation {N(rt60At1k)} s, noise ") + $"{N(noiseAt1k)} dB at 1 kHz";
    }
}
