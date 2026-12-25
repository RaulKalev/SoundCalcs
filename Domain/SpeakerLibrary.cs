using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;

namespace SoundCalcs.Domain
{
    /// <summary>A speaker product with its acoustic data, reusable in every project.</summary>
    public class SpeakerLibraryEntry
    {
        /// <summary>What the list shows; unique in the library (compared without case).</summary>
        public string Name { get; set; } = "";
        public string Manufacturer { get; set; } = "";

        /// <summary>Product code. Speaker types whose family names the same model get this data by themselves.</summary>
        public string Model { get; set; } = "";

        /// <summary>
        /// Other codes the maker sells the same speaker under, for its colours and the like; null when there are none. A family
        /// may name any of them.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string[] Codes { get; set; }

        /// <summary>The acoustic data; its type key is empty and its tilt 0 (both belong to a project).</summary>
        public SpeakerProfileMapping Data { get; set; } = new SpeakerProfileMapping();

        /// <summary>What the maker's data sheet says and where it is from; null for one saved from a type (see <see cref="SheetOrData"/>).</summary>
        public SpeakerSheet Sheet { get; set; }

        /// <summary>One of the products that come with SoundCalcs (<see cref="SpeakerCatalogue"/>): never stored or changed.</summary>
        [JsonIgnore] public bool IsBuiltIn { get; internal set; }

        /// <summary>The sheet, or what the data say when there is none.</summary>
        [JsonIgnore] public SpeakerSheet SheetOrData => Sheet ?? SpeakerSheet.FromData(Data ?? new SpeakerProfileMapping());

        /// <summary>A copy of this entry with <paramref name="sheet"/>, and the data that follow from it.</summary>
        public SpeakerLibraryEntry With(SpeakerSheet sheet)
        {
            SpeakerSheet old = SheetOrData;
            SpeakerProfileMapping data = (Data ?? new SpeakerProfileMapping()).Clone();
            // Values that came from the old sheet and are not in the new one
            if (old.HasOctaveLevels && !sheet.HasOctaveLevels) data.SpectrumShapeByBand = null;
            if (!sheet.HasOctaveLevels && sheet.LevelDb == null) data.SensitivityDb = null;
            if (!sheet.HasCoverage)
            {
                bool wasColumn = data.IsColumn;
                data.CoverageAngleByBandDeg = data.VerticalAngleByBandDeg = null;
                data.FitOffAxisToAngles(wasColumn);
            }
            sheet.FillData(data);
            return new SpeakerLibraryEntry { Name = Name, Manufacturer = Manufacturer, Model = Model, Codes = Codes, Data = data, Sheet = sheet };
        }

        /// <summary>
        /// A speaker stored before the calculation knew vertical angles has the mean of the sheet's two planes as its data: it
        /// gets both. Data that were changed since stay.
        /// </summary>
        public void TakeBothPlanes()
        {
            if (Sheet == null || Data?.CoverageAngleByBandDeg == null || Data.VerticalAngleByBandDeg != null) return;
            var now = new SpeakerProfileMapping();
            Sheet.FillData(now);
            if (!now.HasTwoPlanes || !now.MeanCoverageDeg().SequenceEqual(Data.CoverageAngleByBandDeg)) return;
            Data.CoverageAngleByBandDeg = now.CoverageAngleByBandDeg;
            Data.VerticalAngleByBandDeg = now.VerticalAngleByBandDeg;
            Data.FitOffAxisToAngles(false);
        }

        public override string ToString() => Name;
    }

    /// <summary>Finding, using and storing library entries (the file itself: <c>IO/SpeakerLibraryStore</c>).</summary>
    public static class SpeakerLibrary
    {
        /// <summary>Stands for the family in the type name of a speaker suggested straight from the library.</summary>
        public const string FamilyName = "Speaker library";

        /// <summary>The user's own speakers and, after them, the products that come with SoundCalcs whose names are not among them.</summary>
        public static List<SpeakerLibraryEntry> WithCatalogue(IEnumerable<SpeakerLibraryEntry> own)
        {
            var all = (own ?? Enumerable.Empty<SpeakerLibraryEntry>()).ToList();
            var names = new HashSet<string>(all.Select(e => e.Name), StringComparer.OrdinalIgnoreCase);
            all.AddRange(SpeakerCatalogue.All.Where(e => !names.Contains(e.Name)));
            return all;
        }

        /// <summary>
        /// The entry for the product the family names, or null (none, or several that differ). The user's own speakers are
        /// looked at first.
        /// </summary>
        public static SpeakerLibraryEntry FindForFamily(IEnumerable<SpeakerLibraryEntry> library, SpeakerFamilyData family)
        {
            string model = Key(family?.Model);
            if (model.Length == 0) return null;
            var hits = (library ?? Enumerable.Empty<SpeakerLibraryEntry>()).Where(e => HasCode(e, model)).ToList();
            // The same code from two makers: the family's maker decides
            string maker = Key(family.Manufacturer);
            if (maker.Length > 0)
                hits = hits.Where(e => Key(e.Manufacturer).Length == 0 || Key(e.Manufacturer) == maker).ToList();
            if (hits.Any(e => !e.IsBuiltIn)) hits = hits.Where(e => !e.IsBuiltIn).ToList();
            // Codes that differ only by a sign ("ARQIS208i" and "ARQIS208i+"): the one written the same way
            if (hits.Count > 1)
                hits = hits.Where(e => string.Equals(e.Model?.Trim(), family.Model.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            return hits.Count == 1 ? hits[0] : null;
        }

        /// <summary>Whether <paramref name="key"/> (see <see cref="Key"/>) is the entry's product code or one of its others.</summary>
        static bool HasCode(SpeakerLibraryEntry e, string key) => Key(e.Model) == key || e.Codes != null && e.Codes.Any(c => Key(c) == key);

        /// <summary>
        /// A copy of <paramref name="current"/> with the product's data. What belongs to the installation stays: the
        /// tilt, the tap power when one is set, and for a product that hangs on a ceiling or a wall, which of the two.
        /// <paramref name="mounting"/> chooses that instead.
        /// </summary>
        public static SpeakerProfileMapping Apply(SpeakerLibraryEntry entry, SpeakerProfileMapping current,
            SpeakerMounting mounting = SpeakerMounting.Unknown)
        {
            SpeakerProfileMapping m = (entry.Data ?? new SpeakerProfileMapping()).Clone();
            m.TypeKey = current?.TypeKey ?? "";
            m.TiltDownDeg = current?.TiltDownDeg ?? 0;
            m.TapPowerW = current?.TapPowerW ?? m.TapPowerW;
            m.UpdateLevel();
            if (mounting == SpeakerMounting.Wall) m.ProfileSource = ProfileSourceType.WallMounted;
            else if (mounting == SpeakerMounting.Ceiling) m.ProfileSource = ProfileSourceType.SimpleConical;
            else if (entry.Sheet?.Mounting == SpeakerMounting.CeilingOrWall
                && (current?.ProfileSource == ProfileSourceType.SimpleConical || current?.ProfileSource == ProfileSourceType.WallMounted))
                m.ProfileSource = current.ProfileSource;
            m.Product = entry.Name;
            m.ProductSource = entry.Sheet?.Source ?? "";
            m.ProductData = DataKey(m);
            return m;
        }

        /// <summary>Whether the type still has the data of the product it was given, as the library had it then.</summary>
        public static bool HasProductData(SpeakerProfileMapping m) => !string.IsNullOrEmpty(m?.Product) && m.ProductData == DataKey(m);

        /// <summary>The product's own data in one line: everything but the tap power, the mounting and the tilt.</summary>
        static string DataKey(SpeakerProfileMapping m)
        {
            string N(double? v) => v?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";
            string B(double[] v) => v == null || v.All(x => x == 0) ? "" : string.Join(" ", v.Select(x => N(x)));
            return string.Join("|", N(m.SensitivityDb), m.SensitivityDb == null ? N(m.OnAxisSplDb) : "", B(m.SpectrumShapeByBand),
                B(m.CoverageAngleByBandDeg), m.CoverageAngleByBandDeg == null ? N(m.ConeHalfAngleDeg) : "", N(m.OffAxisAttenuationDb), m.DirectivityFilePath ?? "")
                // Only when there is one: types stored before vertical angles existed keep their product
                + (m.HasTwoPlanes ? "|" + B(m.VerticalAngleByBandDeg) : "");
        }

        /// <summary>
        /// A new entry holding a type's data, named after its product, else after the family type. The data sheet of the
        /// product in <paramref name="library"/> goes along; where the type's values differ from it, they replace the sheet's.
        /// </summary>
        public static SpeakerLibraryEntry FromType(SpeakerTypeGroup type, IEnumerable<SpeakerLibraryEntry> library = null)
        {
            SpeakerProfileMapping data = (type.Mapping ?? new SpeakerProfileMapping()).Clone();
            string usedProduct = data.Product;
            data.TypeKey = "";
            data.TiltDownDeg = 0;
            data.Product = data.ProductSource = data.ProductData = null;
            if (data.ProfileSource == ProfileSourceType.GllFile)
            {
                // The withdrawn GLL profile, as the cone it really calculates
                data.ProfileSource = ProfileSourceType.SimpleConical;
                data.ConeHalfAngleDeg = 70;
                data.OffAxisAttenuationDb = -10;
                data.GllFilePath = "";
            }
            SpeakerFamilyData f = type.FamilyData;
            string product = f?.Model != null ? f.ProductName : "";
            var entry = new SpeakerLibraryEntry
            {
                Name = product.Length > 0 ? product : $"{type.FamilyName} : {type.TypeName}",
                Manufacturer = f?.Manufacturer ?? "",
                Model = f?.Model ?? "",
                Data = data
            };
            var all = (library ?? Enumerable.Empty<SpeakerLibraryEntry>()).ToList();
            SpeakerLibraryEntry known = all.FirstOrDefault(e => string.Equals(e.Name, usedProduct, StringComparison.OrdinalIgnoreCase));
            // Another product's sheet says nothing about this one
            if (product.Length > 0 && known != null && !HasCode(known, Key(entry.Model))) known = null;
            known = known ?? FindForFamily(all, f);
            if (known == null) return entry;
            if (product.Length == 0) { entry.Name = known.Name; entry.Manufacturer = known.Manufacturer; entry.Model = known.Model; }
            if (known.Sheet == null) return entry;
            entry.Sheet = known.Sheet.Clone();
            if (DataKey(data) == DataKey(known.Data)) return entry;
            SpeakerSheet own = SpeakerSheet.FromData(data);
            entry.Sheet.OctaveSplDb = own.OctaveSplDb;
            entry.Sheet.Sensitivity1kDb = own.Sensitivity1kDb;
            entry.Sheet.BroadbandDb = null;
            entry.Sheet.HorizontalDeg = own.HorizontalDeg;
            entry.Sheet.VerticalDeg = own.VerticalDeg;
            entry.Sheet.Note = "";
            entry.Sheet.Source = OwnSource(entry.Sheet.Source);
            return entry;
        }

        const string OwnValues = "Own values; before them ";

        /// <summary>The source of values the user changed: what they were before stays named.</summary>
        public static string OwnSource(string source) =>
            source.Length == 0 || source.StartsWith(OwnValues, StringComparison.Ordinal) ? source : OwnValues + source;

        /// <summary>
        /// <paramref name="own"/> with the speakers of a colleague's library that are not in it yet. One with a name that is
        /// there already is left out, so that nobody's own values change.
        /// </summary>
        public static List<SpeakerLibraryEntry> Import(IEnumerable<SpeakerLibraryEntry> own, IEnumerable<SpeakerLibraryEntry> from, out int added)
        {
            var all = own.ToList();
            var names = new HashSet<string>(all.Select(e => e.Name), StringComparer.OrdinalIgnoreCase);
            var news = from.Where(e => names.Add(e.Name)).ToList();
            added = news.Count;
            return all.Concat(news).OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>The library with <paramref name="entry"/> in it (replacing the one of the same name), ordered by name.</summary>
        public static List<SpeakerLibraryEntry> With(IEnumerable<SpeakerLibraryEntry> library, SpeakerLibraryEntry entry) =>
            Without(library, entry.Name).Concat(new[] { entry })
                .OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        public static List<SpeakerLibraryEntry> Without(IEnumerable<SpeakerLibraryEntry> library, string name) =>
            (library ?? Enumerable.Empty<SpeakerLibraryEntry>())
                .Where(e => !string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();

        static string Key(string s) =>
            new string((s ?? "").Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
    }
}
