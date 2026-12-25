namespace SoundCalcs.Domain
{
    public static partial class SpeakerCatalogue
    {
        // The list is https://www.ecler.com/en/products/audio/loudspeakers/ as of 25 December 2026. Without subwoofers and MIA-40, whose
        // sheet gives levels only for the whole system with its subwoofer. "File of" is the date of the sheet's file: it prints none.
        // Peak and programme powers are left out.

        const string EclerSheets = "https://media.ecler.com/";

        const string Widest = "The angle is the widest between 1 and 4 kHz. ";
        const string WidestVertical = "The sheet has angles per octave only for the horizontal plane; the vertical one is the widest between 1 and 4 kHz. ";

        static SpeakerLibraryEntry Ecler(string model, string description, SpeakerKind kind, string protection, double[] power, double? low, double? high, double level,
            double?[] horizontal, double?[] vertical, string date, string file, string note = "", SpeakerMounting? mounting = null, string codes = "") =>
            New("Ecler", model, description, kind, protection, power, low, high, level, horizontal, vertical, SheetOrPage(date), Address(EclerSheets, file), note, mounting, codes);

        static SpeakerLibraryEntry[] EclerSpeakers() => new[]
        {
            // recessed
            Ecler("eIC51FM", "Ceiling loudspeaker, 4.5 inch, 6 W", Recessed, "IP50", W(6, 3), 115, 17000, 91, At1k(157), null,
                "file of 10 July 2023", "1716964119-ecler-eic51fm-data-sheet.pdf", Widest),
            Ecler("eIC52", "Ceiling loudspeaker, two-way, 5.25 inch, 6 W (20 W at 8 Ω)", Recessed, "", W(6, 3), 65, 20000, 89, L(115, 133, 144, 151, 113, 67, 75), null,
                "file of 21 February 2025", "1740395618-ecler-eic52-data-sheet.pdf"),
            Ecler("eIC52MS", "Ceiling loudspeaker for saunas and ships, two-way, 5 inch, 8 Ω, 20 W", Recessed, "IP54", W(20), 83, 20000, 91, L(115, 133, 147, 155, 142, 100, 84), null,
                "file of 22 September 2025", "1758536286-ecler-eic52ms-data-sheet.pdf"),
            Ecler("IC3", "Ceiling loudspeaker, 3 inch, 6 W (10 W at 8 Ω)", Recessed, "", W(6, 3, 1.5), 110, 20000, 86, L(100, 102, 142, 140, 147, 132, 57), null,
                "file of 3 May 2023", "1750159001-ecler-ic3-data-sheet.pdf"),
            Ecler("IC6i", "Ceiling loudspeaker, two-way, 6.5 inch, 15 W (40 W at low impedance)", Recessed, "", W(15, 7.5, 5, 2.5), 75, 20000, 93, L(117, 151, 155, 151, 163, 58, 48), null,
                "file of 30 October 2025", "1761837483-ecler-ic6i-data-sheet.pdf"),
            Ecler("IC8", "Ceiling loudspeaker, two-way, 8 inch, 30 W (60 W at 8 Ω)", Recessed, "", W(30, 15, 7.5, 5), 65, 20000, 94, L(118, 136, 147, 136, 85, 42, 64), null,
                "file of 3 May 2023", "1750159532-ecler-ic8-data-sheet.pdf"),
            Ecler("IC8i", "Ceiling loudspeaker, two-way, 8 inch, 30 W (60 W at low impedance)", Recessed, "", W(30, 15, 7.5, 5), 65, 20000, 94, L(122, 150, 157, 152, 90, 41, 86), null,
                "file of 30 October 2025", "1761837741-ecler-ic8i-data-sheet.pdf"),
            Ecler("IW103", "Wall and ceiling loudspeaker, flush, 3 inch, 30 W", Recessed, "", W(30, 15), 83, 20000, 84, L(118, 133, 151, 158, 156, 93, 78), null,
                "file of 21 February 2025", "1740408155-ecler-iw103-data-sheet.pdf", mounting: CeilingOrWall),
            Ecler("NIC-3", "Ceiling loudspeaker, 3 inch, 10 W (20 W at 8 Ω)", Recessed, "IP66", W(10), 108, 22000, 85, L(170, 180, 180, 170, 172, 117, 73), null,
                "file of 8 May 2026", "1796314294-ecler-nic-3-data-sheet.pdf", HalfSpace + Unsaid),
            Ecler("NIC-6", "Ceiling loudspeaker, two-way, 6.5 inch, 50 W, also at 8 Ω", Recessed, "IP66", W(50, 25, 12.5), 66, 20000, 88, L(165, 170, 177, 160, 103, 66, 94), null,
                "file of 8 May 2026", "1796314393-ecler-nic-6-data-sheet.pdf", HalfSpace + Unsaid),
            Ecler("NIC-8", "Ceiling loudspeaker, two-way, 8 inch, 70 W, also at 8 Ω", Recessed, "IP66", W(70, 35, 17.5, 8.75), 59, 20000, 86, L(166, 167, 175, 151, 66, 62, 92), null,
                "file of 8 May 2026", "1796314632-ecler-nic-8-data-sheet.pdf", HalfSpace + Unsaid),
            Ecler("VIC6", "Ceiling loudspeaker, two-way, with back can, 6.5 inch, 40 W, also at 8 Ω", Recessed, "IPX4", W(40, 20, 10, 5), 61, 20000, 89, L(98, 102, 140, 124, 75, 45, 63), null,
                "file of 21 February 2025", "1740408012-ecler-vic6-data-sheet.pdf"),
            Ecler("VIC6X", "Ceiling loudspeaker, two-way, wide, with back can, 6.5 inch, 40 W, also at 8 Ω", Recessed, "IPX4", W(40, 20, 10, 5), 85, 20000, 91, L(140, 163, 173, 166, 110, 63, 68), null,
                "file of 21 February 2025", "1740407874-ecler-vic6x-data-sheet.pdf"),
            Ecler("VIC8", "Ceiling loudspeaker, two-way, with back can, 8 inch, 60 W, also at 8 Ω", Recessed, "IPX4", W(60, 30, 15, 7.5), 59, 20000, 90, L(102, 98, 138, 120, 69, 63, 93), null,
                "file of 21 February 2025", "1740407917-ecler-vic8-data-sheet.pdf"),
            Ecler("VIC8X", "Ceiling loudspeaker, two-way, wide, with back can, 8 inch, 60 W, also at 8 Ω", Recessed, "IPX4", W(60, 30, 15, 7.5), 75, 20000, 93, L(141, 166, 169, 163, 113, 68, 55), null,
                "file of 21 February 2025", "1740407965-ecler-vic8x-data-sheet.pdf"),
            // surface-mounted
            Ecler("AMBIT-13", "Wall loudspeaker, two-way, 3.5 inch, 15 W (25 W at 8 Ω)", Surface, "IP54", W(15, 7.5, 5, 2.5), 120, 22000, 87, At1k(180), null,
                "file of 7 May 2026", "1778234237-ecler-ambit-13-data-sheet.pdf", Widest + HalfSpace),
            Ecler("AMBIT-16", "Wall loudspeaker, coaxial, 6.5 inch, 30 W (50 W at 8 Ω)", Surface, "IP54", W(30, 15, 7.5, 5), 97, 20000, 91, L(360, 360, 195, 143, 100, 67, 106), null,
                "file of 16 May 2025", "1753193414-ecler-ambit-16-data-sheet.pdf", "The sheet has angles per octave only for the horizontal plane. Vertically the speaker opens nearly as wide (143° × 140°, the widest between 1 and 4 kHz), so they are used for both."),
            Ecler("AMBIT-18", "Wall loudspeaker, coaxial, 8 inch, 60 W (100 W at 8 Ω)", Surface, "IP54", W(60, 30, 15, 7.5), 75, 20000, 90, L(360, 360, 180, 125, 85, 115, 100), null,
                "file of 16 May 2025", "1748960106-ecler-ambit-18-data-sheet.pdf", "The sheet has angles per octave only for the horizontal plane. Vertically the speaker opens nearly as wide (125° × 120°, the widest between 1 and 4 kHz), so they are used for both."),
            Ecler("ARQIS105i", "Cabinet loudspeaker, two-way, 5.25 inch, 8 Ω, 70 W", Surface, "IP31", W(70), 80, 20000, 89, L(360, 360, 218, 153, 135, 131, 95), L(360, 360, 360, 138, 69, 120, 87),
                "file of 16 May 2025", "1753193630-ecler-arqis105i-data-sheet.pdf"),
            Ecler("ARQIS106i", "Cabinet loudspeaker, two-way, 6 inch, 8 Ω, 120 W", Surface, "IP31", W(120), 75, 20000, 88, L(360, 360, 203, 143, 119, 115, 50), L(360, 360, 215, 159, 58, 70, 58),
                "file of 16 May 2025", "1753193796-ecler-arqis106i-data-sheet.pdf"),
            Ecler("eMOTUS3OD", "Wall loudspeaker, weather-resistant, 3 inch, 15 W (25 W at 8 Ω)", Surface, "IP65", W(15, 7.5, 5, 2.5), 120, 20000, 85, L(360, 360, 360, 196, 131, 106, 49), null,
                "file of 11 September 2026", "1789147759-ecler-emotus3od-data-sheet.pdf", "The sheet has angles per octave only for the horizontal plane. Vertically the speaker opens nearly as wide (196° × 187°, the widest between 1 and 4 kHz), so they are used for both."),
            Ecler("eMOTUS5O16", "Wall loudspeaker, weather-resistant, coaxial, 5 inch, 16 Ω, 40 W", Surface, "IP65", W(40), 80, 20000, 86, At1k(150), null,
                "file of 11 September 2026", "1789147559-ecler-emotus5o16-data-sheet.pdf", Widest),
            Ecler("eMOTUS5OD", "Wall loudspeaker, weather-resistant, coaxial, 5 inch, 30 W (40 W at 8 Ω)", Surface, "IP65", W(30, 15, 7.5, 3.75), 75, 20000, 85, At1k(150), null,
                "file of 11 September 2026", "1789147884-ecler-emotus5od-data-sheet.pdf", Widest),
            Ecler("eMOTUS5P", "Pair of wall loudspeakers with a built-in amplifier, two-way, 5 inch, 25 W each", Surface, "", W(25), 85, 20000, 77, L(360, 360, 360, 120, 84, 91, 84), null,
                "file of 11 September 2026", "1789549594-ecler-emotus5p-data-sheet.pdf"),
            Ecler("eMOTUS5PB", "Pair of wall loudspeakers with a built-in amplifier and Bluetooth, two-way, 5 inch, 25 W each", Surface, "", W(25), 85, 20000, 77, At1k(124), null,
                "file of 11 September 2026", "1789549637-ecler-emotus5pb-data-sheet.pdf", Widest),
            Ecler("eMOTUS8OD", "Wall loudspeaker, weather-resistant, two-way, 8 inch, 60 W (100 W at 8 Ω)", Surface, "IP65", W(60, 30, 15, 7.5), 65, 20000, 88, At1k(142), null,
                "file of 27 November 2025", "1764238360-ecler-emotus8od-data-sheet.pdf", Widest),
            Ecler("NIMBO-14", "Cabinet loudspeaker, coaxial, 4 inch, 8 Ω, 40 W", Surface, "IP44", W(40), 62, 20000, 81, L(360, 360, 360, 128, 73, 102, 96), At1k(196),
                "file of 17 June 2025", "1795087007-ecler-nimbo-14-data-sheet.pdf", WidestVertical),
            Ecler("NIMBO-24", "Cabinet loudspeaker, coaxial, 2 × 4 inch, 4 or 16 Ω, 80 W", Surface, "IP44", W(80), 62, 20000, 84, L(360, 360, 131, 67, 46, 167, 129), null,
                "file of 3 July 2026", "1795087215-ecler-nimbo-24-data-sheet.pdf", "The sheet has angles per octave only for the horizontal plane. Vertically the speaker opens nearly as wide (165° × 150°, the widest between 1 and 4 kHz), so they are used for both."),
            Ecler("NIMBO-26", "Cabinet loudspeaker, coaxial, 2 × 6.5 inch, 4 or 16 Ω, 140 W", Surface, "IP44", W(140), 62, 20000, 92, L(360, 360, 100, 47, 210, 100, 97), null,
                "file of 13 May 2025", "1795087443-ecler-nimbo-26-data-sheet.pdf", "The sheet has angles per octave only for the horizontal plane. Vertically the speaker opens nearly as wide (210° × 228°, the widest between 1 and 4 kHz), so they are used for both."),
            Ecler("TRAIL103", "Loudspeaker for ceiling light rails, 3 inch, 30 W (15 W at 4 Ω)", Surface, "", W(30, 15), 115, 20000, 83, L(180, 180, 180, 180, 147, 78, 82), null,
                "file of 13 April 2022", "1684160513-ecler-trail103-data-sheet.pdf", mounting: Ceiling),
            // pendant
            Ecler("DROP6i", "Pendant loudspeaker, two-way, 6.5 inch, 60 W (75 W at 8 Ω)", Pendant, "IP53", W(60, 30, 15, 7.5), 70, 20000, 90, L(360, 360, 204, 135, 106, 64, 95), null,
                "file of 27 January 2026", "1769516636-ecler-drop6i-data-sheet.pdf"),
            Ecler("eUC106", "Pendant loudspeaker, sphere, two-way, 6.5 inch, 32 W (40 W at 8 Ω)", Pendant, "IPX4", W(32, 16, 8, 4), 74, 20000, 90, L(180, 180, 180, 151, 85, 67, 122), null,
                "file of 21 February 2025", "1740399010-ecler-euc106-data-sheet.pdf"),
            // sound projectors
            Ecler("eMSP50Ti", "Sound projector, two-way, 6 inch, 50 W, also at 8 Ω", Projector, "IP66", W(50, 25, 12.5, 9, 4.5, 2.6), 153, 20000, 95, L(360, 360, 175, 66, 30, 20, 60), At1k(103),
                "file of 10 June 2025", "1761291214-ecler-emsp50ti-data-sheet.pdf", WidestVertical),
            Ecler("ePRS10Ti", "Sound projector, plastic, 10 W", Projector, "IP55", W(10, 5, 2.5), 158, 19000, 90, L(360, 360, 360, 235, 115, 62, 50), null,
                "file of 10 June 2025", "1753098101-ecler-eprs10ti-data-sheet.pdf"),
            Ecler("ePRS20Ti", "Sound projector, plastic, 20 W", Projector, "IP55", W(20, 10, 5), 170, 19000, 96, L(360, 360, 360, 151, 82, 38, 165), null,
                "file of 10 June 2025", "1753097844-ecler-eprs20ti-data-sheet.pdf"),
            // columns
            Ecler("eCS803", "Column loudspeaker, aluminium, 30 W (80 W at 8 Ω)", Column, "IP44", W(30, 20, 10, 5), 170, 20000, 95, At1k(195), At1k(34),
                "file of 21 February 2025", "1740395510-ecler-ecs803-data-sheet.pdf", Widest),
            Ecler("LABI1-C100i", "Column loudspeaker, two-way, 8 Ω, 300 W", Column, "IP54 (with LABI1-ODCNX)", W(300), 150, 20000, 96, At1k(100), At1k(15),
                "file of 16 July 2025", "1752733108-ecler-labi1-c100i-data-sheet.pdf", "The vertical angle is 15° ± 5°. The sheet does not say at which frequency the angles hold, so they are used for every band. " + Unsaid),
            Ecler("MIA-81", "Column loudspeaker, small, 16 or 64 Ω, 40 W", Column, "IP44", W(40), 175, 20000, 98, L(360, 360, 360, 235, 225, 150, 220), At1k(58),
                "file of 3 June 2025", "1748951036-ecler-mia-81-data-sheet.pdf", WidestVertical),
            Ecler("MIA-82", "Column loudspeaker, 160 W (150 W at low impedance)", Column, "IP44", W(160), 165, 20000, 105, L(360, 360, 360, 165, 145, 105, 57), At1k(41),
                "file of 3 June 2025", "1748953393-ecler-mia-82-data-sheet.pdf", WidestVertical),
            // point sources
            Ecler("ARQIS108i+", "Cabinet loudspeaker, two-way, 8 inch, 8 Ω, 200 W", Point, "IP31", W(200), 69, 20000, 90, At1k(150), At1k(130),
                "file of 23 December 2026", "1798108034-ecler-arqis108i-data-sheet.pdf", "The angle is the mean over 1 to 8 kHz. " + HalfSpace + Unsaid),
            Ecler("ARQIS110i", "Cabinet loudspeaker, two-way, 10 inch, 8 Ω, 300 W", Point, "IP31", W(300), 70, 19000, 94, L(360, 360, 147, 111, 135, 58, 74), L(360, 282, 155, 111, 109, 48, 60),
                "file of 22 July 2025", "1753193916-ecler-arqis110i-data-sheet.pdf"),
            Ecler("ARQIS112i", "Cabinet loudspeaker, two-way, 12 inch, 8 Ω, 500 W", Point, "IP31", W(500), 70, 19000, 96, L(360, 223, 135, 119, 91, 70, 74), L(360, 284, 149, 109, 38, 62, 44),
                "file of 22 July 2025", "1753194057-ecler-arqis112i-data-sheet.pdf"),
            Ecler("ARQIS205i", "Cabinet loudspeaker, two-way, 2 × 5 inch, 8 Ω, 140 W", Point, "IP31", W(140), 78, 20000, 90, L(360, 360, 223, 151, 135, 78, 46), L(360, 360, 95, 42, 30, 74, 62),
                "file of 22 July 2025", "1753194195-ecler-arqis205i-data-sheet.pdf"),
            Ecler("ARQIS208i", "Cabinet loudspeaker, two-way, 2 × 8 inch, 8 Ω, 300 W", Point, "IP31", W(300), 73, 20000, 94, L(360, 360, 211, 131, 111, 99, 50), L(360, 163, 70, 30, 22, 95, 62),
                "file of 22 July 2025", "1753194330-ecler-arqis208i-data-sheet.pdf"),
            Ecler("ARQIS208i+", "Cabinet loudspeaker, two-way, 2 × 8 inch, 8 Ω, 400 W", Point, "IP31", W(400), 67, 19000, 93, At1k(110), At1k(150),
                "file of 23 December 2026", "1798107822-ecler-arqis208i-data-sheet.pdf", "The angle is the mean over 1 to 8 kHz. " + HalfSpace + Unsaid),
            Ecler("eCMP12", "Weather-resistant loudspeaker for music, coaxial, 12 inch, 200 W (300 W at 8 Ω)", Point, "IP56", W(200, 100, 50), 91, 20000, 100, L(360, 360, 123, 70, 107, 70, 62), null,
                "file of 10 December 2026", "1797234084-ecler-ecmp12-data-sheet.pdf"),
            Ecler("eCMP8", "Weather-resistant loudspeaker for music, coaxial, 8 inch, 150 W, also at 8 Ω", Point, "IP56", W(150, 75, 37.5), 87, 20000, 97, L(360, 360, 167, 86, 78, 135, 78), null,
                "file of 10 December 2026", "1797234053-ecler-ecmp8-data-sheet.pdf"),
            // horns
            Ecler("ePHS30Ti", "Horn loudspeaker, plastic, 30 W, also at 8 Ω", HornKind, "IP66", W(30, 15, 7.5, 3.75), 300, 10000, 104, L(360, 360, 360, 107, 50, 26, 18), null,
                "file of 10 June 2025", "1753096881-ecler-ephs30ti-data-sheet.pdf"),
            // garden
            Ecler("eRK108", "Garden loudspeaker, two-way, 8 inch, 15 W", Garden, "IP65", W(15), 35, 20000, 89, L(360, 360, 193, 131, 69, 36, 109), L(360, 360, 185, 124, 73, 40, 69),
                "file of 21 February 2025", "1740398675-ecler-erk108-data-sheet.pdf"),
            Ecler("IG108i", "Garden loudspeaker, round, 8 inch, 80 W (100 W at 8 Ω)", Garden, "IP65", W(80, 40, 20, 10), 61, 20000, 92, At1k(360), null,
                "file of 19 May 2026", "1791199193-ecler-ig108i-data-sheet.pdf", "The sheet gives 360° all round horizontally and no vertical angle. " + HalfSpace + Unsaid),
            Ecler("ZEN-15", "Garden loudspeaker, coaxial, 5.25 inch, 60 W (70 W at 8 Ω)", Garden, "IP65", W(60), 70, 20000, 84, L(360, 360, 250, 105, 191, 135, 155), At1k(150),
                "file of 26 November 2024", "1732621436-ecler-zen-15-data-sheet.pdf", WidestVertical)
        };
    }
}
