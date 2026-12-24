using System;
using System.Collections.Generic;
using System.Linq;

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

        /// <summary>The acoustic data; its type key is empty and its tilt 0 (both belong to a project).</summary>
        public SpeakerProfileMapping Data { get; set; } = new SpeakerProfileMapping();

        public override string ToString() => Name;
    }

    /// <summary>Finding, using and storing library entries (the file itself: <c>IO/SpeakerLibraryStore</c>).</summary>
    public static class SpeakerLibrary
    {
        /// <summary>The entry for the product the family names, or null (none, or several that differ).</summary>
        public static SpeakerLibraryEntry FindForFamily(IEnumerable<SpeakerLibraryEntry> library, SpeakerFamilyData family)
        {
            string model = Key(family?.Model);
            if (model.Length == 0) return null;
            var hits = (library ?? Enumerable.Empty<SpeakerLibraryEntry>()).Where(e => Key(e.Model) == model).ToList();
            // The same code from two makers: the family's maker decides
            string maker = Key(family.Manufacturer);
            if (maker.Length > 0)
                hits = hits.Where(e => Key(e.Manufacturer).Length == 0 || Key(e.Manufacturer) == maker).ToList();
            return hits.Count == 1 ? hits[0] : null;
        }

        /// <summary>
        /// A copy of <paramref name="current"/> with the product's data. What belongs to the installation stays:
        /// the tilt, and the tap power when one is set.
        /// </summary>
        public static SpeakerProfileMapping Apply(SpeakerLibraryEntry entry, SpeakerProfileMapping current)
        {
            SpeakerProfileMapping m = (entry.Data ?? new SpeakerProfileMapping()).Clone();
            m.TypeKey = current?.TypeKey ?? "";
            m.TiltDownDeg = current?.TiltDownDeg ?? 0;
            m.TapPowerW = current?.TapPowerW ?? m.TapPowerW;
            m.UpdateLevel();
            return m;
        }

        /// <summary>A new entry holding a type's data, named after its product, else after the family type.</summary>
        public static SpeakerLibraryEntry FromType(SpeakerTypeGroup type)
        {
            SpeakerProfileMapping data = (type.Mapping ?? new SpeakerProfileMapping()).Clone();
            data.TypeKey = "";
            data.TiltDownDeg = 0;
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
            return new SpeakerLibraryEntry
            {
                Name = product.Length > 0 ? product : $"{type.FamilyName} : {type.TypeName}",
                Manufacturer = f?.Manufacturer ?? "",
                Model = f?.Model ?? "",
                Data = data
            };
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
