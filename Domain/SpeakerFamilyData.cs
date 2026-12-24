using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SoundCalcs.Domain
{
    /// <summary>One Revit parameter as <see cref="SpeakerFamilyData"/> looks at it (no Revit types).</summary>
    public class FamilyParameterValue
    {
        public string Name { get; set; } = "";

        /// <summary>The value of a text parameter, else null.</summary>
        public string Text { get; set; }

        /// <summary>The value of a number parameter in its natural unit (W, degrees, dB), else null.</summary>
        public double? Number { get; set; }
    }

    /// <summary>
    /// What a speaker's Revit family says about its acoustics. Office families name these parameters freely, so
    /// they are recognised by Estonian and English names ("Võimsus", "Tap power", "Tundlikkus",
    /// "ELENEA_ÜLD 905_Mudel", ...). Anything missing or ambiguous stays null.
    /// </summary>
    public class SpeakerFamilyData
    {
        public string Manufacturer { get; set; }
        public string Model { get; set; }

        /// <summary>dB at 1 m with 1 W.</summary>
        public double? SensitivityDb { get; set; }

        /// <summary>Power the speaker is tapped at, W.</summary>
        public double? PowerW { get; set; }

        /// <summary>Full coverage angle (−6 dB), degrees.</summary>
        public double? CoverageDeg { get; set; }

        /// <summary>True when speakers of the type carry different powers, so none was taken.</summary>
        public bool PowerVaries { get; set; }

        public bool IsEmpty => Manufacturer == null && Model == null && SensitivityDb == null
            && PowerW == null && CoverageDeg == null && !PowerVaries;

        /// <summary>"Bosch LB1-UM06E-1", or "" when the family names no product.</summary>
        public string ProductName => string.Join(" ", new[] { Manufacturer, Model }.Where(s => !string.IsNullOrEmpty(s)));

        /// <summary>One line for the Speakers page: what was found in the family.</summary>
        public string Summary
        {
            get
            {
                var parts = new List<string>();
                if (ProductName.Length > 0) parts.Add(ProductName);
                if (SensitivityDb is double s) parts.Add(Num(s) + " dB 1 W/1 m");
                if (PowerW is double p) parts.Add(Num(p) + " W");
                if (PowerVaries) parts.Add("power differs between speakers");
                if (CoverageDeg is double c) parts.Add(Num(c) + "°");
                return string.Join(", ", parts);
            }
        }

        static string Num(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        // ------------------------------------------------------------------ reading parameters

        static readonly string[] SensitivityNames =
            { "tundlikkus", "tundlikus", "sensitivity", "spl 1w 1m", "spl 1w", "helirohk 1w 1m" };
        // Most specific first: a tapped power says more than a rated one
        static readonly string[] PowerNames =
            { "tap power", "power tap", "valitud voimsus", "tap", "nimivoimsus", "rated power", "voimsus", "power", "wattage" };
        static readonly string[] NotTheQuantity = { " factor", " supply ", " tegur", " state " };
        static readonly string[] CoverageNames =
            { "katvusnurk", "hajumisnurk", "avanemisnurk", "kiirgusnurk", "coverage angle", "opening angle", "dispersion angle", "coverage", "dispersion" };
        static readonly string[] ManufacturerNames = { "tootja", "manufacturer" };
        static readonly string[] ModelNames = { "mudel", "tootekood", "model" };

        /// <summary>
        /// Reads the speaker data out of a family's parameters. Pass the instance's parameters before the type's:
        /// the first usable value of equally good names wins.
        /// </summary>
        public static SpeakerFamilyData FromParameters(IEnumerable<FamilyParameterValue> parameters)
        {
            var all = (parameters ?? Enumerable.Empty<FamilyParameterValue>()).Where(p => p != null).ToList();
            return new SpeakerFamilyData
            {
                Manufacturer = FindText(all, ManufacturerNames),
                Model = FindText(all, ModelNames),
                SensitivityDb = FindNumber(all, SensitivityNames, 50, 130, "db"),
                PowerW = FindNumber(all, PowerNames, 0.05, 5000, "w", "va"),
                CoverageDeg = FindNumber(all, CoverageNames, 5, 360, "°", "deg")
            };
        }

        /// <summary>
        /// One record for the speakers of a type. A value only some speakers carry, or that differs between them,
        /// is not taken for the whole type.
        /// </summary>
        public static SpeakerFamilyData Combine(IEnumerable<SpeakerFamilyData> speakers)
        {
            var all = (speakers ?? Enumerable.Empty<SpeakerFamilyData>()).Where(s => s != null).ToList();
            if (all.Count == 0) return null;
            var c = new SpeakerFamilyData
            {
                Manufacturer = Same(all.Select(s => s.Manufacturer)),
                Model = Same(all.Select(s => s.Model)),
                SensitivityDb = Same(all.Select(s => s.SensitivityDb)),
                PowerW = Same(all.Select(s => s.PowerW)),
                CoverageDeg = Same(all.Select(s => s.CoverageDeg)),
                PowerVaries = all.Select(s => s.PowerW).Distinct().Count() > 1
            };
            return c.IsEmpty ? null : c;
        }

        static T Same<T>(IEnumerable<T> values)
        {
            var d = values.Distinct().ToList();
            return d.Count == 1 ? d[0] : default(T);
        }

        /// <summary>Text of the parameter whose whole name (or the part after its last "_") is one of the names.</summary>
        static string FindText(List<FamilyParameterValue> all, string[] names)
        {
            foreach (string name in names)
                foreach (FamilyParameterValue p in all)
                {
                    if (p.Text == null || (Simplify(p.Name) != name && Simplify(LastPart(p.Name)) != name)) continue;
                    string v = p.Text.Trim();
                    // "/" and "-" are how templates write "not filled in"
                    if (v.Any(char.IsLetterOrDigit)) return v;
                }
            return null;
        }

        static double? FindNumber(List<FamilyParameterValue> all, string[] names, double min, double max, params string[] units)
        {
            foreach (string name in names)
                foreach (FamilyParameterValue p in all)
                {
                    string full = " " + Simplify(p.Name) + " ";
                    // "Power Factor", "Power supply": other quantities
                    if (!full.Contains(" " + name + " ") || NotTheQuantity.Any(full.Contains)) continue;
                    double? v = p.Number ?? ParseSingle(p.Text, units);
                    if (v is double d && d >= min && d <= max) return Math.Round(d, 3);
                }
            return null;
        }

        /// <summary>
        /// The number a text starts with ("88 dB (1 W / 1 m)", "6,0 W"), or null when it lists several
        /// ("6 / 3 / 1.5 W", "120 x 90"), where which one applies can't be known, or carries another unit ("24 V").
        /// </summary>
        public static double? ParseSingle(string text, params string[] units)
        {
            string t = (text ?? "").Trim().Replace(',', '.');
            int n = 0;
            while (n < t.Length && (char.IsDigit(t[n]) || t[n] == '.' || (n == 0 && (t[n] == '-' || t[n] == '+')))) n++;
            if (n == 0 || !double.TryParse(t.Substring(0, n), NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                return null;
            string rest = t.Substring(n).Trim().ToLowerInvariant();
            string unit = units.FirstOrDefault(u => rest.StartsWith(u, StringComparison.Ordinal));
            if (unit != null) rest = rest.Substring(unit.Length).Trim();
            // After the number and its unit only a remark in brackets may follow
            return rest.Length == 0 || rest[0] == '(' || rest[0] == '@' ? v : (double?)null;
        }

        static string LastPart(string name) => (name ?? "").Substring((name ?? "").LastIndexOf('_') + 1);

        /// <summary>Lower case, without diacritics, anything but letters and digits as single spaces.</summary>
        internal static string Simplify(string name)
        {
            var sb = new StringBuilder();
            foreach (char ch in (name ?? "").Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
                if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
                else if (sb.Length > 0 && sb[sb.Length - 1] != ' ') sb.Append(' ');
            }
            return sb.ToString().Trim();
        }

        // ------------------------------------------------------------------ using it

        /// <summary>
        /// Settings of a type seen for the first time: the library entry for the family's model, else what the
        /// family itself says. <paramref name="fromLibrary"/> is the entry used, or null.
        /// </summary>
        public static SpeakerProfileMapping StartMapping(string typeKey, SpeakerFamilyData family,
            IEnumerable<SpeakerLibraryEntry> library, out SpeakerLibraryEntry fromLibrary)
        {
            var m = new SpeakerProfileMapping { TypeKey = typeKey };
            fromLibrary = SpeakerLibrary.FindForFamily(library, family);
            if (family == null) return m;

            m.TapPowerW = family.PowerW;
            if (fromLibrary != null) return SpeakerLibrary.Apply(fromLibrary, m);

            m.SensitivityDb = family.SensitivityDb;
            m.UpdateLevel();
            SetCoverage(m, family.CoverageDeg);
            return m;
        }

        /// <summary>
        /// Brings a type's settings up to date after its family was read again. A value follows the family as long as
        /// the user has not changed it (it still equals what the family said before, <paramref name="before"/>).
        /// Returns <paramref name="current"/> itself when nothing changed, else a changed copy.
        /// </summary>
        public static SpeakerProfileMapping Follow(SpeakerProfileMapping current, SpeakerFamilyData before, SpeakerFamilyData now)
        {
            if (current == null || now == null) return current;
            SpeakerProfileMapping m = current.Clone();
            bool changed = false;

            if (now.PowerW != null && now.PowerW != m.TapPowerW && m.TapPowerW == before?.PowerW)
            {
                m.TapPowerW = now.PowerW;
                changed = true;
            }
            // Only where the family's own value was in use: a level typed by hand stays
            if (now.SensitivityDb != null && before?.SensitivityDb != null
                && m.SensitivityDb == before.SensitivityDb && now.SensitivityDb != m.SensitivityDb)
            {
                m.SensitivityDb = now.SensitivityDb;
                changed = true;
            }
            if (now.CoverageDeg != null && before?.CoverageDeg is double old && now.CoverageDeg != old
                && Math.Abs(m.ConeHalfAngleDeg - HalfAngle(old)) < 1e-6)
            {
                SetCoverage(m, now.CoverageDeg);
                changed = true;
            }
            if (!changed) return current;
            m.UpdateLevel();
            return m;
        }

        static void SetCoverage(SpeakerProfileMapping m, double? fullDeg)
        {
            if (!(fullDeg is double c)) return;
            m.ConeHalfAngleDeg = HalfAngle(c);
            // An omni profile would ignore the angle
            if (m.ProfileSource == ProfileSourceType.SimpleOmni && c < 360) m.ProfileSource = ProfileSourceType.SimpleConical;
        }

        // The cone model needs less than a half space
        static double HalfAngle(double fullDeg) => Math.Min(fullDeg / 2, 89);
    }
}
