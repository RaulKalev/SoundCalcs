namespace SoundCalcs.Domain
{
    public static partial class SpeakerCatalogue
    {
        // The list is https://www.axis.com/products/network-speakers as of 25 December 2026. All have their own amplifier: the sheets give the
        // highest level, which stands here, and the amplifier's power.

        const string AxisSheets = "https://www.axis.com/dam/public/";

        /// <param name="highest">The sheet's "max sound pressure level"; the level for 1 W is calculated from it.</param>
        static SpeakerLibraryEntry Axis(string model, string description, SpeakerKind kind, string protection, double[] power, double? low, double? high, double highest,
            double?[] horizontal, double?[] vertical, string version, string file, string note = "", SpeakerMounting? mounting = null, string codes = "") =>
            New("Axis", model, description, kind, protection, power, low, high, OfOneWatt(highest, power[0]), horizontal, vertical, "data sheet " + version, Address(AxisSheets, file),
                $"It has its own amplifier: the sheet gives no level for 1 W but the highest one, {highest:0} dB with {power[0]:0} W. The level for 1 W is calculated from it. " + note, mounting, codes);

        static SpeakerLibraryEntry[] AxisSpeakers() => new[]
        {
            // recessed
            Axis("C1210-E", "Network ceiling loudspeaker, coaxial, 7 W", Recessed, "IP44 (IP40 above the ceiling)", W(7), 40, 20000, 96, At1k(130), null,
                "M26.2, September 2026", "69/79/ea/datasheet-axis-c1210-e-network-ceiling-speaker-en-US-555393.pdf", Nominal, codes: "AXIS C1210-E"),
            Axis("C1211-E", "Network ceiling loudspeaker, flat, coaxial, 7 W", Recessed, "IP44 (IP40 above the ceiling)", W(7), 40, 16000, 93, At1k(130), null,
                "M26.2, September 2026", "c8/05/49/datasheet-axis-c1211-e-network-ceiling-speaker-en-US-555392.pdf", Nominal, codes: "AXIS C1211-E"),
            // surface-mounted
            Axis("C1110-E", "Network cabinet loudspeaker, 7 W", Surface, "IP44", W(7), 60, 20000, 96, At1k(140), At1k(90),
                "M15.2, September 2026", "66/f1/6c/datasheet-axis-c1110-e-network-cabinet-speaker-en-US-555378.pdf", Nominal, codes: "AXIS C1110-E"),
            Axis("C1111-E", "Network cabinet loudspeaker, weather-resistant, 7 W", Surface, "IP55", W(7), 120, 20000, 93, At1k(120), At1k(130),
                "M16.2, September 2026", "40/ff/9f/datasheet-axis-c1111-e-network-cabinet-speaker-en-US-555379.pdf", Nominal, codes: "AXIS C1111-E"),
            Axis("C1410 Mk II", "Network loudspeaker, small, with a motion sensor, 7 W", Surface, "IP40", W(7), 100, 20000, 90, At1k(145), null,
                "M13.2, September 2026", "0b/01/9d/datasheet-axis-c1410-mk-ii-network-mini-speaker-en-US-555374.pdf", Nominal, codes: "AXIS C1410 Mk II"),
            Axis("C1710", "Network loudspeaker with a display and a strobe, 20 W", Surface, "IP40", W(20), 85, 20000, 110, At1k(120), null,
                "M12.2, September 2026", "b7/33/14/datasheet-axis-c1710-network-display-speaker-en-US-555335.pdf", "With PoE class 4 the highest level is 103 dB instead of 110 dB. " + Nominal, mounting: Wall, codes: "AXIS C1710"),
            Axis("C1720", "Network loudspeaker with displays on both sides and a strobe, 20 W", Surface, "IP40", W(20), 180, 15500, 99, At1k(240), At1k(280),
                "M14.2, September 2026", "bb/a0/4b/datasheet-axis-c1720-network-display-speaker-en-US-555334.pdf", "With PoE class 4 the highest level is 91 dB instead of 99 dB. " + Nominal, mounting: Wall, codes: "AXIS C1720"),
            Axis("D4200-VE", "Network loudspeaker with a strobe, weather-resistant, 7 W", Surface, "IP66", W(7), 365, 14000, 102, At1k(140), null,
                "M9.2, September 2026", "a2/95/db/datasheet-axis-d4200-ve-network-strobe-speaker-en-US-555350.pdf", Nominal, mounting: Wall, codes: "AXIS D4200-VE"),
            // pendant
            Axis("C1510", "Network pendant loudspeaker, 7 W", Pendant, "IP40", W(7), 60, 20000, 96, At1k(130), null,
                "M23.2, September 2026", "a0/b7/73/datasheet-axis-c1510-network-pendant-speaker-en-US-555388.pdf", Nominal, codes: "AXIS C1510"),
            Axis("C1511", "Network pendant loudspeaker, small, 7 W", Pendant, "IP40", W(7), 70, 16000, 93, At1k(130), null,
                "M23.2, September 2026", "7b/8e/95/datasheet-axis-c1511-network-pendant-speaker-en-US-555396.pdf", Nominal, codes: "AXIS C1511"),
            // sound projectors
            Axis("C1610-VE", "Network sound projector, 7 W", Projector, "IP66", W(7), 200, 16000, 106, At2k(130), null,
                "M23.2, September 2026", "b1/dd/09/datasheet-axis-c1610-ve-network-sound-projector-en-US-555385.pdf", codes: "AXIS C1610-VE"),
            // horns
            Axis("C1310-E Mk II", "Network horn loudspeaker, 7 W", HornKind, "IP66", W(7), 280, 12500, 121, At2k(70), At2k(100),
                "M19.2, October 2026", "3b/0f/ad/datasheet-axis-c1310-e-mk-ii-network-horn-speaker-en-US-565874.pdf", "The sheet says \"more than\" that level.", codes: "AXIS C1310-E Mk II"),
            Axis("XC1311", "Network horn loudspeaker for explosion-hazard areas, 7 W", HornKind, "IP66/IP67", W(7), 400, 5500, 110, At1k(54), null,
                "M13.2, September 2026", "e0/6f/c8/datasheet-axis-xc1311-explosion-protected-horn-speaker-en-US-555354.pdf", "The sheet says \"more than\" that level. " + Nominal, codes: "AXIS XC1311")
        };
    }
}
