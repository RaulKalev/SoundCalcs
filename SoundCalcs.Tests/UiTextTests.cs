using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using SoundCalcs.Domain;
using SoundCalcs.Report;
using SoundCalcs.UI.Language;
using Xunit;

namespace SoundCalcs.Tests
{
    // The language is the whole program's: no other test may run while it is Estonian
    [CollectionDefinition("Window language", DisableParallelization = true)]
    public class WindowLanguage { }

    [Collection("Window language")]
    public sealed class UiTextTests : IDisposable
    {
        public UiTextTests() { UiText.Language = UiLanguage.Estonian; }
        public void Dispose() { UiText.Language = UiLanguage.English; }

        // The letters of a text that is still English: words the English texts have and the Estonian ones do not
        private static readonly HashSet<string> EnglishWords = new HashSet<string>(
            Words(EstonianTexts.All.Keys.Concat(EstonianCatalogueTexts.All.Keys)).Except(Words(EstonianTexts.All.Values.Concat(EstonianCatalogueTexts.All.Values))).Except(new[] { "axis", "biamp" }));

        private static IEnumerable<string> Words(IEnumerable<string> texts) =>
            texts.SelectMany(t => Regex.Matches(t, @"[^\W\d_]{3,}").Cast<Match>().Select(m => m.Value.ToLowerInvariant()));

        private static string Leftovers(string english, params string[] names)
        {
            string shown = UiText.T(english);
            foreach (string n in names.Where(n => !string.IsNullOrEmpty(n))) shown = shown.Replace(n, "");
            List<string> left = Words(new[] { shown }).Where(EnglishWords.Contains).Distinct().ToList();
            return left.Count == 0 ? null : $"{string.Join(", ", left)}: {english} → {shown}";
        }

        [Theory]
        [InlineData("Read the walls", "Loe seinad")]
        [InlineData("This model", "See mudel")]
        // Patterns: Estonian counts "1 sein" but "7 seina", and names stay as they are
        [InlineData("1 wall found on Level 1. Its type needs a look.", "Leiti 1 sein (Level 1). Selle tüüp tuleb üle vaadata.")]
        [InlineData("308 walls found on 2.korrus. 14 of the 53 types need a look.", "Leiti 308 seina (2.korrus). Üle tuleb vaadata 14 tüüpi 53-st.")]
        [InlineData("Area 'Office. Room' deleted.", "Ala „Office. Room“ on kustutatud.")]
        [InlineData("Wall used in Room. Type : 6 W now uses Speaker library 5.", "Wall used in Room. Type : 6 W kasutab nüüd andmeid Speaker library 5.")]
        [InlineData("not in “Floor 1”", "alal „Floor 1“ puudub")]
        [InlineData("2 of 4 rooms meet the requirements, 2 in “Floor 1”", "Nõuetele vastab 2 ruumi 4-st, alal „Floor 1“ 2")]
        // Part by part
        [InlineData("16 m² · no speakers", "16 m² · kõlareid pole")]
        [InlineData("16 m² · 1 speaker · Fail in both", "16 m² · 1 kõlar · mõlemas ei vasta")]
        [InlineData("Level 70.0 dBA in both", "Tase 70.0 dBA mõlemas")]
        [InlineData("STI 0.48 → 0.44, needs ≥ 0.50", "STI 0.48 → 0.44, vaja ≥ 0.50")]
        [InlineData("1 speaker moved, 1 added, 2 removed, 1 with another level, coverage or response", "1 kõlar nihutatud, 1 lisatud, 2 eemaldatud, 1 teise taseme, kattenurga või sagedusvastusega")]
        [InlineData("No real change: Room 2. Without speakers: Room 4.", "Olulise muutuseta: Ruum 2. Ilma kõlariteta: Ruum 4.")]
        [InlineData("Speech clarity (STI) from 0.50, even within 6 dB, level from 65 dBA, 10 dB above noise. The worst 10 % of the points are left out.",
            "Kõne selgus (STI) alates 0.50, ühtlane 6 dB piires, tase alates 65 dBA, 10 dB üle müra. Halvimad 10 % punktidest jäävad välja.")]
        [InlineData("1 room echoes too long for clear speech. That comes from what the floor and the ceiling are made of: check it on the Room page.",
            "1 ruum kajab selge kõne jaoks liiga kaua. See sõltub põranda ja lae materjalist: kontrolli seda lehel Ruum.")]
        [InlineData("Has to be met at every listening point, and so do variation ≤ 6 dB and above noise ≥ 10 dB.", "Peab olema täidetud igas arvutuspunktis, samuti hajuvus ≤ 6 dB ja üle müra ≥ 10 dB.")]
        [InlineData("Pair of wall loudspeakers with a built-in amplifier and Bluetooth, two-way, 5\u00a0inch, 25\u00a0W each",
            "Sisseehitatud võimendi ja Bluetoothiga seinakõlarite paar, kaheribaline, 5\u00a0tolli, kumbki 25\u00a0W")]
        [InlineData("Ceiling loudspeaker, two-way, 4\u00a0inch, 30\u00a0W (also at 8\u00a0Ω, 100\u00a0W programme)", "Laekõlar, kaheribaline, 4\u00a0tolli, 30\u00a0W (ka takistusel 8\u00a0Ω, 100\u00a0W programmivõimsus)")]
        [InlineData("Ceiling cone, measured coverage, 101.3 dB at 1 m (6 W)", "Laekõlari koonus, mõõdetud kattenurk, 101.3 dB 1 m kaugusel (6 W)")]
        // The time of a calculation
        [InlineData("Calculated 25 Dec 18:37, quick preview", "Arvutatud 25. dets 18:37, kiire eelvaade")]
        [InlineData("2 areas loaded from the model (stored 3 May 2026 09:05 by Mari).", "Mudelist laaditi 2 ala (salvestas Mari, 3. mai 2026 09:05).")]
        // The report's own words
        [InlineData("STI at every point: 0.42, target ≥ 0.50", "STI igas punktis: 0.42, nõue ≥ 0.50")]
        // What nobody translated stays
        [InlineData("glass", "klaas")]
        [InlineData("Plasterboard / gypsum 75 %, glass 25 %", "Kipsplaat 75 %, klaas 25 %")]
        [InlineData("Acoustic ceiling tiles 60 %, as chosen above 40 % (model)", "Akustiline ripplagi 60 %, nagu ülal valitud 40 % (mudel)")]
        [InlineData("Concrete or plaster 86 %, wood slats on mineral wool 14 % (model)", "Betoon või krohv 86 %, puitliistud mineraalvilla ees 14 % (mudel)")]
        [InlineData("As chosen above 57 %, concrete or plaster 43 % (model)", "Nagu ülal valitud 57 %, betoon või krohv 43 % (mudel)")]
        [InlineData("wood wool boards", "TEP-plaat")]
        [InlineData("the Revit room's ceiling finish", "Reviti ruumi laeviimistlus")]
        [InlineData("Height: from the model.\nMaterial: Concrete, glass.", "Kõrgus: from the model.\nMaterjal: Concrete, glass.")]
        [InlineData("Height: not found in the model and no ceiling speaker: 3 m is assumed.\nMaterial: VL-05.", "Kõrgus: mudelist ei leitud ja laekõlarit pole: eeldatakse 3 m.\nMaterjal: VL-05.")]
        [InlineData("5 types", "5 tüüpi")]
        [InlineData("'Speaker' is placed on a wall, and the model has none at the height where a speaker goes (1.5, 2.0 m). Choose a family that stands on a level.", "„Speaker“ paigutatakse seinale, aga mudelis pole kõlari kõrgusel seina (1.5, 2.0 m). Vali perekond, mis paigutatakse korrusele (Level).")]
        [InlineData("Placed 25 %", "Placed 25 %")]
        [InlineData("1 speaker placed in Revit, in a ceiling tile. 2 old ones deleted. One Undo in Revit takes everything back.", "Revitisse paigutati 1 kõlar laeplaadi keskele. Kustutati 2 vana. Üks Undo Revitis võtab kõik tagasi.")]
        [InlineData("'Speaker wall' goes into a ceiling, but this layout is on the walls. Choose another family.", "„Speaker wall“ käib lae sisse, aga see paigutus on seintel. Vali teine perekond.")]
        [InlineData("Something nobody translated", "Something nobody translated")]
        [InlineData("Bosch LBC3086/41", "Bosch LBC3086/41")]
        [InlineData("12.5 dB", "12.5 dB")]
        [InlineData("", "")]
        public void TranslatesWholeTextsPatternsAndParts(string english, string estonian) => Assert.Equal(estonian, UiText.T(english));

        [Fact]
        public void EnglishStaysAsItIs()
        {
            UiText.Language = UiLanguage.English;
            Assert.Equal("Read the walls", UiText.T("Read the walls"));
            Assert.Equal("Go to Model", UiText.T("Go to {0}", "Model"));
            Assert.Equal("Room 3", PlanFigureBuilder.RoomDisplayName("Boundary – Room 3 (open)", UiText.ReportWords));
        }

        [Fact]
        public void ValuesOfAPatternAreTranslatedButNotNames()
        {
            Assert.Equal("Ava leht Mudel", UiText.T("Go to {0}", "Model"));
            Assert.Equal("Kõrgus: Wall", UiText.T("Height of {0}", "Wall"));
        }

        /// <summary>The rooms the walls make are numbered in the window's and the report's language; a room from Revit keeps its name.</summary>
        [Theory]
        [InlineData("Boundary – Room 3 (enclosed)", "Ruum 3")]
        [InlineData("Boundary (open)", "Kogu ala")]
        [InlineData("Room 3", "Ruum 3")]
        [InlineData("Whole area", "Kogu ala")]
        [InlineData("Boundary – Open area", "Avatud ala")]
        [InlineData("Boundary – Speakers (enclosed)", "Speakers")]
        [InlineData("Room 3 old", "Room 3 old")]
        public void RoomNames(string name, string shown)
        {
            Assert.Equal(shown, PlanFigureBuilder.RoomDisplayName(name, UiText.ReportWords));
            Assert.Equal(shown, PlanFigureBuilder.RoomDisplayName(name, new ReportText(ReportLanguage.Estonian)));
        }

        [Fact]
        public void LanguageOfTheFirstTimeIsTheComputers()
        {
            CultureInfo et = CultureInfo.GetCultureInfo("et-EE"), en = CultureInfo.GetCultureInfo("en-GB"), fi = CultureInfo.GetCultureInfo("fi-FI");
            Assert.Equal(UiLanguage.Estonian, UiText.Chosen(null, et, en));
            Assert.Equal(UiLanguage.Estonian, UiText.Chosen("", en, et));
            Assert.Equal(UiLanguage.English, UiText.Chosen(null, en, fi));
            Assert.Equal(UiLanguage.English, UiText.Chosen(UiText.Code(UiLanguage.English), et, et));       // the user's choice counts more
            Assert.Equal(UiLanguage.Estonian, UiText.Chosen(UiText.Code(UiLanguage.Estonian), en, en));
            Assert.Equal(UiLanguage.English, UiText.FromCode("xx"));
        }

        [Fact]
        public void EveryTranslationCanBeFormatted()
        {
            object[] values = Enumerable.Repeat((object)"x", 12).ToArray();
            foreach (KeyValuePair<string, string> e in EstonianTexts.All.Concat(EstonianCatalogueTexts.All))
            {
                Assert.False(string.IsNullOrWhiteSpace(e.Value), e.Key);
                Assert.DoesNotContain("{", string.Format(e.Value, values));
            }
        }

        /// <summary>A speaker is found by the words the window shows as well as by the English ones.</summary>
        [Fact]
        public void SpeakersAreFoundInBothLanguages()
        {
            List<SpeakerLibraryItem> all = SpeakerCatalogue.All.Select(e => new SpeakerLibraryItem(e, UiText.T)).ToList();
            int english = all.Count(i => i.Matches("horn", "")), estonian = all.Count(i => i.Matches("ruupor", ""));
            Assert.True(english > 10 && estonian >= english, $"{english} / {estonian}");
        }

        [Fact]
        public void AreaNamesInTheUsersWords()
        {
            var p = new SoundCalcsProject();
            p.Areas.Add(new AnalysisArea { Name = p.NextAreaName(UiText.T("Area")) });
            Assert.Equal("Ala 1", p.Areas[0].Name);
            Assert.Equal("Ala 2", p.NextAreaName(UiText.T("Area")));
            Assert.Equal("Ala 1 (koopia)", p.CopyAreaName("Ala 1", UiText.T("copy")));
            Assert.Equal("Ala 1 (soovitatud)", p.SuggestedAreaName("Ala 1 (suggested)", UiText.T("suggested")));
        }

        [Fact]
        public void EveryTextOfTheBuiltInSpeakersIsTranslated()
        {
            var problems = SpeakerCatalogue.All.SelectMany(e => new[] { e.Sheet.Description, e.Sheet.Note, e.Sheet.En54OnlyWith, e.Sheet.Source })
                .Where(t => !string.IsNullOrWhiteSpace(t)).Distinct().Select(t => Leftovers(t)).Where(p => p != null).ToList();
            Assert.True(problems.Count == 0, problems.Count + "\n" + string.Join("\n", problems));
        }

        /// <summary>The list, the filters and the data sheet card, which put together texts of their own.</summary>
        [Fact]
        public void EverythingTheLibraryShowsOfThemIsTranslated()
        {
            var shown = new HashSet<string>();
            foreach (SpeakerLibraryItem i in SpeakerCatalogue.All.Select(e => new SpeakerLibraryItem(e)))
            {
                shown.UnionWith(new[] { i.Description, i.AnglesText, i.MountingText, i.KindText, i.OriginText, i.BandsText, i.Source, i.Remarks });
                shown.UnionWith(i.Bands.Select(b => b.Name));
                shown.UnionWith(i.Values.SelectMany(v => v.Key == "Also" || v.Key == "Product code" ? new[] { v.Key } : new[] { v.Key, v.Value }));
            }
            var problems = shown.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => Leftovers(t)).Where(p => p != null).ToList();
            Assert.True(problems.Count == 0, problems.Count + "\n" + string.Join("\n", problems.Take(60)));
        }
    }
}
