using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace SoundCalcs.Domain
{
    /// <summary>Where the material of a room's ceiling came from. Stored: append only.</summary>
    public enum CeilingSurfaceSource
    {
        /// <summary>Nothing known about this room: the area's ceiling, chosen on the Room page.</summary>
        Area,
        /// <summary>The floor or roof above the room.</summary>
        ModelSlab,
        /// <summary>The Revit room's "Ceiling Finish".</summary>
        RoomFinish,
        /// <summary>The ceiling elements above the room.</summary>
        ModelCeiling,
        /// <summary>Chosen for the room on the Room page.</summary>
        Entered
    }

    /// <summary>One kind of ceiling above a room and how much of the room it covers.</summary>
    public class CeilingPart
    {
        /// <summary>The ceiling's name in the model ("L-3.2 puitliist ripplagi"); empty when it has none.</summary>
        public string Name { get; set; } = "";

        /// <summary>What it is made of; null = its name and layers don't say, the area's ceiling counts.</summary>
        public WallAbsorptionPreset? Surface { get; set; }

        /// <summary>Its part of the room's ceiling, 0 to 1.</summary>
        public double Share { get; set; } = 1;

        public CeilingPart Clone() => (CeilingPart)MemberwiseClone();
    }

    /// <summary>What the user chose for every ceiling of one name in the area; overrides what its name and layers say.</summary>
    public class CeilingTypeChoice
    {
        public string Name { get; set; } = "";

        /// <summary>Null = the area's ceiling.</summary>
        public WallAbsorptionPreset? Surface { get; set; }

        public CeilingTypeChoice Clone() => (CeilingTypeChoice)MemberwiseClone();

        public static CeilingTypeChoice Find(IEnumerable<CeilingTypeChoice> choices, string name) =>
            choices?.FirstOrDefault(c => c != null && SameName(c.Name, name));

        /// <summary>What a ceiling named <paramref name="name"/> counts as: the user's choice, else <paramref name="read"/>.</summary>
        public static WallAbsorptionPreset? Resolve(IEnumerable<CeilingTypeChoice> choices, string name, WallAbsorptionPreset? read)
        {
            CeilingTypeChoice own = Find(choices, name);
            return own != null ? own.Surface : read;
        }

        /// <summary>
        /// The same architect uses the same types on every floor: ceilings met for the first time in this area take over what
        /// was chosen for them in another one.
        /// </summary>
        public static void TakeOver(List<CeilingTypeChoice> own, IEnumerable<string> newNames, IEnumerable<CeilingTypeChoice> ofOtherAreas)
        {
            List<CeilingTypeChoice> others = ofOtherAreas.ToList();
            foreach (string name in newNames)
                if (Find(own, name) == null && Find(others, name) is CeilingTypeChoice c) own.Add(c.Clone());
        }

        public static bool SameName(string a, string b) => string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The ceilings of one name in an area's rooms, for the Room page's list.</summary>
    public class CeilingTypeUse
    {
        public string Name { get; set; } = "";

        /// <summary>What its name and layers say it is made of; null = they don't.</summary>
        public WallAbsorptionPreset? Read { get; set; }

        /// <summary>The user chose for it.</summary>
        public bool IsChosen { get; set; }

        /// <summary>What it counts as; null = the area's ceiling.</summary>
        public WallAbsorptionPreset? Surface { get; set; }

        /// <summary>Some room counts with it: not all of them have a material of their own.</summary>
        public bool IsUsed { get; set; } = true;

        /// <summary>Nobody knows what it is made of, and it matters.</summary>
        public bool IsUnknown => IsUsed && !IsChosen && Read == null;

        /// <summary>Rooms that have it, and how much of their floor area lies under it.</summary>
        public int RoomCount { get; set; }
        public double AreaM2 { get; set; }

        /// <summary>Every name in <paramref name="rooms"/>, the unknown ones first, then the ones covering most.</summary>
        public static List<CeilingTypeUse> In(IEnumerable<(RoomPolygon Room, RoomSettings Settings)> rooms, IEnumerable<CeilingTypeChoice> choices)
        {
            var types = new List<CeilingTypeUse>();
            foreach (var g in rooms.Where(r => r.Settings != null && r.Settings.ModelCeilingCounts(r.Room.CeilingHeightM))
                .SelectMany(r => r.Settings.ModelCeiling.Select(p => (r.Room, Part: p, IsUsed: r.Settings.CeilingSurface == null)))
                .GroupBy(x => x.Part.Name ?? "", StringComparer.OrdinalIgnoreCase))
            {
                WallAbsorptionPreset? read = g.GroupBy(x => x.Part.Surface)
                    .OrderByDescending(s => s.Sum(x => x.Part.Share * x.Room.EffectiveAreaM2)).First().Key;
                types.Add(new CeilingTypeUse
                {
                    Name = g.Key,
                    Read = read,
                    IsChosen = CeilingTypeChoice.Find(choices, g.Key) != null,
                    Surface = CeilingTypeChoice.Resolve(choices, g.Key, read),
                    IsUsed = g.Any(x => x.IsUsed),
                    RoomCount = g.Select(x => x.Room).Distinct().Count(),
                    AreaM2 = g.Sum(x => x.Part.Share * x.Room.EffectiveAreaM2)
                });
            }
            return types.OrderByDescending(t => t.Read == null).ThenByDescending(t => t.AreaM2)
                .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    /// <summary>What a ray going up from a room met first: how high it is and everything the model says about what it is made of.</summary>
    public class CeilingHit
    {
        public CeilingHit() { }
        public CeilingHit(double heightM, bool isCeiling, string typeName = "", params string[] layers)
        {
            HeightM = heightM;
            IsCeiling = isCeiling;
            TypeName = typeName;
            Layers = layers.ToList();
        }

        public double HeightM { get; set; }

        /// <summary>A ceiling element, not a floor or roof.</summary>
        public bool IsCeiling { get; set; }

        public string TypeName { get; set; } = "";

        /// <summary>Description, comments and product of the type: architects often name a type "L-3" and explain it there.</summary>
        public string Notes { get; set; } = "";

        /// <summary>Material of the face the ray met: the side the room sees. Empty when the model does not say.</summary>
        public string FaceMaterial { get; set; } = "";

        /// <summary>The materials of its layers.</summary>
        public List<string> Layers { get; set; } = new List<string>();

        /// <summary>Whether <see cref="Layers"/> go from top to bottom (Revit's own types); IFC ones come in any order.</summary>
        public bool LayersInOrder { get; set; }
    }

    /// <summary>
    /// What a ceiling is made of, from its name, its layers and its description, in Estonian or English. Only what they say:
    /// "Ripplagi" (suspended ceiling) alone can be plasterboard or mineral wool, so it stays unknown.
    /// </summary>
    public static class CeilingMaterialEstimator
    {
        const string Wool = @"(?<!wood[\s-])\bwool|villa?(?:plaa|matt)|(?<!puit)vill(?![a-zõäöü])|mineraal|mineral\s*wool|insulat|soojustus|isolatsioon|absorber";
        const string WoodWords = @"puit|puidu|wood|timber|vineer|plywood|\bclt\b|ristkiht|spoon|veneer|\bmdf\b|\bosb\b|laudis|laudvooder|voodrilau|\bhaab|\blepp|\bmänd|\bmänni|\bkuusk|\bkuuse|\btamm|\bkask|\bkase|\boak\b|\bpine\b|\bbirch\b|\blarch\b|\bash\b|\bspruce\b";
        const string GypsumWords = @"kips(?!i?krohv)|gyps(?!um\s*plaster(?!\s*board))|\bgwb\b|dry\s*wall|plaster\s*board|gyproc|\bgk[blf]\b";
        const string ConcreteWords = @"betoo?n|concrete|monoliit|õõnespan|hollow\s*core|bauroc|aeroc|\bfibo|kergplokk|kergbeton|krohv|stucco|\bplaster(?:ed)?\b";

        /// <summary>What <paramref name="hit"/> is made of, or null when the model does not say.</summary>
        public static WallAbsorptionPreset? Estimate(CeilingHit hit)
        {
            if (hit == null) return null;
            List<string> layers = (hit.Layers ?? new List<string>()).Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
            string seen = !string.IsNullOrWhiteSpace(hit.FaceMaterial) ? hit.FaceMaterial
                : hit.LayersInOrder || layers.Count == 1 ? layers.LastOrDefault() : null;
            return hit.IsCeiling ? OfCeiling(hit, seen, layers) : OfSlab(hit, seen, layers);
        }

        /// <summary>What a description says, for example the Revit room's "Ceiling Finish"; null when it names no material.</summary>
        public static WallAbsorptionPreset? FromText(string text) => FromText(text, false);

        // The type's name says most: its layers are often left as they were in the type it was copied from
        private static WallAbsorptionPreset? OfCeiling(CeilingHit hit, string seen, List<string> layers)
        {
            bool wool = layers.Any(l => l != seen && Is(Clean(l), Wool));
            WallAbsorptionPreset? byName = FromText(CleanName(hit.TypeName), wool), bySeen = FromText(seen, wool);
            if (byName == null) byName = FromText(hit.Notes, wool);
            if (byName != null) return bySeen != null && IsFinerThan(bySeen.Value, byName.Value) ? bySeen : byName;
            if (bySeen != null) return bySeen;
            // The visible layer has only a colour ("RAL 9010"): the boards behind it, not the wool or the frame
            foreach (string layer in layers.Where(l => !Is(Clean(l), Wool)).Reverse())
                if (FromText(layer, wool) is WallAbsorptionPreset s) return s;
            return null;
        }

        // A floor's name tells what is on top of it, so only what is seen from below counts
        private static WallAbsorptionPreset? OfSlab(CeilingHit hit, string seen, List<string> layers)
        {
            bool concrete = layers.Any(l => Is(Clean(l), ConcreteWords));
            if (concrete && !hit.LayersInOrder) return WallAbsorptionPreset.Concrete;
            if (FromText(seen, false) is WallAbsorptionPreset s) return s;
            return concrete || Is(Clean(hit.TypeName), ConcreteWords) ? WallAbsorptionPreset.Concrete : (WallAbsorptionPreset?)null;
        }

        /// <summary>"Kips" in the name and "Gyptone" as its layer: the layer tells the same thing more exactly.</summary>
        private static bool IsFinerThan(WallAbsorptionPreset a, WallAbsorptionPreset b) =>
            b == WallAbsorptionPreset.Drywall && a == WallAbsorptionPreset.PerforatedGypsum ||
            b == WallAbsorptionPreset.Wood && a == WallAbsorptionPreset.WoodSlats ||
            b == WallAbsorptionPreset.AcousticTile && (a == WallAbsorptionPreset.MineralWoolTile || a == WallAbsorptionPreset.PerforatedGypsum ||
                a == WallAbsorptionPreset.WoodWool || a == WallAbsorptionPreset.WoodWoolOnMineralWool || a == WallAbsorptionPreset.WoodSlats);

        /// <param name="wool">Mineral wool lies behind it.</param>
        private static WallAbsorptionPreset? FromText(string text, bool wool)
        {
            string n = Clean(text);
            if (n.Length == 0) return null;
            wool |= Is(n, @"(?<!puit)vill(?:a|aga|\b)|mineral\s*wool|glass\s*wool");
            bool wood = Is(n, WoodWords), gypsum = Is(n, GypsumWords), metal = Is(n, @"metal|alumi|teras|steel|plekk");
            bool holes = Is(n, @"perfor|\baugu|\bauk|gyptone|rigitone|cleaneo|danoline");
            // "Akustikavill" and "acoustic insulation" lie behind a ceiling
            bool acoustic = Is(n, @"ak[uo]sti(?!\w*\s*(?:mineraal)?vill)|acousti(?!\w*\s*(?:insul|wool|batt))|heli\s*(?:neel|abs|summ)|sound\s*abs|neelav|absorb");

            // Wood wool cement boards ("TEP-plaat"). Not chipboard, "puitlaastplaat"
            if (Is(n, @"\btep\b|\btep[\s-]*plaa|teplaat|troldtekt|heradesign|cewood|träullit|puitvill|wood[\s-]*wool"))
                return wool ? WallAbsorptionPreset.WoodWoolOnMineralWool : WallAbsorptionPreset.WoodWool;
            if ((gypsum || !wood && !metal && Is(n, @"gyptone|rigitone|cleaneo|danoline")) && (holes || acoustic)) return WallAbsorptionPreset.PerforatedGypsum;
            // Slats or a perforated panel absorb by what is behind them; without it the wood itself counts
            if (wood && (Is(n, @"liist|slat|lamell|\bribi|grill|\brestlagi|\brest\b") || holes || acoustic))
                return wool || acoustic ? WallAbsorptionPreset.WoodSlats : WallAbsorptionPreset.Wood;
            if (Is(n, @"b[aä]ff?[ei]?l|basotect|melamii?n|akustika?\s*paneel|acoustic\s*panel|absorber\s*panel|akustiline\s*(?:saar|pilv)|akustika(?:saar|pilv)"))
                return WallAbsorptionPreset.AcousticPanel;

            double? rated = RatedAbsorption(n, acoustic);
            bool tiles = Is(n, @"ecophon|rockfon|gedina|parafon|eurocoustic");
            // Both makers also have plain tiles that hardly absorb (αw 0.25 to 0.3)
            if (tiles && Is(n, @"\bgamma\b|\bbas\b")) return null;
            if (tiles && !(rated < 0.8)) return WallAbsorptionPreset.MineralWoolTile;
            bool named = Is(n, @"armstrong|thermatex|\bamf\b|\bowa|\bact\b|mineraalvill|kivivill|klaasvill|villaplaa|mineral|kassett|moodul|modular|ceiling\s*tile|ripplae\s*plaat") ||
                Is(n, @"(?<!\d)(?:600?|1200?)\s*(?:mm)?\s*[x×]\s*(?:600?|1200?|1800?|2400?)(?!\d)|2'\s*x\s*[24]'");
            if (tiles || acoustic || metal && holes || named && !gypsum && !wood && !Is(n, @"insulat|soojustus|isolatsioon"))
            {
                if (metal && !holes && !acoustic) return null;   // plain metal panels
                return rated >= 0.8 ? WallAbsorptionPreset.MineralWoolTile : rated < 0.45 ? (WallAbsorptionPreset?)null : WallAbsorptionPreset.AcousticTile;
            }
            if (gypsum) return WallAbsorptionPreset.Drywall;
            if (Is(n, ConcreteWords)) return WallAbsorptionPreset.Concrete;
            if (Is(n, @"klaas|glass|glaz|skylight|valguskup")) return WallAbsorptionPreset.Glass;
            return wood ? WallAbsorptionPreset.Wood : (WallAbsorptionPreset?)null;
        }

        /// <summary>A stated αw, NRC or absorption class ("αw=0,95", "helineelduvusklass A"); null when there is none. "A2-s1,d0" is a fire class.</summary>
        private static double? RatedAbsorption(string n, bool acoustic)
        {
            Match m = Regex.Match(n, @"(?:α\s*w?|\baw|\balpha\s*w?|\bnrc)\s*[=:≥>]*\s*([01][.,]\d{1,2}|1)(?!\d)");
            if (m.Success) return double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
            m = acoustic ? Regex.Match(n, @"(?:klass|class)\s*([a-e])(?![a-z0-9])|(?<![a-z0-9])([a-e])\s*-?\s*(?:klass|class)") : Match.Empty;
            if (!m.Success) return null;
            // The lowest αw of each class (ISO 11654)
            switch ((m.Groups[1].Value + m.Groups[2].Value)[0])
            {
                case 'a': return 0.9;
                case 'b': return 0.8;
                case 'c': return 0.6;
                case 'd': return 0.3;
                default: return 0.15;
            }
        }

        /// <summary>A type's name without the family Revit puts in front of it and the element id it puts behind it in an IFC.</summary>
        public static string CleanName(string typeName)
        {
            string n = Regex.Replace((typeName ?? "").Trim(), @":\d{4,}$", "");
            int colon = n.LastIndexOf(':');
            return (colon >= 0 && colon < n.Length - 1 ? n.Substring(colon + 1) : n).Trim();
        }

        /// <summary>
        /// The type's name of a ceiling in a linked IFC. Revit names the type it makes "Compound Ceiling-L-9.1", because a type's
        /// name can't have a colon; the element's own IFC name still tells the family and the type apart ("Compound Ceiling:L-9.1:2947"),
        /// so the ceiling is called the same as in the Revit model.
        /// </summary>
        public static string NameInIfc(string typeName, string ifcName)
        {
            string own = Regex.Replace((ifcName ?? "").Trim(), @":\d{3,}$", "");
            string Plain(string s) => Regex.Replace(s ?? "", @"[^\p{L}\p{N}]+", "-").Trim('-').ToLowerInvariant();
            return own.Contains(":") && Plain(own) == Plain(typeName) ? own : typeName ?? "";
        }

        // "SA_kipslagi" and "*AB-Gypsum board" are words of their own; fibreglass is wool, not glass
        private static string Clean(string text) =>
            Regex.Replace(Regex.Replace((text ?? "").ToLowerInvariant(), @"fib(?:er|re)\s*glass|glass\s*wool", "mineral wool"), @"[\s_*]+", " ").Trim();

        private static bool Is(string n, string pattern) => Regex.IsMatch(n, pattern);
    }
}
