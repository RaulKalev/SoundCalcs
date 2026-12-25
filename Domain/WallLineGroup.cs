using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace SoundCalcs.Domain
{
    /// <summary>
    /// Describes an acoustic wall type: its sound insulation per octave band (and the STC rating it is named after)
    /// for sound passing through, and its surface material for sound reflecting off it.
    /// </summary>
    public class WallTypeInfo
    {
        public string Key { get; }
        public string DisplayName { get; }
        public int StcRating { get; }

        /// <summary>Laboratory sound reduction index R per octave band, dB (125 Hz … 8 kHz).</summary>
        public double[] InsulationByBand { get; }

        /// <summary>Surface material used for reflections and the RT60 estimate.</summary>
        public WallAbsorptionPreset Surface { get; }

        /// <summary>Per-octave-band absorption coefficients of <see cref="Surface"/>.</summary>
        public double[] AbsorptionByBand => OctaveBands.AbsorptionPresets[Surface];

        /// <param name="insulation">R per octave band; null = the contour of the rating.</param>
        public WallTypeInfo(string key, string displayName, int stcRating, WallAbsorptionPreset surface, double[] insulation = null)
        {
            Key = key;
            DisplayName = displayName;
            StcRating = stcRating;
            Surface = surface;
            InsulationByBand = insulation ?? WallInsulation.FromRating(stcRating);
        }

        public override string ToString() => DisplayName;
        public override bool Equals(object obj) => obj is WallTypeInfo other && Key == other.Key;
        public override int GetHashCode() => Key.GetHashCode();
    }

    /// <summary>
    /// Catalogue of common wall types: STC rating and laboratory R per octave band (125 Hz … 8 kHz).
    ///
    /// Each curve has the shape of its kind of wall, moved up or down by the same dB in every band until its rating
    /// (<see cref="WallInsulation.Rating"/>) is the type's. The shapes:
    /// - Glass: the generic values of EN 12758 (6 mm float, 10 mm laminated, 4-(6…16)-4) and, for the curtain wall and
    ///   acoustic glass, a measured 6-16-8.8 acoustic laminated unit, all from the Pilkington Optiphon leaflet.
    /// - Stud walls: UFC 3-450-01 (TM 5-805-4) table 4-6: one or two boards a side, staggered studs, and its additions for
    ///   mineral wool and for decoupled boards.
    /// - Doors and the movable partition: NBS Monograph 77 (1964), panels 633, 632, 639 and 650.
    /// - Concrete, block and brick: calculated, not measured. Mass law below the critical frequency, Cremer's equation
    ///   above it with the damping of a laboratory wall. The brick with a cavity takes the solid brick's shape.
    /// - Fabric curtain: the rating's contour. 8 kHz repeats 4 kHz where a source stops there.
    /// </summary>
    public static class WallTypeCatalog
    {
        private static double[] R(params double[] byBand) => byBand;

        public static readonly List<WallTypeInfo> All = new List<WallTypeInfo>
        {
            new WallTypeInfo("concrete_200",     "200mm Concrete — STC 55",               55, WallAbsorptionPreset.Concrete, R(37, 45, 52, 59, 66, 71, 71)),
            new WallTypeInfo("concrete_150",     "150mm Concrete — STC 50",               50, WallAbsorptionPreset.Concrete, R(33, 39, 46, 54, 61, 67, 67)),
            new WallTypeInfo("cmu_200",          "200mm CMU Block — STC 50",              50, WallAbsorptionPreset.Brick, R(34, 38, 46, 53, 60, 61, 61)),
            new WallTypeInfo("cmu_200_plaster",  "200mm CMU + Plaster — STC 55",          55, WallAbsorptionPreset.Concrete, R(39, 44, 51, 59, 65, 65, 65)),
            new WallTypeInfo("brick_230",        "230mm Brick — STC 52",                  52, WallAbsorptionPreset.Brick, R(35, 41, 49, 56, 62, 62, 62)),
            new WallTypeInfo("brick_double",     "Double Brick + Cavity — STC 58",        58, WallAbsorptionPreset.Brick, R(41, 47, 55, 62, 68, 68, 68)),
            new WallTypeInfo("stud_single",      "Single Stud 1×GWB — STC 35",           35, WallAbsorptionPreset.Drywall, R(16, 25, 33, 39, 45, 43, 47)),
            new WallTypeInfo("stud_single_2gwb", "Single Stud 2×GWB — STC 40",           40, WallAbsorptionPreset.Drywall, R(21, 31, 39, 45, 43, 45, 49)),
            new WallTypeInfo("stud_insulated",   "Single Stud Insulated 1×GWB — STC 42", 42, WallAbsorptionPreset.Drywall, R(22, 32, 41, 47, 54, 53, 56)),
            new WallTypeInfo("stud_insul_2gwb",  "Single Stud Insulated 2×GWB — STC 50", 50, WallAbsorptionPreset.Drywall, R(29, 40, 49, 55, 54, 57, 60)),
            new WallTypeInfo("stud_double",      "Double Stud 2×GWB — STC 55",           55, WallAbsorptionPreset.Drywall, R(34, 45, 55, 61, 59, 62, 65)),
            new WallTypeInfo("stud_staggered",   "Staggered Stud Insulated — STC 52",    52, WallAbsorptionPreset.Drywall, R(31, 42, 52, 59, 66, 65, 68)),
            new WallTypeInfo("metal_stud",       "Metal Stud 1×GWB — STC 38",            38, WallAbsorptionPreset.Drywall, R(19, 28, 36, 42, 48, 46, 50)),
            new WallTypeInfo("metal_stud_2gwb",  "Metal Stud 2×GWB — STC 45",            45, WallAbsorptionPreset.Drywall, R(26, 36, 44, 50, 48, 50, 54)),
            new WallTypeInfo("metal_insul_2gwb", "Metal Stud Insulated 2×GWB — STC 52",  52, WallAbsorptionPreset.Drywall, R(31, 42, 51, 57, 56, 59, 62)),
            new WallTypeInfo("glass_single",     "Single Glazing 6mm — STC 28",          28, WallAbsorptionPreset.Glass, R(15, 20, 27, 32, 24, 29, 29)),
            new WallTypeInfo("glass_double",     "Double Glazing — STC 33",               33, WallAbsorptionPreset.Glass, R(25, 21, 29, 39, 41, 35, 35)),
            new WallTypeInfo("glass_laminated",  "Laminated Glass 10mm — STC 36",         36, WallAbsorptionPreset.Glass, R(26, 28, 35, 35, 37, 46, 46)),
            new WallTypeInfo("glass_curtain",    "Curtain Wall / IGU — STC 38",          38, WallAbsorptionPreset.Glass, R(20, 27, 36, 47, 47, 53, 53)),
            new WallTypeInfo("glass_acoustic",   "Acoustic Glass — STC 42",              42, WallAbsorptionPreset.Glass, R(24, 31, 40, 51, 51, 57, 57)),
            new WallTypeInfo("door_hollow",      "Hollow Core Door — STC 20",             20, WallAbsorptionPreset.Wood, R(15, 20, 24, 19, 18, 22, 22)),
            new WallTypeInfo("door_solid",       "Solid Core Door — STC 30",              30, WallAbsorptionPreset.Wood, R(27, 27, 27, 26, 35, 41, 41)),
            new WallTypeInfo("door_acoustic",    "Acoustic Door — STC 40",                40, WallAbsorptionPreset.Wood, R(32, 36, 37, 37, 45, 49, 49)),
            new WallTypeInfo("partition_movable","Movable Partition — STC 42",            42, WallAbsorptionPreset.Drywall, R(21, 31, 43, 50, 51, 58, 58)),
            new WallTypeInfo("curtain_fabric",   "Fabric Curtain / Drape — STC 10",      10, WallAbsorptionPreset.Curtain, R(0, 1, 8, 11, 12, 12, 12)),
            new WallTypeInfo("open",             "Open (No Wall) — STC 0",                 0, WallAbsorptionPreset.Open),
        };

        public static WallTypeInfo Default => All[0];

        public static WallTypeInfo FindByKey(string key)
        {
            foreach (var w in All)
                if (w.Key == key) return w;
            return Default;
        }

        /// <summary>
        /// Returns the catalog entry whose STC rating is closest to <paramref name="stc"/>.
        /// </summary>
        public static WallTypeInfo FindClosestByStc(int stc)
        {
            WallTypeInfo best = All[0];
            int bestDiff = int.MaxValue;
            foreach (var w in All)
            {
                int diff = Math.Abs(w.StcRating - stc);
                if (diff < bestDiff) { bestDiff = diff; best = w; }
            }
            return best;
        }
    }

    /// <summary>
    /// Groups detail lines by their Revit line style, allowing the user
    /// to assign an acoustic wall type per line style.
    /// </summary>
    public class WallLineGroup
    {
        /// <summary>A copy with its own segments and values (the wall type is a shared catalog entry).</summary>
        public WallLineGroup Clone()
        {
            var c = (WallLineGroup)MemberwiseClone();
            c.Segments = (Segments ?? new List<WallSegment2D>()).Select(s => s.Clone()).ToList();
            c.InsulationByBand = (double[])InsulationByBand?.Clone();
            c.Models = Models == null ? null : new List<string>(Models);
            return c;
        }


        /// <summary>Name of the Revit line style (e.g. "Lines", "Wide Lines", custom styles).</summary>
        public string LineStyleName { get; set; } = "";

        // What ModelWallBuilder puts before a mark ("Door SU"), or alone where the model gives none
        private static readonly Regex Opening = new Regex(@"^(?:Doors|Windows)$|^(?:Door|Window)(?= \p{Lu}{1,8}$)", RegexOptions.CultureInvariant);

        /// <summary>
        /// <see cref="LineStyleName"/> as the window and the report show it: what SoundCalcs itself added to a name read from a
        /// model ("Door SU", "Column 500 x 500", ", low") in their language, the model's own name as it is.
        /// </summary>
        public string ShownName(Func<string, string> translate)
        {
            string name = LineStyleName ?? "", end = "";
            if (name.EndsWith(ModelWallBuilder.GroupSuffix, StringComparison.Ordinal)) end = ModelWallBuilder.GroupSuffix;
            else if (Models == null) return name;   // a drawn line's style; walls stored by older versions name no models, but end so
            if (name == ModelWallBuilder.EmptyOpeningGroup) return translate(name);
            name = name.Substring(0, name.Length - end.Length);
            if (name.EndsWith(ModelWallBuilder.LowSuffix, StringComparison.Ordinal))
            {
                name = name.Substring(0, name.Length - ModelWallBuilder.LowSuffix.Length);
                end = ", " + translate("low") + end;
            }
            const string column = "Column", building = "Column (building)";   // "Column" alone is a speaker
            if (IsObstacle && name.StartsWith(column + " ", StringComparison.Ordinal))
            {
                string post = translate(building);
                return (post == building ? column : post) + name.Substring(column.Length) + end;
            }
            Match m = Opening.Match(name);
            return (m.Success ? translate(m.Value) + name.Substring(m.Length) : name) + end;
        }

        /// <summary>Number of detail line segments with this style.</summary>
        public int SegmentCount { get; set; }

        /// <summary>Total length of segments in meters.</summary>
        public double TotalLengthM { get; set; }

        /// <summary>
        /// Wall height in metres; 0 = full height (floor to ceiling). Use for screens and
        /// low partitions: sound passes and diffracts over them.
        /// </summary>
        public double HeightM { get; set; }

        /// <summary>Assigned acoustic wall type.</summary>
        public WallTypeInfo WallType { get; set; } = WallTypeCatalog.Default;

        /// <summary>
        /// The laboratory sound reduction index R per octave band the user entered for these walls (from a datasheet or
        /// test report), dB; null = the wall type's values. The surface material always comes from the type.
        /// </summary>
        public double[] InsulationByBand { get; set; }

        /// <summary>Whether the entered values count (an opening insulates nothing, whatever was entered before).</summary>
        [JsonIgnore]
        public bool HasOwnInsulation => WallInsulation.IsValid(InsulationByBand) && !JobInputBuilder.IsOpening(WallType);

        /// <summary>R per octave band the calculation uses, before its allowance for flanking.</summary>
        [JsonIgnore]
        public double[] EffectiveInsulation =>
            HasOwnInsulation ? InsulationByBand : WallType?.InsulationByBand ?? WallInsulation.FromRating(0);

        /// <summary>The single number of <see cref="EffectiveInsulation"/>: the type's STC, or Rw of the entered values.</summary>
        [JsonIgnore]
        public int Rating => HasOwnInsulation ? WallInsulation.Rating(InsulationByBand) : WallType?.StcRating ?? 0;

        /// <summary>The rating with the name of its scale: "STC 55", or "Rw 48" for entered values.</summary>
        [JsonIgnore]
        public string RatingText => (HasOwnInsulation ? "Rw " : "STC ") + Rating.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// Columns and other small free-standing solids: their outlines block sound and close the gaps partitions
        /// leave at them, but they are no mirrors (no image sources) and don't shape the analysis boundary.
        /// </summary>
        public bool IsObstacle { get; set; }

        /// <summary>
        /// True once the user set the wall type, insulation or height; false while they are the detection's guess (detecting
        /// again may replace them, e.g. with an IFC file's rating). Null in settings saved by older versions:
        /// treated as the user's.
        /// </summary>
        public bool? UserEdited { get; set; }

        /// <summary>
        /// Whether nothing says what these walls are made of, so that their wall type is only a guess from the thickness (or, for
        /// drawn lines, the first one in the list). False once the user chose or confirmed it; null in areas stored by older versions.
        /// </summary>
        public bool? TypeGuessed { get; set; }

        /// <summary>Whether the user should look at the wall type. For older areas it is worked out from the name.</summary>
        [JsonIgnore]
        public bool NeedsCheck => TypeGuessed
            ?? (UserEdited == false && !IsObstacle && !JobInputBuilder.IsOpening(WallType) && !WallTypeEstimator.NamesWhatItIs(LineStyleName));

        /// <summary>Names of the models these walls were read from; null for drawn lines and walls stored by older versions.</summary>
        public List<string> Models { get; set; }

        /// <summary>The wall segments belonging to this group.</summary>
        public List<WallSegment2D> Segments { get; set; } = new List<WallSegment2D>();
    }
}
