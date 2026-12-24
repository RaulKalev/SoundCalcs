using System.Collections.Generic;
using System.Linq;

namespace SoundCalcs.Domain
{
    /// <summary>
    /// Speakers that come with SoundCalcs: values copied from the makers' public data sheets, nothing added. Each names its
    /// sheet, version and address. A value the sheet does not give is null.
    /// </summary>
    /// <remarks>
    /// Rules for a new product: only from the maker's own data sheet, with octave levels and opening angles per octave;
    /// give the version, the date and the address that was read; leave out what the sheet leaves out. A value that is not
    /// printed as it stands here, or is from another version, is explained in the entry's note. The tests check every product, the
    /// A-weighted totals the sheets print included. Left out for want of octave data: LA1-UW24, LA1-UW36, LA2-UM60-D.
    /// </remarks>
    public static class SpeakerCatalogue
    {
        const string Bosch = "https://cdn.commerce.boschsecurity.com/public/documents/";
        const string Wagner = "https://www.wagneronline.com.au/attachments/Bosch/";     // a dealer's copies of the Bosch sheets
        const string Norbain = "https://norbain.com/mwdownloads/download/link/id/";

        static readonly double[] Six = { 6, 3, 1.5, 0.75 };

        /// <summary>All products, by name. The entries are shared: copy one before changing it.</summary>
        public static IReadOnlyList<SpeakerLibraryEntry> All { get; } = Products().OrderBy(e => e.Name, System.StringComparer.Ordinal).ToList();

        static IEnumerable<SpeakerLibraryEntry> Products()
        {
            // ---- Cabinets
            yield return Of("LBC3018/01", "Metal cabinet loudspeaker, square, 6 W", SpeakerMounting.CeilingOrWall, 9, Six, 150, 20000, 94,
                L(null, 84, 93, 94, 97, 97, 93), L(null, 180, 180, 120, 85, 55, 40), L(null, 180, 180, 80, 110, 60, 35),
                "V9, 3 July 2015", Bosch + "LBC_3018_01_Data_sheet_deDE_18014400410752267.pdf");
            yield return Of("LB1-UM06E-1", "Metal cabinet loudspeaker, circular, 6 W", SpeakerMounting.CeilingOrWall, 9, Six, 160, 20000, 86,
                L(73.3, 90.4, 89.0, 86.0, 92.4, 96.6, 89.9), L(180, 180, 180, 180, 80, 56, 40), null,
                "V8, 3 July 2015", Bosch + "LB1_UM06E_1_Data_sheet_deDE_1900219147.pdf");

            // ---- Ceiling loudspeakers
            yield return Of("LBC3086/41", "Ceiling loudspeaker, metal grille, 6 W", SpeakerMounting.Ceiling, 9, Six, 90, 20000, 90,
                L(92, 90, 85, 90, 96, 98, 92), L(160, 160, 180, 160, 90, 50, 40), null,
                "V7, 3 July 2015", Bosch + "LBC_3086_41_Data_sheet_deDE_1921590411.pdf");
            yield return Of("LBC3090/01", "Ceiling loudspeaker, ABS with clamps, 6 W", SpeakerMounting.Ceiling, 9, new[] { 6, 3, 1.5 }, 70, 18000, 91,
                L(94, 91, 89, 91, 93, 95, 89), L(150, 140, 180, 160, 140, 55, 45), null,
                "V12, 24 February 2025", Bosch + "LBC3090_01_Data_sheet_enUS_18014400431580683.pdf");
            yield return Lc1("LC1-WC06E8", 9, Six, 85, 88, L(85.3, 88.3, 87.5, 88.4, 93.4, 93.8, 88.0), L(180, 180, 180, 180, 180, 75, 96));
            yield return Lc1("LC1-WM06E8", 9, Six, 85, 88, L(83.4, 86.1, 85.1, 87.8, 91.2, 89.7, 89.3), L(180, 180, 180, 180, 120, 128, 75));
            yield return Lc1("LC1-UM06E8", 9, Six, 70, 89, L(93.4, 88.4, 86.3, 88.5, 91.4, 93.9, 92.6), L(180, 180, 180, 180, 108, 62, 38));
            yield return Lc1("LC1-UM12E8", 18, new[] { 12, 6, 3, 1.5 }, 55, 89, L(89.4, 87.3, 86.5, 88.6, 90.0, 94.0, 93.7), L(180, 180, 180, 180, 108, 64, 62));
            yield return Lc1("LC1-UM24E8", 36, new double[] { 24, 12, 6, 3 }, 55, 89, L(89.9, 88.3, 89.0, 88.6, 91.5, 95.6, 93.8), L(180, 180, 180, 180, 106, 58, 57));
            yield return Of("LC3-UC06", "Ceiling loudspeaker, 6 W", SpeakerMounting.Ceiling, 9, new[] { 6, 3, 1.5 }, 90, 20000, 86,
                L(90.7, 89.7, 86.3, 85.9, 91.4, 94.5, 93.4), L(180, 180, 180, 180, 180, 85, 56), null,
                "V15, 27 June 2017", Norbain + "32012");
            yield return Of("LC3-UM06-IN", "Ceiling loudspeaker, metal, 6 W", SpeakerMounting.Ceiling, null, new double[] { 6 }, 75, 18000, 85,
                L(88.2, 88.2, 85.0, 85.3, 88.5, 91.5, 90.0), L(180, 180, 180, 180, 180, 67, 56), null,
                "V1, 12 June 2024", Bosch + "LC3_UM06_IN_Data_sheet_all_123057081355.pdf");
            yield return Of("LC5-WC06E4", "Ceiling loudspeaker, 6 W", SpeakerMounting.Ceiling, 9, Six, 85, 20000, 82,
                L(77.3, 80.8, 83.6, 82.1, 84.8, 87.3, 84.4), L(180, 180, 180, 180, 180, 180, 72), null,
                "V6, 23 March 2017", Norbain + "32135");

            // ---- Sound projectors
            yield return Of("LP1-UC10E-1", "Unidirectional sound projector, 10 W", SpeakerMounting.Wall, 15, new[] { 10, 5, 2.5, 1.25 }, 75, 20000, 86,
                L(84.0, 84.3, 84.4, 86.0, 89.4, 91.1, 94.3), L(360, 360, 360, 224, 124, 63, 35), null,
                "V7, 3 July 2015", Bosch + "LP1_UC10E_1_Data_sheet_deDE_9007201183921163.pdf");
            yield return Of("LBC3432/03", "Unidirectional sound projector, 20 W", SpeakerMounting.Wall, 30, new[] { 20, 10, 5, 2.5 }, 170, 20000, 94,
                L(81.1, 88.6, 88.3, 93.8, 96, 100.4, 94.5), L(360, 360, 360, 224, 110, 56, 70), null,
                "V7, 1 July 2015", Wagner + "LBC3432-03.pdf");

            // ---- Columns and line arrays. "> 180" is written 180: all round for the calculation
            const string columns = Bosch + "LA1_UMx0E_1_Data_sheet_deDE_18014400421684619.pdf";
            yield return Of("LA1-UM20E-1", "Metal column loudspeaker, 20 W", SpeakerMounting.Wall, 30, new[] { 20, 10, 5, 2.5 }, 240, 16000, 92,
                L(75.9, 82.9, 88.7, 91.5, 93.9, 94.5, 89.6), L(360, 360, 360, 210, 148, 94, 95), L(180, 180, 160, 80, 43, 22, 10),
                "V8, 3 July 2015", columns);
            yield return Of("LA1-UM40E-1", "Metal column loudspeaker, 40 W", SpeakerMounting.Wall, 60, new double[] { 40, 20, 10, 5 }, 250, 16000, 95,
                L(78.5, 86.7, 92.2, 95.2, 97.4, 97.8, 90.7), L(360, 360, 360, 210, 146, 92, 97), L(180, 180, 82, 40, 22, 12, 6),
                "V8, 3 July 2015", columns);
            yield return Of("LBC3200/00", "Line array loudspeaker, indoor, 30 W", SpeakerMounting.Wall, 45, new[] { 30, 15, 7.5 }, 190, 18000, 91,
                L(null, 87, 89, 91, 93, 93, 89), L(null, 360, 360, 220, 190, 130, 100), L(null, 360, 120, 70, 32, 18, 10),
                "V7, 3 July 2015", Bosch + "LBC_3200_00_Data_sheet_deDE_9007201167764235.pdf");
            yield return Of("LBC3201/00", "Line array loudspeaker, indoor, 60 W", SpeakerMounting.Wall, 90, new double[] { 60, 30, 15 }, 190, 18000, 91,
                OneWattInAll(71.5, 79.3, 81.3, 81.7, 82.5, 80.7, 73.6), L(null, 360, 360, 210, 192, 132, 100), L(null, 107, 67, 50, 33, 22, 12),
                "V16, 17 December 2024", Bosch + "LBC_3201_00_Data_sheet_enUS_9007201168096395.pdf",
                OneWattNote + "The angles at 250 Hz and 8 kHz are from sheet V9, 7 June 2018.");
            yield return Of("LBC3210/00", "Line array loudspeaker, outdoor, 60 W", SpeakerMounting.Wall, 90, new double[] { 60, 30, 15 }, 190, 20000, 97,
                OneWattInAll(75.6, 83.8, 87.8, 88.0, 84.0, 84.1, 78.4), L(null, 360, 360, 170, 160, 90, 60), L(null, 100, 60, 55, 34, 18, 10),
                "V17, 17 December 2024", Bosch + "LBC_3210_00_Data_sheet_enUS_9007201168372747.pdf",
                OneWattNote + "The angles at 250 Hz and 8 kHz are from sheet V10, 7 June 2018.");
            foreach (string colour in new[] { "D1", "L1" })      // black, white
                yield return Of("LB1-UW12-" + colour, "Cabinet loudspeaker, two drivers, 12 W", SpeakerMounting.Wall, 18, new[] { 12, 6, 3, 1.5 }, 185, 17000, 93,
                    L(78.9, 93.0, 92.0, 93.1, 92.8, 93.3, 89.8), L(360, 360, 360, 190, 106, 82, 40), L(180, 180, 136, 60, 34, 18, 27),
                    "V1, 1 July 2015", Bosch + "LB1_UW12_x1_Data_sheet_enUS_9007214460076171.pdf");

            // ---- Horns
            yield return Of("LH1-10M10E", "Horn loudspeaker, rectangular, 10 W", SpeakerMounting.Wall, null, new[] { 10, 5, 2.5, 1.25 }, 280, 5800, 102,
                L(55.1, 93.1, 93.9, 102.0, 100.1, 97.2, 87.4), L(null, 360, 360, 120, 72, 35, 22), L(null, 360, 360, 125, 76, 36, 24),
                "V14, 8 June 2018", Bosch + "LH1_10M10E_Data_sheet_enUS_9007201187507979.pdf");
            yield return Horn("LBC3481/12", "circular, 10 W", 15, new[] { 10, 5, 2.5 }, 500, 7000, 103,
                L(null, null, 94, 103, 105, 98, 86), L(null, null, 180, 160, 95, 50, 30), null);
            yield return Horn("LBC3491/12", "rectangular, 10 W", 15, new[] { 10, 5, 2.5 }, 480, 5500, 108,
                L(null, null, 99, 108, 111, 106, 97), L(null, null, 180, 90, 55, 40, 30), L(null, null, 180, 130, 80, 45, 15));
            yield return Horn("LBC3492/12", "circular, 20 W", 30, new double[] { 20, 10, 5 }, 380, 5500, 110,
                L(null, 93, 105, 110, 112, 104, 90), L(null, 180, 145, 80, 45, 35, 30), null);
            yield return Horn("LBC3493/12", "circular, 30 W", 45, new[] { 30, 15, 7.5 }, 380, 5000, 111,
                L(null, 92, 105, 111, 112, 104, 90), L(null, 180, 120, 70, 45, 40, 30), null);
        }

        static SpeakerLibraryEntry Lc1(string model, double max, double[] taps, double low, double at1k, double?[] octaves, double?[] angles) =>
            Of(model, $"Ceiling loudspeaker, {taps[0]:0} W", SpeakerMounting.Ceiling, max, taps, low, 20000, at1k, octaves, angles, null,
                "V13, 1 July 2015", Wagner + "LC1.pdf");

        static SpeakerLibraryEntry Horn(string model, string what, double max, double[] taps, double low, double high, double at1k,
            double?[] octaves, double?[] horizontal, double?[] vertical) =>
            Of(model, "Horn loudspeaker, " + what, SpeakerMounting.Wall, max, taps, low, high, at1k, octaves, horizontal, vertical,
                "V6, 1 July 2015", Bosch + "Data_sheet_enUS_1932599307.pdf");

        static double?[] L(params double?[] bands) => bands;

        /// <summary>
        /// Octave levels of the sheets from 2024 on, measured with 1 W of noise over all octaves together: with 1 W in each, as the
        /// other sheets give them, every one of the seven is 10·log 7 louder. That this is what they mean shows in their sum,
        /// which is the sheet's broadband sensitivity (EN 54-24, 1 W, 4 m) taken to 1 m.
        /// </summary>
        static double?[] OneWattInAll(params double[] bands) => bands.Select(l => (double?)System.Math.Round(l + 10 * System.Math.Log10(bands.Length), 1)).ToArray();

        const string OneWattNote = "The sheet gives the octave levels for 1 W over all octaves together. Here they are for 1 W in each octave, 8.5 dB higher. ";

        static SpeakerLibraryEntry Of(string model, string description, SpeakerMounting mounting, double? max, double[] taps,
            double low, double high, double at1k, double?[] octaves, double?[] horizontal, double?[] vertical, string version, string url, string note = "")
        {
            var sheet = new SpeakerSheet
            {
                Description = description, Mounting = mounting, RatedPowerW = taps[0], MaxPowerW = max, TapsW = taps.Length > 1 ? taps : null,
                LowHz = low, HighHz = high, Sensitivity1kDb = at1k, OctaveSplDb = octaves, HorizontalDeg = horizontal, VerticalDeg = vertical,
                Source = "Bosch data sheet " + version, SourceUrl = url, Note = note
            };
            SpeakerLibraryEntry e = new SpeakerLibraryEntry { Name = "Bosch " + model, Manufacturer = "Bosch", Model = model }.With(sheet);
            e.IsBuiltIn = true;
            return e;
        }
    }
}
