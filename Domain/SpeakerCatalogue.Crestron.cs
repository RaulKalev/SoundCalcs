namespace SoundCalcs.Domain
{
    public static partial class SpeakerCatalogue
    {
        // The loudspeakers of https://www.crestron.com/Products/Catalog/Audio-Video-and-USB/Audio that could be found on 25 December 2026: the
        // catalogue page loads its list by script, so one may be missing. Without subwoofers, the sound bar and what is marked
        // discontinued (Essence, Excite, AIR SR, Ultimate IC6). The angles are nominal cones.

        const string CrestronSite = "https://www.crestron.com/";

        const string NoWatt = "The page gives the sensitivity at 1 m without naming the power: it is taken as that for 1 W. ";

        static string Narrower(int speech, int music) => $"The sheet gives {speech}° for speech and {music}° for music: the narrower one is used. ";

        static SpeakerLibraryEntry Crestron(string model, string description, SpeakerKind kind, string protection, double[] power, double? low, double? high, double level,
            double?[] horizontal, double?[] vertical, string date, string address, string note = "", SpeakerMounting? mounting = null, string codes = "") =>
            New("Crestron", model, description, kind, protection, power, low, high, level, horizontal, vertical, SheetOrPage(date), Address(CrestronSite, address), note, mounting, codes);

        static SpeakerLibraryEntry[] CrestronSpeakers() => new[]
        {
            // recessed
            Crestron("SAROS IC4T", "Ceiling loudspeaker, two-way, 4 inch, 30 W (also at 8 Ω, 100 W programme)", Recessed, "", W(30, 15, 7.5, 3.75), 45, 20000, 85, At1k(110), null,
                "10 April 2024", "getmedia/5d5565a4-9792-4573-b899-e04d4676fdc8/ss_SAROS_IC4T-W", Nominal + Unsaid),
            Crestron("SAROS IC6T", "Ceiling loudspeaker, two-way, 6.5 inch, 60 W (also at 8 Ω, 125 W programme)", Recessed, "", W(60, 30, 15, 7.5), 40, 20000, 88.5, At1k(100), null,
                "24 October 2016", "getmedia/6b81653e-2e72-4644-866b-cd9571c68247/ss_saros_ic6t", Nominal + Unsaid),
            Crestron("SAROS IC8T", "Ceiling loudspeaker, two-way, 8 inch, 60 W (also at 8 Ω, 150 W programme)", Recessed, "", W(60, 30, 15, 7.5), 40, 20000, 90.5, At1k(95), null,
                "10 April 2024", "getmedia/82a9d665-2a70-4e6f-8b89-51d0ae9dbfcb/ss_SAROS-IC8T-W", Nominal + Unsaid),
            Crestron("SAROS IC6LPT", "Ceiling loudspeaker, low profile, 6.5 inch, 60 W (also at 8 Ω, 50 W programme)", Recessed, "", W(60, 30, 15, 7.5), 55, 20000, 88, At1k(95), null,
                "16 October 2019", "getmedia/8e817df1-8126-4c85-ac26-727a30096b9e/ss_saros_ic6lpt", Nominal + Unsaid),
            Crestron("SAROS IC8LPT", "Ceiling loudspeaker, low profile, 8 inch, 60 W (also at 8 Ω, 50 W programme)", Recessed, "", W(60, 30, 15, 7.5), 55, 20000, 90, At1k(95), null,
                "11 November 2017", "getmedia/e98b17da-006d-4b18-8c2c-470f4e4a1000/ss_saros_ic8lpt", Nominal + Unsaid),
            Crestron("SAROS ICE6T", "Ceiling loudspeaker, 6.5 inch, 30 W (also at 8 Ω, 60 W programme)", Recessed, "", W(30, 15, 7.5), 60, 20000, 89, At1k(95), null,
                "30 January 2015", "getmedia/ee061a69-c2d8-486b-b25e-6df348803fc5/ss_saros_ice6t_1", Nominal + Unsaid),
            Crestron("SAROS ICI6T", "Ceiling loudspeaker, 6.5 inch, 30 W (also at 8 Ω, 50 W programme)", Recessed, "", W(30, 15, 7.5), 65, 20000, 91, At1k(110), null,
                "27 November 2024", "getmedia/f030cc31-12f8-4275-bda9-3b3b367c6a7d/ss_saros_ici6t_1", Nominal + Unsaid),
            Crestron("SAROS IC6ULPT", "Ceiling loudspeaker, ultra-low profile, 6.5 inch, 30 W (also at 8 Ω, 35 W programme)", Recessed, "IPX5", W(30, 15, 7.5), 100, 20000, 85, At1k(140), null,
                Page, "Products/Catalog/Audio-Video-and-USB/Audio/In-Ceiling-Speakers/SAROS-IC6ULPT-W-T-EACH", Narrower(150, 140) + Nominal + Unsaid, codes: "SAROS IC6ULPT-W-T-EACH"),
            Crestron("SAROS IC6VLPT", "Ceiling loudspeaker, very low profile, 6.5 inch, 60 W (also at 8 Ω, 50 W programme)", Recessed, "", W(60, 30, 15, 7.5), 55, 20000, 88, At1k(75), null,
                Page, "Products/Catalog/Audio-Video-and-USB/Audio/In-Ceiling-Speakers/SAROS-IC6VLPT-W-T-EACH", Narrower(85, 75) + Nominal + Unsaid, codes: "SAROS IC6VLPT-W-T-EACH"),
            Crestron("SAROS IC4P", "Ceiling loudspeaker, flat, 4 inch, 25 W", Recessed, "", W(25), 90, 30000, 86, At1k(140), null,
                Page, "Products/Catalog/Audio-Video-and-USB/Audio/In-Ceiling-Speakers/SAROS-IC4P-W", Narrower(170, 140) + Nominal + Unsaid, codes: "SAROS IC4P-W"),
            Crestron("REFERENCE IC6", "Ceiling loudspeaker for homes, two-way, 6.5 inch, 8 Ω, 100 W programme", Recessed, "", W(50), 41, 20000, 87, null, null,
                Page, "Products/Audio/Speakers-Residential/In-Ceiling-Speakers/REFERENCE-IC6-W-T-EACH", Programme(100) + Unsaid, codes: "REFERENCE IC6-W-T-EACH"),
            Crestron("REFERENCE IC8", "Ceiling loudspeaker for homes, two-way, 8 inch, 8 Ω, 100 W programme", Recessed, "", W(50), 39, 20000, 87, null, null,
                "30 October 2023", "getmedia/c7e01790-7726-4bb9-8f57-064c9907457d/ss_REFERENCE_IC8%E2%80%91W%E2%80%91T%E2%80%91EACH", Programme(100) + Unsaid, codes: "REFERENCE IC8-W-T-EACH"),
            Crestron("ULTIMATE IC6-AW", "Ceiling loudspeaker for homes, two-way, weather-resistant, 6.5 inch, 8 Ω, 150 W programme", Recessed, "IP66", W(75), 45, 30000, 86, null, null,
                "3 November 2025", "getmedia/114a8030-f6d5-461e-8e42-d1176f6735c9/ss_ULTIMATE_IC6%E2%80%91AW-W%E2%80%91T%E2%80%91EACH", Programme(150) + Unsaid, codes: "ULTIMATE IC6-AW-W-T-EACH"),
            Crestron("ULTIMATE IC8-AW", "Ceiling loudspeaker for homes, two-way, weather-resistant, 8 inch, 8 Ω, 150 W programme", Recessed, "IP66", W(75), 35, 30000, 86, null, null,
                Page, "Products/Audio/Speakers-Residential/In-Ceiling-Speakers/ULTIMATE-IC8-AW-W-T-EACH", Programme(150) + Unsaid, codes: "ULTIMATE IC8-AW-W-T-EACH"),
            Crestron("ULTIMATE IC8-DT-AW", "Ceiling loudspeaker for homes, two-way, two tweeters for stereo, weather-resistant, 8 inch, 8 Ω, 150 W programme", Recessed, "IP66", W(75), 35, 30000, 86, null, null,
                Page, "Products/Audio/Speakers-Residential/In-Ceiling-Speakers/ULTIMATE-IC8-DT-AW-W-T-EACH", Programme(150) + Unsaid, codes: "ULTIMATE IC8-DT-AW-W-T-EACH"),
            Crestron("REFERENCE IW4X8", "Wall loudspeaker for homes, recessed, 8 Ω, 100 W programme", Recessed, "", W(50), 45, 20000, 86, null, null,
                Page, "Products/Catalog/Audio-Video-and-USB/Audio/In-Wall-Speakers/REFERENCE-IW4X8-W-T-EACH", Programme(100) + Unsaid, mounting: Wall, codes: "REFERENCE IW4X8-W-T-EACH"),
            Crestron("ULTIMATE IWLCR62", "Wall loudspeaker for homes, recessed, 8 Ω, 150 W programme", Recessed, "", W(75), 35, 30000, 86, null, null,
                Page, "Products/Catalog/Audio-Video-and-USB/Audio/In-Wall-Speakers/ULTIMATE-IWLCR62-W-T-EACH", Programme(150) + Unsaid, mounting: Wall, codes: "ULTIMATE IWLCR62-W-T-EACH"),
            // surface-mounted
            Crestron("SAROS SR4T", "Surface-mounted loudspeaker, two-way, 4 inch, 30 W (also at 8 Ω, 100 W programme)", Surface, "IPX4", W(30, 15, 7.5, 3.75), 80, 18000, 89.5, null, null,
                "25 October 2016", "getmedia/29a20516-e808-4b3c-bdc2-7a20de4c59a7/ss_saros_sr4t_1", Unsaid),
            Crestron("SAROS SR6T", "Surface-mounted loudspeaker, two-way, 6.5 inch, 60 W (also at 8 Ω, 150 W programme)", Surface, "IPX4", W(60, 30, 15, 7.5), 70, 18000, 90, null, null,
                "25 October 2016", "getmedia/404f9b8a-34ae-4693-a0fa-bcf22e272807/ss_saros_sr6t_1", Unsaid),
            Crestron("SAROS SR8T", "Surface-mounted loudspeaker, two-way, 8 inch, 60 W (also at 8 Ω, 200 W programme)", Surface, "IPX4", W(60, 30, 15, 7.5), 60, 18000, 91.5, null, null,
                "25 October 2016", "getmedia/7650dbe4-bf9b-4bf2-9045-f97dc2e8b477/ss_saros_sr8t_1", Unsaid),
            Crestron("SAROS SMT6T-AW", "Surface-mounted loudspeaker, two-way, weather-resistant, 6.5 inch, 60 W (also at 8 Ω, 110 W programme)", Surface, "IPX6", W(60, 30, 15, 7.5), 45, 20000, 92, At1k(120), null,
                Page, "Products/Catalog/Audio-Video-and-USB/Audio/Surface-Mount-Speakers/SAROS-SMT6T-AW-W-T-EACH", NoWatt + Narrower(125, 120) + Nominal + Unsaid, codes: "SAROS SMT6T-AW-W-T-EACH"),
            Crestron("SAROS SMT8T-AW", "Surface-mounted loudspeaker, two-way, weather-resistant, 8 inch, 80 W (also at 8 Ω, 160 W programme)", Surface, "IPX6", W(80, 40, 20, 10), 42, 20000, 92, At1k(110), null,
                Page, "Products/Catalog/Audio-Video-and-USB/Audio/Surface-Mount-Speakers/SAROS-SMT8T-AW-B-T-EACH", NoWatt + Narrower(115, 110) + Nominal + Unsaid, codes: "SAROS SMT8T-AW-B-T-EACH"),
            // pendant
            Crestron("SAROS PD4T", "Pendant loudspeaker, two-way, 4 inch, 30 W (also at 8 Ω, 100 W programme)", Pendant, "IPX4", W(30, 15, 7.5, 3.75), 45, 20000, 85, At1k(110), null,
                "2 December 2024", "getmedia/dba258de-4abd-4e49-bd30-6f1909147ccc/ss_saros_pd4t_1", Nominal + Unsaid, codes: "SAROS PD4T-B-T-EACH, SAROS PD4T-W-T-EACH"),
            Crestron("SAROS PD6T", "Pendant loudspeaker, two-way, 6.5 inch, 60 W (also at 8 Ω, 125 W programme)", Pendant, "IPX4", W(60, 30, 15, 7.5), 40, 20000, 88.5, At1k(100), null,
                "2 December 2024", "getmedia/698b3ac6-a8a7-4e3b-8e23-af636cb1ec17/ss_saros_pd6t", Nominal + Unsaid),
            Crestron("SAROS PD8T", "Pendant loudspeaker, two-way, 8 inch, 60 W (also at 8 Ω, 150 W programme)", Pendant, "IPX4", W(60, 30, 15, 7.5), 40, 20000, 90.5, At1k(95), null,
                "6 May 2016", "getmedia/2f8367ef-c5f1-4479-a095-bf0a69c80081/ss_saros_pd8t_1", Nominal + Unsaid),
            // garden
            Crestron("AIR LS4T", "Garden loudspeaker, two-way, 4 inch, 7.5 W (also at 8 Ω, 50 W programme)", Garden, "IPX4", W(7.5), 90, 20000, 85, At1k(120), null,
                "29 March 2015", "getmedia/4124c30c-1f6d-4d36-9ca9-ea02258d7f68/ss_air_ls4t_1", Nominal + Unsaid, codes: "AIR LS4T-BRZ-T"),
            Crestron("AIR LS6T", "Garden loudspeaker, two-way, 6.5 inch, 7.5 W (also at 8 Ω, 75 W programme)", Garden, "IPX4", W(7.5), 80, 20000, 85, At1k(105), null,
                "29 March 2015", "getmedia/6c15aeef-ee82-492a-8c68-5d0a06744951/ss_air_ls6t_1", Nominal + Unsaid, codes: "AIR LS6T-BRZ-T"),
            Crestron("ULTIMATE OD6T", "Garden loudspeaker, two-way, 5.25 inch, 150 W (also at 8 Ω, 150 W programme)", Garden, "IP65", W(150), 95, 25000, 86, At1k(110), At1k(75),
                Page, "Products/Audio/Speakers-Residential/Landscape-Speakers/ULTIMATE-OD6T-BRZ-T-EACH", Nominal + Unsaid, codes: "ULTIMATE OD6T-BRZ-T-EACH")
        };
    }
}
