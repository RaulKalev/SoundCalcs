using System.Collections.Generic;

namespace SoundCalcs.Domain
{
    public static partial class SpeakerCatalogue
    {
        /// <summary>
        /// The products certified to EN 54-24 (loudspeakers for voice alarm systems), checked in their data sheets and on their
        /// product pages on 25 December 2026. People choose voice alarm speakers by this mark, so a product stands here only when
        /// its maker's sheet or page calls the product itself certified or lists the standard among its certifications. Not enough:
        /// <list type="bullet">
        /// <item>"for voice alarm systems", BS 5839-8, EN 60849 or UL 1480 alone (Bosch LBC3099/41, LBC3011, LBC347x; TOA BS-680U)</item>
        /// <item>the words beside an accessory (the fire dome in the sheets of Bosch LHM0606 and LBC3090) or beside another product on
        /// the same page (Biamp's pages list related ones), or a version of the same speaker without the certificate (Biamp H10-G, AMC SP 10)</item>
        /// <item>"complies with EN 54-24" that the maker's own declaration of conformity does not bear out (AMC EVAC 5, 50X and 6)</item>
        /// </list>
        /// No sheet or page of Axis, Crestron or Ecler mentions the standard. All others are "not stated", which is not "not certified".
        /// </summary>
        static class En54Marks
        {
            /// <summary>What the certificate holds only with, where the sheet says so.</summary>
            const string Equaliser = "the equaliser settings in the data sheet",
                Lc1 = "fire dome LC1-MFD or LC1-MFDS, surface box LC1-CSMB, or mounting ring LC1-CMR with back box LC1-CBB",
                Lc4 = "back box LC4-CBB or fire dome LC4-MFD";

            /// <summary>By the product's name: the number of its certificate or, where only that is printed, of the maker's declaration of performance.</summary>
            static readonly Dictionary<string, string[]> Marks = new Dictionary<string, string[]>
            {
                // recessed
                ["Bosch LBC3086/41"] = Certified("", "fire dome LBC3081/02"),
                ["Bosch LBC3087/41"] = Certified("", "fire dome LBC3080/01"),
                ["Bosch LC1-WC06E8"] = Certified("1438-CPR-0194", Lc1),
                ["Bosch LC1-WM06E8"] = Certified("1438-CPR-0194", Lc1),
                ["Bosch LC1-UM06E8"] = Certified("1438-CPR-0194", Lc1),
                ["Bosch LC1-UM12E8"] = Certified("1438-CPR-0194", Lc1),
                ["Bosch LC1-UM24E8"] = Certified("1438-CPR-0194", Lc1),
                ["Bosch LC4-UC06E"] = Certified("", Lc4),
                ["Bosch LC4-UC12E"] = Certified("", Lc4),
                ["Bosch LC4-UC24E"] = Certified("", Lc4),
                ["Bosch LC5-WC06E4"] = Certified("1438-CPR-1102", "back box LC5-CBB"),
                ["Bosch LCM-12MWE"] = Certified(),
                ["AMC MCR 4EN"] = Certified("1438-CPR-1120"),
                ["Biamp EN-CM5T6"] = Certified("1438-CPR-0351"),
                ["Biamp EN-CM6T6"] = Certified("1438-CPR-0351"),
                // surface-mounted
                ["Bosch LB1-UM06E-1"] = Certified(),
                ["Bosch LB1-UM20E-D"] = Certified(),
                ["Bosch LB1-UM20E-L"] = Certified(),
                ["Bosch LB1-UM50E-D"] = Certified(),
                ["Bosch LB1-UM50E-L"] = Certified(),
                ["Bosch LB20-PC60EW-5D"] = Certified("0905-CPR-00816"),
                ["Bosch LB20-PC60EW-5L"] = Certified("0905-CPR-00816"),
                ["Bosch LB7-UC06E"] = Certified("1438-CPR-0591"),
                ["Bosch LBC3018/01"] = Certified(),
                ["AMC iSpeak 5EN"] = Certified("1438-CPR-0508"),
                ["Biamp EN-SM6T10-W"] = Certified("1438-CPR-0352"),
                ["Biamp EN-SMS6MT6-W"] = Certified("1438-CPR-0354"),
                ["Biamp EN-SMS6T6-W"] = Certified("1438-CPR-0354"),
                ["Biamp EX-S6"] = Certified(),
                ["Biamp EX-S8"] = Certified(),
                ["Biamp EX-S10"] = Certified(),
                ["TOA F-03BT/WT-WP-UE"] = Certified("DoP 24-105"),
                ["TOA F-05BT/WT-WP-UE"] = Certified("DoP 24-105"),
                ["TOA F-08BT/WT-WP-UE"] = Certified("DoP 24-105"),
                // pendant
                ["Bosch LS1-OC100E-1"] = Certified("1438-CPR-0255"),
                ["Bosch LS1-UC20E-1"] = Certified(),
                ["Biamp EN-SPH5T16-W"] = Certified("1438-CPR-0353"),
                ["Biamp EN-SPH6T20-W"] = Certified("1438-CPR-0353"),
                // sound projectors
                ["Bosch LBC3430/03"] = Certified("1438-CPR-0326"),
                ["Bosch LBC3432/03"] = Certified("1438-CPR-0328"),
                ["Bosch LP1-BC10E-1"] = Certified(),
                ["Bosch LP1-UC10E-1"] = Certified(),
                ["Bosch LP1-UC20E-1"] = Certified(),
                ["AMC SP 10EN"] = Certified("1438-CPR-0507"),
                ["Biamp EN-MP5T20-W"] = Certified("1438-CPR-0356"),
                ["Biamp EN-MPBD5T10-W"] = Certified("1438-CPR-0356"),
                // columns
                ["Bosch LA1-UM20E-1"] = Certified(),
                ["Bosch LA1-UM40E-1"] = Certified(),
                ["Bosch LBC3200/00"] = Certified(),
                ["Bosch LBC3201/00"] = Certified(),
                ["Bosch LBC3210/00"] = Certified(),
                // horns
                ["Bosch LBC3483/00"] = Certified("", Equaliser),
                ["Bosch LH1-10M10E"] = Certified("", Equaliser),
                ["Bosch LH2-UC15E"] = Certified("0560-CPR-142190008", Equaliser),
                ["Bosch LHM-10MGE"] = Certified("", Equaliser),
                ["Bosch LHM-30MGE"] = Certified("", Equaliser),
                ["Bosch LHM-50MGE"] = Certified("", Equaliser),
                ["Bosch LHP-60CGE"] = Certified("", Equaliser),
                ["AMC HQ 15EN"] = Certified("1438-CPR-0550", Equaliser),
                ["Biamp EN-H10-G"] = Certified("1438-CPR-0355"),
                ["Biamp EN-H15-G"] = Certified("1438-CPR-0355"),
                // loud ones for halls and grounds
                ["Biamp R.35-3896-EN"] = Certified(),
                ["Biamp R1-64Z-EN"] = Certified(),
                ["Biamp R1-66Z-EN"] = Certified(),
                ["Biamp R1-94Z-EN"] = Certified(),
                ["Biamp R2-474Z-EN"] = Certified(),
                ["Biamp R2-52Z-EN"] = Certified("", "the maker's equaliser curve"),
                ["Biamp R2-694Z-EN"] = Certified(),
                ["Biamp R2-77Z-EN"] = Certified("", "the maker's equaliser curve"),
                ["Biamp R2-94Z-EN"] = Certified(),
                ["TOA HA-1030EN"] = Certified("DoP 23-103"),
                ["TOA HA-1060EN"] = Certified("DoP 23-103"),
                ["TOA HA-2120EN"] = Certified("DoP 23-104"),
                ["TOA HA-2240EN"] = Certified("DoP 23-104")
            };

            static string[] Certified(string certificate = "", string onlyWith = "") => new[] { certificate, onlyWith };

            internal static IEnumerable<string> Names => Marks.Keys;

            /// <summary>Puts the mark of the product called <paramref name="name"/> on its sheet; without one the sheet stays "not stated".</summary>
            internal static void Mark(string name, SpeakerSheet sheet)
            {
                if (!Marks.TryGetValue(name, out string[] mark)) return;
                sheet.En54 = true;
                sheet.En54Certificate = mark[0];
                sheet.En54OnlyWith = mark[1];
            }
        }

        /// <summary>The names of the products marked as certified to EN 54-24.</summary>
        public static IEnumerable<string> En54Names => En54Marks.Names;
    }
}
