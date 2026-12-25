using System.Collections.Generic;
using System.Linq;

namespace SoundCalcs.Domain
{
    /// <summary>
    /// Speakers that come with SoundCalcs: values copied from the makers' public data sheets, nothing added. Each names its
    /// sheet, version and address. A value the sheet does not give is null.
    /// </summary>
    /// <remarks>
    /// Rules for a new product: only from the maker's own data sheet; give the version, the date and the address that was
    /// read; leave out what the sheet leaves out. A value that is not printed as it stands here, or is from another version, is
    /// explained in the entry's note. The tests check every product, the A-weighted totals the sheets print included.
    /// Bosch is in this file. The other makers have one each (<c>SpeakerCatalogue.Toa.cs</c> and so on), which says at its top
    /// what is left out. Their sheets give one level and at most one angle per plane, seldom octaves: nothing was read off
    /// the curves they print. Subwoofers are left out everywhere: alone they carry no speech.
    /// Bosch's loudspeakers are Keenfinity's now, and its site keeps the sheets under the same file names. The list is its
    /// category "Loudspeakers" as of 25 December 2026, without what is no loudspeaker (volume controls, fire domes, amplifiers)
    /// and what one source with fixed angles can't stand for: the steered arrays LAS-BEAM-L and -S and the subwoofer
    /// LB20-SW400. Left out for want of octave data in older sheets: LA1-UW24, LA1-UW36, LA2-UM60-D.
    /// </remarks>
    public static partial class SpeakerCatalogue
    {
        const string Sheets = "https://resources.keenfinity.tech/public/documents/";

        static readonly double[] Six = { 6, 3, 1.5, 0.75 }, SixThree = { 6, 3, 1.5 }, Ten = { 10, 5, 2.5 }, Twelve = { 12, 6, 3, 1.5 },
            Fifteen = { 15, 7.5, 3.75, 1.9 }, Twenty = { 20, 10, 5, 2.5 }, Thirty = { 30, 15, 7.5 }, ThirtyFive = { 35, 17.5, 8.75 };

        const SpeakerKind Recessed = SpeakerKind.Recessed, Surface = SpeakerKind.SurfaceMounted, Pendant = SpeakerKind.Pendant,
            Projector = SpeakerKind.SoundProjector, Column = SpeakerKind.Column, HornKind = SpeakerKind.Horn, Point = SpeakerKind.PointSource,
            Garden = SpeakerKind.Garden;

        /// <summary>All products, by name. The entries are shared: copy one before changing it.</summary>
        public static IReadOnlyList<SpeakerLibraryEntry> All { get; } = Products().OrderBy(e => e.Name, System.StringComparer.Ordinal).ToList();

        static IEnumerable<SpeakerLibraryEntry> Products() =>
            CeilingSpeakers().Concat(Cabinets()).Concat(Pendants()).Concat(Projectors()).Concat(Columns()).Concat(Horns())
                .Concat(ToaSpeakers()).Concat(AmcSpeakers()).Concat(BiampSpeakers()).Concat(AxisSpeakers()).Concat(CrestronSpeakers()).Concat(EclerSpeakers());

        // ------------------------------------------------------------------ recessed in a ceiling or a wall

        static IEnumerable<SpeakerLibraryEntry> CeilingSpeakers()
        {
            yield return Of("LBC3086/41", "Ceiling loudspeaker, metal grille, 6 W", Recessed, "IP32 with fire dome LBC3081/02", 9, Six, 90, 20000, 90,
                L(92, 90, 85, 90, 96, 98, 92), L(160, 160, 180, 160, 90, 50, 40), null,
                "V9, 15 March 2017", "LBC_3086_41_Data_sheet_enUS_1921590411.pdf");
            yield return Of("LBC3087/41", "Ceiling loudspeaker, metal grille, screws, 6 W", Recessed, "IP32 with fire dome LBC3080/01", 9, Six, 80, 18000, 89,
                L(94, 91, 86, 89, 94, 94, 86), L(170, 150, 180, 160, 100, 65, 55), null,
                "V11, 15 March 2017", "https://avpro.pt/shop/lbc3087-41-bosch-lbc3087-41-coluna-de-tecto-6w-montagem-com-parafusos-9398/document/428",
                "The maker's own link to this sheet is broken: the address is a dealer's copy of it.");
            yield return Of("LBC3090/01", "Ceiling loudspeaker, ABS with clamps, 6 W", Recessed, "", 9, SixThree, 70, 18000, 91,
                L(94, 91, 89, 91, 93, 95, 89), L(150, 140, 180, 160, 140, 55, 45), null,
                "V12, 24 February 2025", "LBC3090_01_Data_sheet_enUS_18014400431580683.pdf");
            yield return Of("LBC3090/31", "Ceiling loudspeaker, metal with clamps, 6 W", Recessed, "", 9, SixThree, 70, 18000, 91,
                L(94, 91, 88, 91, 93, 96, 92), L(150, 140, 180, 160, 140, 55, 45), null,
                "V9, 20 April 2018", "LBC3090_31_Data_sheet_enUS_18014400431825931.pdf");
            yield return Of("LBC3099/41", "Ceiling loudspeaker, 24 W", Recessed, "", 36, new double[] { 24, 12, 6 }, 60, 18000, 92,
                L(94, 92, 90, 92, 94, 93, 86), L(180, 180, 180, 160, 90, 60, 40), null,
                "V5, 1 July 2015", "Data_sheet_enUS_1922584587.pdf");
            foreach (string model in new[] { "LHM0606/00", "LHM0606/10" })       // with screws, with clamps
                yield return Of(model, "Ceiling loudspeaker, " + (model.EndsWith("00") ? "screws" : "clamps") + ", 6 W", Recessed, "", 9, SixThree, 80, 18000, 86,
                    L(91.3, 85.3, 85.3, 85.7, 90.5, 98.2, 91.1), L(180, 180, 180, 180, 122, 51, 42), null,
                    "V5, 1 July 2015", "LHM_0606_xx_Ceiling__Data_sheet_enUS_1921345675.pdf");
            yield return Of("LHM0606/00-US", "Ceiling loudspeaker, 70 V, 6 W", Recessed, "", 9, SixThree, 80, 18000, 86,
                null, L(null, null, null, 175, null, 55, null), null,
                "V2, 3 June 2019", "LHM0606_00_US_Data_sheet_enUS_1945383179.pdf");

            yield return Lc1("LC1-WC06E8", Six, 85, 88, L(85.3, 88.3, 87.5, 88.4, 93.4, 93.8, 88.0), L(180, 180, 180, 180, 180, 75, 96));
            yield return Lc1("LC1-WM06E8", Six, 85, 88, L(83.4, 86.1, 85.1, 87.8, 91.2, 89.7, 89.3), L(180, 180, 180, 180, 120, 128, 75));
            yield return Lc1("LC1-UM06E8", Six, 70, 89, L(93.4, 88.4, 86.3, 88.5, 91.4, 93.9, 92.6), L(180, 180, 180, 180, 108, 62, 38));
            yield return Lc1("LC1-UM12E8", Twelve, 55, 89, L(89.4, 87.3, 86.5, 88.6, 90.0, 94.0, 93.7), L(180, 180, 180, 180, 108, 64, 62));
            yield return Lc1("LC1-UM24E8", new double[] { 24, 12, 6, 3 }, 55, 89, L(89.9, 88.3, 89.0, 88.6, 91.5, 95.6, 93.8), L(180, 180, 180, 180, 106, 58, 57));

            yield return Of("LC3-UC06", "Ceiling loudspeaker, 6 W", Recessed, "", 9, SixThree, 90, 20000, 86,
                L(90.7, 89.7, 86.3, 85.9, 91.4, 94.5, 93.4), L(180, 180, 180, 180, 180, 85, 56), null,
                "V15, 27 June 2017", "LC3_Data_sheet_enUS_1920773259.pdf");
            yield return Of("LC3-UC06-LZ", "Ceiling loudspeaker, 4 Ω without transformer, 6 W", Recessed, "", 9, new double[] { 6 }, 90, 20000, 86,
                L(90.7, 89.7, 86.3, 85.9, 91.4, 94.5, 93.4), L(180, 180, 180, 180, 180, 85, 56), null,
                "V15, 27 June 2017", "LC3_Data_sheet_enUS_1920773259.pdf",
                "The levels and angles per octave are printed for LC3-UC06, the same speaker with a transformer. At 1 and 4 kHz the sheet gives both the same.");
            yield return Of("LC3-UM06-IN", "Ceiling loudspeaker, metal, 6 W", Recessed, "", null, new double[] { 6 }, 75, 18000, 85,
                L(88.2, 88.2, 85.0, 85.3, 88.5, 91.5, 90.0), L(180, 180, 180, 180, 180, 67, 56), null,
                "V1, 12 June 2024", "LC3_UM06_IN_Data_sheet_all_123057081355.pdf");
            yield return Lc4("LC4-UC06E", Six, L(85.9, 83.5, 86.1, 86.6, 89.4, 90.1, 91.1));
            yield return Lc4("LC4-UC12E", Twelve, L(85.9, 83.7, 86.1, 86.8, 89.4, 88.5, 90.5));
            yield return Lc4("LC4-UC24E", new double[] { 24, 12, 6, 3 }, L(86.3, 83.3, 86.0, 86.5, 88.9, 88.3, 89.3));
            yield return Of("LC5-WC06E4", "Ceiling loudspeaker, 6 W", Recessed, "IP44 with back box LC5-CBB", 9, Six, 85, 20000, 82,
                L(77.3, 80.8, 83.6, 82.1, 84.8, 87.3, 84.4), L(180, 180, 180, 180, 180, 180, 72), null,
                "V7, 3 July 2015", "LC5_WC06E4_Data_sheet_deDE_9007213083477771.pdf",
                "The octave table of the newer sheet V13 does not agree with its own third octaves, so the values of this one are kept.");
            yield return Of("LCM-12MWE", "Ceiling loudspeaker with fire dome, 12 W", Recessed, "IP21C", null, new double[] { 12, 6 }, 175, 20000, 88.6,
                null, L(null, null, 180, 173, 124, 46, null), null,
                "V2, 13 October 2026", "LCM_12MWE_Data_sheet_all_184326366347.pdf", "", 93.9);
            foreach (string model in new[] { "LBC3011/41", "LBC3011/51" })
                yield return Of(model, "Panel loudspeaker, flush in a wall or ceiling, 6 W", Recessed, "", 9, Six, 65, 18000, 90,
                    L(89, 87.3, 88.2, 90, 93, 93.6, 92), L(180, 180, 180, 180, 174, 92, 62), L(180, 180, 180, 180, 130, 82, 64),
                    "V6, 1 July 2015", "Data_sheet_enUS_1901186443.pdf", "", null, SpeakerMounting.CeilingOrWall);
        }

        static SpeakerLibraryEntry Lc1(string model, double[] taps, double low, double at1k, double?[] octaves, double?[] angles) =>
            Of(model, $"Ceiling loudspeaker, {taps[0]:0} W", Recessed, model == "LC1-WC06E8" ? "IP33 with back box LC1-CBB" : "IP21C with a fire dome or back box",
                null, taps, low, 20000, at1k, octaves, angles, null, "V50, 31 January 2024", "LC_1_Modular_Ceeilin_Data_sheet_enUS_1924358923.pdf");

        static SpeakerLibraryEntry Lc4(string model, double[] taps, double?[] octaves) =>
            Of(model, $"Ceiling loudspeaker, wide angle, {taps[0]:0} W", Recessed, "IP21 with back box LC4-CBB or fire dome LC4-MFD", null, taps, 65, 20000, 87,
                octaves, L(180, 180, 180, 180, 180, 180, 128), null, "V18, 19 June 2018", "LC4_UCxxE_Data_sheet_enUS_7189921803.pdf",
                "With the back box or the fire dome the sheet gives narrower angles, 160° at 2 kHz and 80° at 4 kHz: they are not used here.");

        // ------------------------------------------------------------------ cabinets on a wall or ceiling

        static IEnumerable<SpeakerLibraryEntry> Cabinets()
        {
            yield return Of("LBC3018/01", "Metal cabinet loudspeaker, square, 6 W", Surface, "IP21C", 9, Six, 200, 20000, 94,
                OneWattInAll(77, 85.2, 87.9, 88.2, 86.8, 86.4, 79.5), L(null, 180, 180, 125, 90, 50, 40), L(null, 180, 180, 120, 90, 50, 35),
                "V23, 4 December 2024", "LBC_3018_01_Data_sheet_enUS_18014400410752267.pdf",
                OneWattNote + "The angles at 250 Hz and 8 kHz are from sheet V9, 3 July 2015.");
            yield return Of("LB1-UM06E-1", "Metal cabinet loudspeaker, circular, 6 W", Surface, "IP32", null, Six, 160, 20000, 86,
                L(73.3, 90.4, 89.0, 86.0, 92.4, 96.6, 89.9), L(180, 180, 180, 180, 80, 56, 40), null,
                "V12, 15 June 2018", "LB1_UM06E_1_Data_sheet_enUS_1900219147.pdf");
            foreach (string colour in new[] { "D", "L" })        // black, white
            {
                yield return OnWall("LB1-UM20E-" + colour, "Cabinet loudspeaker, metal, two-way, 20 W", "IP65", 30, Twenty, 90, 20000, 88,
                    L(82.5, 82.5, 85.4, 88.2, 88.0, 85.5, 86.3), L(360, 360, 206, 174, 128, 136, 132), L(360, 360, 360, 127, 141, 141, 117),
                    "V7, 20 February 2017", "LB1_UMx0E_Data_sheet_enUS_18014400418663691.pdf");
                yield return OnWall("LB1-UM50E-" + colour, "Cabinet loudspeaker, metal, two-way, 50 W", "IP65", 75, new[] { 50, 25, 12.5, 6.25 }, 90, 20000, 91,
                    L(85.3, 86.1, 89.0, 90.7, 90.1, 88.5, 89.0), L(360, 360, 209, 186, 126, 126, 119), L(180, 180, 142, 84, 47, 62, 95),
                    "V7, 20 February 2017", "LB1_UMx0E_Data_sheet_enUS_18014400418663691.pdf");
                yield return OnWall("LB1-UW12-" + colour + "1", "Cabinet loudspeaker, two drivers, 12 W", "", 18, Twelve, 185, 17000, 93,
                    L(78.9, 93.0, 92.0, 93.1, 92.8, 93.3, 89.8), L(360, 360, 360, 190, 106, 82, 40), L(180, 180, 136, 60, 34, 18, 27),
                    "V1, 1 July 2015", "LB1_UW12_x1_Data_sheet_enUS_9007214460076171.pdf");
                yield return OnWall("LB2-UC15-" + colour + "1", "Cabinet loudspeaker, two-way, 15 W", "IP65", 22.5, Fifteen, 95, 20000, 87,
                    L(82.0, 82.9, 84.3, 86.9, 88.7, 90.7, 90.4), L(360, 360, 360, 184, 117, 112, 86), L(360, 360, 360, 170, 130, 35, 48),
                    "V14, 25 August 2020", "LB2_UCxx_x1_Data_sheet_enUS_13828738699.pdf");
                yield return OnWall("LB2-UC30-" + colour + "1", "Cabinet loudspeaker, two-way, 30 W", "IP65", 45, new[] { 30, 15, 7.5, 3.75 }, 100, 19000, 90,
                    L(84.0, 84.4, 85.6, 90.2, 90.1, 93.0, 88.6), L(360, 360, 360, 166, 98, 83, 94), L(360, 360, 360, 140, 104, 76, 54),
                    "V1, 25 August 2020", "LB2_UC30_Data_sheet_enUS_80218564235.pdf");
                yield return Of("LB10-UC06-F" + colour, "Cabinet loudspeaker, flat front, 6 W", Surface, "", null, Six, 145, 18000, 91,
                    null, L(null, null, null, 168, null, 89, null), null,
                    "V1, 20 January 2020", "LB10_UC06_Fx_Data_sheet_enUS_75839077771.pdf");
                yield return OnWall("LB10-UC06-" + colour, "Cabinet loudspeaker, angled front, 6 W", "", null, Six, 145, 18000, 91,
                    null, L(null, null, null, 165, null, 88, null), null,
                    "V1, 20 January 2020", "LB10_UC06_x_Data_sheet_enUS_75837011979.pdf");
                yield return OnWall("LB10-UC06V-" + colour, "Cabinet loudspeaker, angled front, volume control, 6 W", "", null, Six, 145, 18000, 91,
                    null, L(null, null, null, 165, null, 88, null), null,
                    "V1, 20 January 2020", "LB10_UC06V_x_Data_sheet_enUS_75839074187.pdf");
                yield return OnWall("LB20-PC60EW-5" + colour, "Cabinet loudspeaker, two-way, 60 W", "IP65", 75, new double[] { 60, 30, 15 }, 55, 20000, null,
                    null, L(90, 90, 90, 90, 90, 90, 90), null,
                    "V10, 17 August 2022", "LB20_PC60EW_5_Cabine_Data_sheet_enUS_33817915787.pdf",
                    "The level is measured with the speaker against a wall. The sheet gives one opening angle, 90°, and does not say at which frequency: it is used for every band.", 89);
            }
            yield return OnWall("LB7-UC06E", "Cabinet loudspeaker, ABS, 6 W", "IP21", 9, Six, 170, 20000, 93,
                OneWattInAll(74.3, 82.0, 84.5, 84.9, 84.1, 81.9, 78.2), L(null, null, 180, 180, 130, 85, null), L(null, null, 180, 180, 110, 98, null),
                "V15, 22 March 2024", "LB7_UC06E_Data_sheet_enUS_42932387339.pdf", OneWattNote);
            yield return Lb7("LB7-UC06V", "Cabinet loudspeaker, ABS, volume control, 6 W", "V8, 2 October 2019", "LB7_UC06V_Data_sheet_enUS_42932382987.pdf");
            yield return Lb7("LB7-UC06VR", "Cabinet loudspeaker, ABS, volume control with relay, 6 W", "V7, 2 October 2019", "LB7_UC06VR_Data_sheet_enUS_42932275467.pdf");
        }

        static SpeakerLibraryEntry OnWall(string model, string description, string protection, double? max, double[] taps, double low, double high, double? at1k,
            double?[] octaves, double?[] horizontal, double?[] vertical, string version, string file, string note = "", double? broadband = null) =>
            Of(model, description, Surface, protection, max, taps, low, high, at1k, octaves, horizontal, vertical, version, file, note, broadband, SpeakerMounting.Wall);

        static SpeakerLibraryEntry Lb7(string model, string description, string version, string file) =>
            OnWall(model, description, "", null, Six, 160, 20000, 94,
                L(79.4, 89.6, 87.9, 93.5, 92.2, 92.1, 89.5), L(180, 180, 180, 180, 104, 84, 64), L(180, 180, 180, 180, 116, 92, 58), version, file,
                "For the vertical angle at 1 kHz the sheet prints 180° in its specifications and 85° in its octave table: 180° is used, it fits the bands beside it.");

        // ------------------------------------------------------------------ hanging from the ceiling

        static IEnumerable<SpeakerLibraryEntry> Pendants()
        {
            yield return Of("LBC3095/15", "Pendant sphere loudspeaker, 10 W", Pendant, "IP33", 15, Ten, 130, 20000, 89,
                L(80, 85, 84, 89, 89, 85, 85), L(360, 360, 360, 180, 125, 90, 55), null,
                "V8, 13 October 2017", "LBC3095_15_Data_sheet_enUS_9007201183019147.pdf");
            yield return Of("LS1-UC20E-1", "Pendant sphere loudspeaker, 20 W", Pendant, "IP65", null, Twenty, 80, 20000, 86,
                L(84.1, 84.7, 84.3, 85.3, 88.3, 90.7, 90.7), L(360, 360, 360, 220, 122, 65, 37), null,
                "V17, 18 June 2018", "LS1_UC20E_1_Data_sheet_enUS_18014400439536139.pdf");
            yield return Of("LS1-OC100E-1", "Pendant loudspeaker for large halls, 100 W", Pendant, "IP42", 150, new double[] { 100, 50, 25 }, 60, 20000, 89,
                OneWattInAll(81.4, 82.5, 80.9, 81.7, 81.1, 80.3, 76.5), L(null, null, 127, 175, 172, 96, null), L(null, null, 140, 180, 175, 135, null),
                "V19, 7 November 2025", "LS1_OC100E_1_Data_sheet_enUS_1931451531.pdf", OneWattNote);
        }

        // ------------------------------------------------------------------ sound projectors

        const string TwoSided = "It radiates to two opposite sides and the sheet gives the angles of each. Only the side the family faces is calculated; "
            + "for the other, place a second speaker that faces the other way. ";

        static IEnumerable<SpeakerLibraryEntry> Projectors()
        {
            yield return Of("LP1-UC10E-1", "Unidirectional sound projector, 10 W", Projector, "IP65", null, Ten, 75, 20000, 86,
                L(84.0, 84.3, 84.4, 86.0, 89.4, 91.1, 94.3), L(360, 360, 360, 220, 124, 65, 35), null,
                "V16, 18 June 2018", "LP1_UC10E_1_Data_sheet_enUS_9007201183921163.pdf");
            yield return Of("LP1-UC20E-1", "Unidirectional sound projector, 20 W", Projector, "IP65", null, Twenty, 75, 20000, 87,
                L(84.5, 85.5, 84.7, 87.2, 90.2, 92.1, 95.9), L(360, 360, 360, 220, 124, 65, 34), null,
                "V14, 18 June 2018", "LP1_UC20E_1_Data_sheet_enUS_18014400439098763.pdf");
            yield return Of("LP1-BC10E-1", "Bidirectional sound projector, 10 W", Projector, "IP65", 15, new[] { 10, 5, 2.5, 1.25 }, 75, 20000, 80,
                L(75.4, 80.3, 81.3, 80.5, 83.5, 85.4, 89.2), L(120, 120, 132, 162, 153, 62, 35), null,
                "V12, 16 May 2017", "LP1_BC10E_1_Data_sheet_enUS_9007201183477771.pdf", TwoSided);
            yield return Of("LBC3094/15", "Sound projector, 10 W", Projector, "IP63", 15, Ten, 140, 10000, 94,
                L(84.7, 88.4, 85.7, 94.0, 91.6, 88.9, 84.1), L(360, 360, 360, 152, 106, 60, 38), null,
                "V11, 2 January 2018", "LBC3094_15_Data_sheet_enUS_9007201182775563.pdf");
            yield return Of("LBC3430/03", "Bidirectional sound projector, metal, 12 W", Projector, "IP55", 18, Twelve, 200, 19000, 93,
                OneWattInAll(69.4, 82.4, 84.2, 82.9, 86.2, 83.4, 81.5), L(null, null, 130, 158, 146, 48, null), null,
                "V18, 22 August 2024", "LBC3430_03_Data_sheet_enUS_14023154315.pdf", TwoSided + OneWattNote);
            yield return Of("LBC3432/03", "Unidirectional sound projector, metal, 20 W", Projector, "IP66", 30, Twenty, 180, 20000, 93,
                OneWattInAll(82.2, 85.3, 82.3, 84.7, 85.6, 89.1, 78.8), L(null, null, 360, 180, 110, 50, null), null,
                "V18, 20 May 2024", "LBC3432_03_Data_sheet_enUS_14023155723.pdf", OneWattNote);
            yield return Of("LBC3941/12", "Sound projector, wide angle, 6 W", Projector, "IP65", null, Six, 140, 18000, 89,
                L(78.4, 86.2, 83.8, 89.2, 93.5, 91.2, 88.4), L(360, 360, 360, 216, 110, 72, 74), null,
                "V2, 24 June 2019", "LBC3941_12_Data_sheet_enUS_51146795531.pdf");
        }

        // ------------------------------------------------------------------ columns and line arrays

        static IEnumerable<SpeakerLibraryEntry> Columns()
        {
            // "> 180" is written 180: all round for the calculation
            const string metal = "LA1_UMx0E_1_Data_sheet_enUS_27021599676425611.pdf";
            yield return Of("LA1-UM20E-1", "Metal column loudspeaker, 20 W", Column, "IP65", 30, Twenty, 240, 16000, 92,
                L(75.9, 82.9, 88.7, 91.5, 93.9, 94.5, 89.6), L(360, 360, 360, 210, 148, 94, 95), L(180, 180, 160, 80, 43, 22, 10),
                "V11, 14 December 2016", metal);
            yield return Of("LA1-UM40E-1", "Metal column loudspeaker, 40 W", Column, "IP65", 60, new double[] { 40, 20, 10, 5 }, 250, 16000, 95,
                L(78.5, 86.7, 92.2, 95.2, 97.4, 97.8, 90.7), L(360, 360, 360, 240, 146, 92, 97), L(180, 180, 82, 40, 22, 12, 6),
                "V11, 14 December 2016", metal);
            yield return Of("LBC3200/00", "Line array loudspeaker, indoor, 30 W", Column, "IP21C", 45, Thirty, 190, 18000, 91,
                OneWattInAll(75, 80, 81, 82, 83.4, 82.5, 76.2), L(null, 360, 360, 220, 190, 130, 100), L(null, 360, 120, 70, 32, 18, 10),
                "V17, 20 October 2025", "LBC_3200_00_Data_sheet_enUS_9007201167764235.pdf",
                OneWattNote + "The angles at 250 Hz and 8 kHz are from sheet V7, 3 July 2015.");
            yield return Of("LBC3201/00", "Line array loudspeaker, indoor, 60 W", Column, "IP21C", 90, new double[] { 60, 30, 15 }, 190, 18000, 91,
                OneWattInAll(71.5, 79.3, 81.3, 81.7, 82.5, 80.7, 73.6), L(null, 360, 360, 210, 192, 132, 100), L(null, 107, 67, 50, 33, 22, 12),
                "V16, 17 December 2024", "LBC_3201_00_Data_sheet_enUS_9007201168096395.pdf",
                OneWattNote + "The angles at 250 Hz and 8 kHz are from sheet V9, 7 June 2018.");
            yield return Of("LBC3210/00", "Line array loudspeaker, outdoor, 60 W", Column, "IP66", 90, new double[] { 60, 30, 15 }, 190, 20000, 97,
                OneWattInAll(75.6, 83.8, 87.8, 88.0, 84.0, 84.1, 78.4), L(null, 360, 360, 170, 160, 90, 60), L(null, 100, 60, 55, 34, 18, 10),
                "V17, 17 December 2024", "LBC_3210_00_Data_sheet_enUS_9007201168372747.pdf",
                OneWattNote + "The angles at 250 Hz and 8 kHz are from sheet V10, 7 June 2018.");
        }

        // ------------------------------------------------------------------ horns

        static IEnumerable<SpeakerLibraryEntry> Horns()
        {
            yield return Horn("LH1-10M10E", "Horn loudspeaker, rectangular, 10 W", "IP65", null, new[] { 10, 5, 2.5, 1.25 }, 280, 5800, 102,
                L(55.1, 93.1, 93.9, 102.0, 100.1, 97.2, 87.4), L(null, 360, 360, 120, 72, 35, 22), L(null, 360, 360, 125, 76, 36, 24),
                "V14, 8 June 2018", "LH1_10M10E_Data_sheet_enUS_9007201187507979.pdf");
            yield return Horn("LH2-UC06", "Horn loudspeaker, ABS, 6 W", "IP67", 9, Six, 600, 5000, 97,
                L(47.9, 59.7, 87.3, 97, 96.1, 96.8, 90.8), L(360, 360, 360, 360, 92, 59, 25), null,
                "V7, 7 November 2017", "LH2_UC06_Data_sheet_enUS_27021617408093195.pdf");
            yield return Horn("LH2-UC15E", "Horn loudspeaker, marine, 15 W", "IP67", 22.5, Fifteen, 300, 9000, 107,
                OneWattInAll(52.9, 83.3, 91.4, 98, 99.6, 98.6, 90.9), L(null, null, 360, 119, 68, 38, null), null,
                "V17, 20 August 2024", "LH2_UC15E_Data_sheet_enUS_36028816712494731.pdf",
                "The sheet gives horizontal angles only: they are used vertically too. " + OneWattNote);
            const string exTaps = "Horn loudspeaker, explosion-proof, ";
            double[] ex = { 25, 15, 6.5, 5, 2.5, 1.5 };
            yield return Horn("LH3-UC25XL", exTaps + "long, 25 W", "IP66/67", null, ex, 380, 7000, 109,
                L(62.1, 92.0, 102.0, 107.1, 107.0, 100.4, 95.3), L(360, 360, 360, 93, 52, 32, 27), L(360, 360, 360, 117, 70, 39, 18),
                "V14, 20 November 2024", "LH3_UC25XL_Data_sheet_enUS_86923226123.pdf");
            yield return Horn("LH3-UC25XS", exTaps + "short, 25 W", "IP66/67", null, ex, 380, 8000, 106,
                L(57.9, 81.3, 97.6, 103.8, 105.7, 99.8, 97.0), L(360, 360, 360, 155, 81, 47, 32), L(360, 360, 360, 188, 95, 50, 29),
                "V14, 20 November 2024", "LH3_UC25XS_Data_sheet_enUS_86923229451.pdf");

            const string old = "Data_sheet_enUS_1932599307.pdf";
            yield return Horn("LBC3481/12", "Horn loudspeaker, circular, 10 W", "IP65", 15, Ten, 500, 7000, 103,
                L(null, null, 94, 103, 105, 98, 86), L(null, null, 180, 160, 95, 50, 30), null, "V6, 1 July 2015", old);
            yield return Horn("LBC3491/12", "Horn loudspeaker, rectangular, 10 W", "IP65", 15, Ten, 480, 5500, 108,
                L(null, null, 99, 108, 111, 106, 97), L(null, null, 180, 90, 55, 40, 30), L(null, null, 180, 130, 80, 45, 15), "V6, 1 July 2015", old);
            yield return Horn("LBC3492/12", "Horn loudspeaker, circular, 20 W", "IP65", 30, new double[] { 20, 10, 5 }, 380, 5500, 110,
                L(null, 93, 105, 110, 112, 104, 90), L(null, 180, 145, 80, 45, 35, 30), null, "V6, 1 July 2015", old);
            yield return Horn("LBC3493/12", "Horn loudspeaker, circular, 30 W", "IP65", 45, Thirty, 380, 5000, 111,
                L(null, 92, 105, 111, 112, 104, 90), L(null, 180, 120, 70, 45, 40, 30), null, "V6, 1 July 2015", old);

            double?[] large = L(74.0, 91.7, 102.5, 111.3, 106.5, 99.9, 92.6), narrow = L(null, 179, 93, 55, 37, 26, 15);
            yield return Horn("LBC3483/00", "Horn loudspeaker, 20 inch, 35 W", "IP65", 52.5, ThirtyFive, 380, 5000, 112, large, narrow, null,
                "V11, 16 May 2017", "LBC_3483_00_Data_sheet_enUS_1933988747.pdf");
            // A driver and a horn that are ordered apart: the sheet gives the values of these three pairs
            const string pairs = "LBC347x_00_Data_sheet_enUS_17868971915.pdf";
            yield return Horn("LBC3472/00 + LBC3478/00", "Horn driver 25 W with 14 inch horn", "IP65", 37.5, new[] { 25, 12.5, 6.25 }, 550, 5000, 107,
                L(60.1, 86.6, 100.2, 106.9, 104.1, 99.4, 87.8), L(null, 360, 120, 75, 43, 25, 22), null, "V19, 21 October 2020", pairs);
            yield return Horn("LBC3473/00 + LBC3479/00", "Horn driver 35 W with 20 inch horn", "IP65", 52.5, ThirtyFive, 380, 5000, 112,
                large, narrow, null, "V19, 21 October 2020", pairs);
            yield return Horn("LBC3474/00 + LBC3479/00", "Horn driver 50 W with 20 inch horn", "IP65", 75, new[] { 50, 25, 12.5 }, 350, 4000, 110,
                L(84.3, 99.0, 105.2, 111.0, 106.2, 99.2, 91.2), narrow, null, "V19, 21 October 2020", pairs);

            yield return Horn("LHM-10MGE", "Horn loudspeaker, 10 W", "IP66", null, new double[] { 10, 5 }, 397, 8680, 104.6,
                null, L(null, null, 360, 180, 95, 50, null), null, "V3, 13 October 2026", "LHM_10MGE_Data_sheet_all_184326320139.pdf", "", 101.5);
            yield return Horn("LHM-30MGE", "Horn loudspeaker, 30 W", "IP66", null, new double[] { 30, 15 }, 291, 6780, 108.5,
                null, L(null, null, 190, 105, 60, 30, null), null, "V2, 13 October 2026", "LHM_30MGE_Data_sheet_all_184326323723.pdf", "", 104.3);
            yield return Horn("LHM-50MGE", "Horn loudspeaker, 50 W", "IP66", null, new double[] { 50, 25 }, 331, 6040, 111.7,
                null, L(null, null, 144, 90, 45, 24, null), null, "V3, 15 October 2026", "LHM_50MGE_Data_sheet_all_184326327307.pdf", "", 106.7);
            yield return Horn("LHP-60CGE", "Horn loudspeaker for music, 60 W", "IP66", null, new double[] { 60, 30, 15 }, 121, 20000, 97.7,
                null, L(null, null, 120, 65, 90, 80, null), L(null, null, 160, 100, 110, 115, null), "V2, 2 September 2026", "LHP_60CGE_Data_sheet_all_182477761163.pdf", "", 98.5);

            yield return NetworkHorn("LHN-UC15L-SIP", "long throw", 380, 122, L(null, null, null, 100, null, 30, null), L(null, null, null, 130, null, 30, null),
                "LHN_UC15L_SIP_Data_sheet_enUS_101491542411.pdf");
            yield return NetworkHorn("LHN-UC15W-SIP", "wide", 370, 118, L(null, null, null, 140, null, 40, null), L(null, null, null, 180, null, 40, null),
                "LHN_UC15W_SIP_Data_sheet_enUS_101491643787.pdf");
        }

        static SpeakerLibraryEntry Horn(string model, string description, string protection, double? max, double[] taps, double low, double high, double at1k,
            double?[] octaves, double?[] horizontal, double?[] vertical, string version, string file, string note = "", double? broadband = null) =>
            Of(model, description, HornKind, protection, max, taps, low, high, at1k, octaves, horizontal, vertical, version, file, note, broadband);

        /// <summary>A horn with its amplifier inside: the sheet gives the highest level, not the level of 1 W.</summary>
        static SpeakerLibraryEntry NetworkHorn(string model, string what, double low, double highest, double?[] horizontal, double?[] vertical, string file) =>
            Of(model, $"Network horn loudspeaker (SIP), {what}, 15 W", HornKind, "IP66", null, new double[] { 15, 7 }, low, 11000, null, null, horizontal, vertical,
                "V3, 31 January 2024", file,
                $"It has its own amplifier: the sheet gives no level for 1 W but the highest one, {highest:0} dB at 1 m with 15 W (PoE+), from 500 Hz to 8 kHz. The level for 1 W is calculated from it. 7 W stands for PoE.",
                OfOneWatt(highest, 15));

        // ------------------------------------------------------------------

        static double?[] L(params double?[] bands) => bands;

        /// <summary>
        /// Octave levels of the sheets from 2024 on, measured with 1 W of noise over all octaves together: with 1 W in each, as the
        /// other sheets give them, every one of the seven is 10·log 7 louder. That this is what they mean shows in their sum,
        /// which is the sheet's broadband sensitivity (EN 54-24, 1 W, 4 m) taken to 1 m.
        /// </summary>
        static double?[] OneWattInAll(params double[] bands) => bands.Select(l => (double?)System.Math.Round(l + 10 * System.Math.Log10(bands.Length), 1)).ToArray();

        const string OneWattNote = "The sheet gives the octave levels for 1 W over all octaves together. Here they are for 1 W in each octave, 8.5 dB higher. ";

        /// <param name="mounting">Where the kind alone does not say it.</param>
        static SpeakerLibraryEntry Of(string model, string description, SpeakerKind kind, string protection, double? max, double[] taps,
            double low, double high, double? at1k, double?[] octaves, double?[] horizontal, double?[] vertical, string version, string file, string note = "",
            double? broadband = null, SpeakerMounting? mounting = null)
        {
            return Built("Bosch", model, new SpeakerSheet
            {
                Description = description, Kind = kind, Mounting = mounting ?? MountingOf(kind), Protection = protection,
                RatedPowerW = taps[0], MaxPowerW = max, TapsW = taps.Length > 1 ? taps : null,
                LowHz = low, HighHz = high, Sensitivity1kDb = at1k, BroadbandDb = broadband, OctaveSplDb = octaves, HorizontalDeg = horizontal, VerticalDeg = vertical,
                Source = "Bosch data sheet " + version, SourceUrl = Address(Sheets, file), Note = note.Trim()
            });
        }

        static SpeakerLibraryEntry Built(string maker, string model, SpeakerSheet sheet, string[] codes = null)
        {
            En54Marks.Mark(maker + " " + model, sheet);
            SpeakerLibraryEntry e = new SpeakerLibraryEntry { Name = maker + " " + model, Manufacturer = maker, Model = model, Codes = codes }.With(sheet);
            e.IsBuiltIn = true;
            return e;
        }

        static string Address(string folder, string file) => file.StartsWith("https://") ? file : folder + file;

        /// <summary>The level of 1 W of a speaker with an amplifier, whose sheet gives the highest one.</summary>
        static double OfOneWatt(double highest, double watts) => System.Math.Round(highest - 10 * System.Math.Log10(watts), 1);

        static SpeakerMounting MountingOf(SpeakerKind kind) =>
            kind == Recessed || kind == Pendant ? SpeakerMounting.Ceiling : kind == Surface ? SpeakerMounting.CeilingOrWall : SpeakerMounting.Wall;

        // ------------------------------------------------------------------ the other makers: a level, and at most an angle per plane

        const SpeakerMounting Ceiling = SpeakerMounting.Ceiling, Wall = SpeakerMounting.Wall, CeilingOrWall = SpeakerMounting.CeilingOrWall;

        /// <summary>In place of a sheet's date: the values are printed on the product's page only.</summary>
        const string Page = "read 25 December 2026";

        const string Nominal = "The opening angle is the maker's nominal one: the sheet does not say at which frequency it holds. ";
        const string Unsaid = "The sheet does not say over which frequencies the sensitivity was measured: it is taken as that of noise over the whole range. ";
        const string HalfSpace = "The level was measured flush in or on a wall or ceiling (half free field). ";
        const string Biamped = "The low and high frequencies have an amplifier each: the level is that of the low ones, because the high ones are turned down to it. ";

        static string MeanOf(string range) => $"The level is the mean from {range}. ";
        static string NoiseOf(string range) => $"The level is that of noise from {range}. ";
        static string Programme(int watts) => $"The sheet gives only the power for programme material ({watts} W): half of it is taken as the continuous power. ";

        /// <param name="range">Where the sheet also gives a level at 1 m, for a narrow range that would make the speaker too loud.</param>
        static string En54(int at4m, string range = null, int at1m = 0) =>
            $"The level is from the sheet's EN 54-24 measurement: {at4m} dB for 1 W at 4 m, that is {at4m + 12} dB at 1 m. "
            + (range == null ? "" : $"For {range} alone the sheet gives {at1m} dB at 1 m. ");

        static string SheetOrPage(string date) => (date == Page ? "product page, " : "data sheet, ") + date;

        /// <summary>One angle, which the sheet gives without a frequency or for 1 kHz: with no other, it is used for every band.</summary>
        static double?[] At1k(double deg) => L(null, null, null, deg, null, null, null);
        static double?[] At2k(double deg) => L(null, null, null, null, deg, null, null);

        /// <summary>The power and, after it, the lower taps, in W.</summary>
        static double[] W(params double[] taps) => taps;

        /// <param name="level">dB for 1 W at 1 m, over the speaker's range.</param>
        /// <param name="codes">The maker's codes of its versions that sound alike (colours), with ", " between them.</param>
        static SpeakerLibraryEntry New(string maker, string model, string description, SpeakerKind kind, string protection, double[] power, double? low, double? high,
            double level, double?[] horizontal, double?[] vertical, string source, string address, string note, SpeakerMounting? mounting, string codes) =>
            Built(maker, model, new SpeakerSheet
            {
                Description = description, Kind = kind, Mounting = mounting ?? MountingOf(kind), Protection = protection,
                RatedPowerW = power[0], TapsW = power.Length > 1 ? power : null, LowHz = low, HighHz = high, BroadbandDb = level,
                HorizontalDeg = horizontal, VerticalDeg = vertical, Source = maker + " " + source, SourceUrl = address, Note = note.Trim()
            }, codes.Length == 0 ? null : codes.Split(new[] { ", " }, System.StringSplitOptions.None));
    }
}
