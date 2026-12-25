using System;
using System.Collections.Generic;
using System.Linq;

namespace SoundCalcs.Domain
{
    /// <summary>A selectable room-surface finish (floor or ceiling) and its absorption preset.</summary>
    public class SurfaceMaterialInfo
    {
        public WallAbsorptionPreset Preset { get; }
        public string DisplayName { get; }

        /// <summary>Per-octave-band absorption coefficients (125 Hz – 8 kHz).</summary>
        public double[] AbsorptionByBand => OctaveBands.AbsorptionPresets[Preset];

        public SurfaceMaterialInfo(WallAbsorptionPreset preset, string displayName)
        {
            Preset = preset;
            DisplayName = displayName;
        }

        public override string ToString() => DisplayName;
        public override bool Equals(object obj) => obj is SurfaceMaterialInfo other && Preset == other.Preset;
        public override int GetHashCode() => Preset.GetHashCode();
    }

    /// <summary>Floor and ceiling finishes offered in the Grid tab.</summary>
    public static class SurfaceMaterialCatalog
    {
        public const WallAbsorptionPreset DefaultFloor = WallAbsorptionPreset.Concrete;
        public const WallAbsorptionPreset DefaultCeiling = WallAbsorptionPreset.Drywall;

        public static readonly List<SurfaceMaterialInfo> FloorOptions = new List<SurfaceMaterialInfo>
        {
            new SurfaceMaterialInfo(WallAbsorptionPreset.Concrete, "Hard floor (concrete / tile / vinyl)"),
            new SurfaceMaterialInfo(WallAbsorptionPreset.Wood,     "Wood / parquet"),
            new SurfaceMaterialInfo(WallAbsorptionPreset.Carpet,   "Carpet"),
        };

        public static readonly List<SurfaceMaterialInfo> CeilingOptions = new List<SurfaceMaterialInfo>
        {
            new SurfaceMaterialInfo(WallAbsorptionPreset.Drywall,               "Plasterboard / gypsum"),
            new SurfaceMaterialInfo(WallAbsorptionPreset.PerforatedGypsum,      "Perforated plasterboard"),
            new SurfaceMaterialInfo(WallAbsorptionPreset.Concrete,              "Concrete or plaster"),
            new SurfaceMaterialInfo(WallAbsorptionPreset.AcousticTile,          "Acoustic ceiling tiles"),
            new SurfaceMaterialInfo(WallAbsorptionPreset.MineralWoolTile,       "Class A acoustic tiles"),
            new SurfaceMaterialInfo(WallAbsorptionPreset.AcousticPanel,         "Acoustic panels / absorbers"),
            new SurfaceMaterialInfo(WallAbsorptionPreset.WoodWool,              "Wood wool boards"),
            new SurfaceMaterialInfo(WallAbsorptionPreset.WoodWoolOnMineralWool, "Wood wool on mineral wool"),
            new SurfaceMaterialInfo(WallAbsorptionPreset.Wood,                  "Wood panelling"),
            new SurfaceMaterialInfo(WallAbsorptionPreset.WoodSlats,             "Wood slats on mineral wool"),
            new SurfaceMaterialInfo(WallAbsorptionPreset.Glass,                 "Glass"),
        };

        /// <summary>Name of a ceiling material.</summary>
        public static string CeilingName(WallAbsorptionPreset preset) => Find(CeilingOptions, preset).DisplayName;

        /// <summary>
        /// What a room's ceiling is made of, the largest part first: "Glass", or "Acoustic ceiling tiles 75 %, glass 25 %".
        /// </summary>
        /// <param name="unknown">What a part of unknown material is called.</param>
        /// <param name="name">Names in another language.</param>
        public static string CeilingText(IEnumerable<CeilingPart> parts, string unknown, Func<WallAbsorptionPreset, string> name = null)
        {
            name = name ?? CeilingName;
            var kinds = (parts ?? Enumerable.Empty<CeilingPart>()).GroupBy(p => p.Surface)
                .Select(g => (Name: g.Key.HasValue ? name(g.Key.Value) : unknown, Share: g.Sum(p => p.Share)))
                .OrderByDescending(k => k.Share).ToList();
            if (kinds.Count < 2) return kinds.Count == 0 ? unknown : kinds[0].Name;
            double total = kinds.Sum(k => k.Share);
            return string.Join(", ", kinds.Select((k, i) =>
                (i == 0 ? k.Name : InSentence(k.Name)) +
                " " + (100 * k.Share / total).ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " %"));
        }

        /// <summary>"glass", "class A acoustic tiles".</summary>
        public static string InSentence(string name) => char.ToLowerInvariant(name[0]) + name.Substring(1);

        /// <summary>The option for <paramref name="preset"/>, or the list's first entry.</summary>
        public static SurfaceMaterialInfo Find(List<SurfaceMaterialInfo> options, WallAbsorptionPreset preset) =>
            options.FirstOrDefault(o => o.Preset == preset) ?? options[0];
    }
}
