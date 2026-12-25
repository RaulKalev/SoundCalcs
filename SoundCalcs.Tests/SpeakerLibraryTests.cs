using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using SoundCalcs.Compute;
using SoundCalcs.Domain;
using SoundCalcs.IO;
using SoundCalcs.Report;
using SoundCalcs.UI.ViewModels;
using Xunit;

namespace SoundCalcs.Tests
{
    /// <summary>The speaker library: the products that come with it, data sheets, and what reaches the calculation.</summary>
    [Collection("Speaker library file")]     // SpeakerLibraryStore.FilePath is shared
    public class SpeakerLibraryTests
    {
        static SpeakerLibraryEntry Product(string model) => SpeakerCatalogue.All.Single(e => e.Model == model);

        static SpeakerLibraryEntry Named(string name) => SpeakerCatalogue.All.Single(e => e.Name == name);

        public static IEnumerable<object[]> Names() => SpeakerCatalogue.All.Select(e => new object[] { e.Name });

        static double Energy(IEnumerable<double> db) => 10 * Math.Log10(db.Sum(l => Math.Pow(10, l / 10)));

        // ------------------------------------------------------------------ the products that come with SoundCalcs

        [Theory]
        [MemberData(nameof(Names))]
        public void Product_NamesItsSheetAndHasData(string name)
        {
            SpeakerLibraryEntry e = Named(name);
            SpeakerSheet s = e.Sheet;
            Assert.True(e.IsBuiltIn);
            Assert.Equal(e.Manufacturer + " " + e.Model, name);
            // The version and date of the sheet, or the day its page was read
            Assert.Matches(e.Manufacturer == "Bosch" ? @"^Bosch data sheet V\d+, \d{1,2} \w+ 20\d\d$" : e.Manufacturer == "Axis" ? @"^Axis data sheet M\d+\.\d, \w+ 20\d\d$"
                : "^" + e.Manufacturer + @" (data sheet, (file of )?(\d{1,2} )?[A-Z]\w+ 20\d\d|product page, read \d{1,2} \w+ 20\d\d)$", s.Source);
            Assert.StartsWith("https://", s.SourceUrl);
            Assert.True(System.Uri.IsWellFormedUriString(s.SourceUrl, System.UriKind.Absolute));
            Assert.NotEqual(SpeakerMounting.Unknown, s.Mounting);
            Assert.True(s.RatedPowerW > 0 && !(s.MaxPowerW < s.RatedPowerW));
            Assert.True(s.TapsW == null || s.TapsW[0] == s.RatedPowerW && s.TapsW.SequenceEqual(s.TapsW.OrderByDescending(t => t)));
            if (s.LowHz != null || s.HighHz != null) Assert.True(s.LowHz < 1000 && s.HighHz >= 4000);
            else Assert.StartsWith("Biamp W2-2", name);         // their page gives no range
            Assert.NotEqual(SpeakerKind.Unknown, s.Kind);
            Assert.True(s.Protection == "" || ProtectionClass.IsValid(s.Protection));
            Assert.Equal(7, s.OctaveSplDb?.Length ?? 7);
            Assert.True(s.HasOctaveLevels || s.LevelDb != null);
            Assert.Equal(7, s.HorizontalDeg?.Length ?? 7);
            for (int k = 0; k < 7; k++)
            {
                Assert.True(s.OctaveSplDb?[k] == null || s.OctaveSplDb[k] > 45 && s.OctaveSplDb[k] < 115);
                Assert.True(s.HorizontalDeg?[k] == null || s.HorizontalDeg[k] >= 15 && s.HorizontalDeg[k] <= 360);
                Assert.True(s.VerticalDeg?[k] == null || s.VerticalDeg[k] >= 5 && s.VerticalDeg[k] <= 360 || s.VerticalDeg[k] == 0 && s.Note.Contains("0°"));
            }
            // The level the calculation starts from is a loudspeaker's
            Assert.InRange(e.Data.SensitivityDb.Value, 75, 118);
            // Two planes only beside each other
            Assert.True(s.VerticalDeg == null || s.HorizontalDeg != null);
            // Nothing is left to guess silently: a speaker without octave levels says so
            if (!s.HasOctaveLevels) Assert.Contains(s.Assumptions(e.Data), t => t.StartsWith("No levels per octave band"));
            if (!s.HasCoverage) Assert.Contains(s.Assumptions(e.Data), t => t.StartsWith("No opening angles"));
            Assert.DoesNotContain("  ", s.Note);
            Assert.True(e.Codes == null || e.Codes.Length > 0 && e.Codes.All(c => c.Length > 1 && c == c.Trim() && c != e.Model));
            // A column stands on a wall; aimed at the floor it would be calculated with the mean of its angles
            // (a cabinet that hangs either way may have such angles in one band; the user chooses where it hangs)
            if (e.Data.IsColumn && s.Mounting != SpeakerMounting.CeilingOrWall) Assert.Equal(ProfileSourceType.WallMounted, e.Data.ProfileSource);
        }

        [Fact]
        public void Products_HaveNamesOfTheirOwn() =>
            Assert.Equal(SpeakerCatalogue.All.Count, SpeakerCatalogue.All.Select(e => e.Name.ToUpperInvariant()).Distinct().Count());

        // The single 1 kHz number is printed elsewhere on the sheet than the octave table: a mistyped table shows here
        [Theory]
        [MemberData(nameof(Names))]
        public void Product_TableAgreesWithTheLevelAt1k(string name)
        {
            SpeakerSheet s = Named(name).Sheet;
            if (s.HasOctaveLevels) Assert.InRange(s.OctaveSplDb[3].Value - s.Sensitivity1kDb.Value, -2.3, 3.6);
        }

        // Bosch prints the A-weighted total of the table (mean energy of nine octaves, 1 W in each) under it
        [Theory]
        [InlineData("LC1-WC06E8", 89.0, 9)]
        [InlineData("LC1-WM06E8", 86.9, 9)]
        [InlineData("LC1-UM06E8", 88.9, 9)]
        [InlineData("LC1-UM12E8", 88.9, 9)]
        [InlineData("LC1-UM24E8", 90.0, 9)]
        [InlineData("LC3-UC06", 89.1, 9)]
        [InlineData("LC3-UM06-IN", 87.8, 7)]
        [InlineData("LC5-WC06E4", 82.0, 9)]
        [InlineData("LB1-UM06E-1", 89.9, 9)]
        [InlineData("LP1-UC10E-1", 88.2, 9)]
        [InlineData("LH1-10M10E", 95.8, 9)]
        [InlineData("LA1-UM20E-1", 89.7, 9)]
        [InlineData("LA1-UM40E-1", 93.0, 9)]
        [InlineData("LB1-UW12-D1", 89.6, 9)]
        [InlineData("LB1-UM20E-D", 84.1, 9)]
        [InlineData("LB1-UM50E-D", 86.7, 9)]
        [InlineData("LB2-UC15-D1", 86.2, 9)]
        [InlineData("LB2-UC30-D1", 87.7, 9)]
        [InlineData("LB7-UC06V", 89.0, 9)]
        [InlineData("LB7-UC06VR", 89.0, 9)]
        [InlineData("LBC3011/41", 89.3, 9)]
        [InlineData("LBC3094/15", 87.7, 9)]
        [InlineData("LBC3472/00 + LBC3478/00", 100.1, 9)]
        [InlineData("LBC3473/00 + LBC3479/00", 103.5, 9)]
        [InlineData("LBC3474/00 + LBC3479/00", 103.3, 9)]
        [InlineData("LBC3483/00", 103.5, 9)]
        [InlineData("LBC3941/12", 88.0, 9)]
        [InlineData("LC4-UC06E", 86.4, 9)]
        [InlineData("LC4-UC12E", 85.9, 9)]
        [InlineData("LC4-UC24E", 85.6, 9)]
        [InlineData("LHM0606/00", 90.4, 9)]
        [InlineData("LP1-BC10E-1", 83.0, 9)]
        [InlineData("LP1-UC20E-1", 89.4, 9)]
        public void Product_TableAgreesWithItsPrintedTotal(string model, double printed, int octaves)
        {
            double[] a = { -16.1, -8.6, -3.2, 0, 1.2, 1.0, -1.1 };
            double total = Energy(Product(model).Sheet.OctaveSplDb.Select((l, k) => l.Value + a[k])) - 10 * Math.Log10(octaves);
            Assert.InRange(total - printed, -0.7, 0.7);
        }

        // These print only the unweighted total
        [Theory]
        [InlineData("LH2-UC06", 92.7)]
        [InlineData("LH3-UC25XL", 101.2)]
        [InlineData("LH3-UC25XS", 99.1)]
        public void Product_TableAgreesWithItsUnweightedTotal(string model, double printed) =>
            Assert.InRange(Energy(Product(model).Sheet.OctaveSplDb.Select(l => l.Value)) - 10 * Math.Log10(9) - printed, -0.7, 0.7);

        // The sheets of 2024 give octave levels for 1 W over all octaves: their sum is the broadband sensitivity printed beside
        // them (EN 54-24, 1 W, 4 m), so 1 W in each octave is 10·log 7 louder
        [Theory]
        [InlineData("LBC3201/00", 76)]
        [InlineData("LBC3210/00", 81)]
        [InlineData("LBC3018/01", 81)]
        [InlineData("LBC3200/00", 76)]
        [InlineData("LBC3430/03", 79)]
        [InlineData("LBC3432/03", 81)]
        [InlineData("LB7-UC06E", 79)]
        [InlineData("LH2-UC15E", 90)]
        [InlineData("LS1-OC100E-1", 77)]
        public void Product_ConvertedTableAgreesWithTheBroadbandSensitivity(string model, double at4m)
        {
            SpeakerSheet s = Product(model).Sheet;
            // The two are measured apart and differ by up to 2 dB on some sheets; read as 1 W in each octave they would by 8.5
            Assert.InRange(SpeakerSheet.PinkNoiseLevelDb(s.OctaveSplDb).Value - (at4m + 20 * Math.Log10(4)), -0.6, 2.7);
            Assert.Contains(s.Assumptions(Product(model).Data), t => t.Contains("1 W over all octaves"));
        }

        [Theory]
        [MemberData(nameof(Names))]
        public void Product_GivesItsLevelsAndAnglesToTheCalculation(string name)
        {
            SpeakerLibraryEntry e = Named(name);
            SpeakerProfileMapping m = SpeakerLibrary.Apply(e, new SpeakerProfileMapping { TypeKey = "F : T", TapPowerW = 1 });
            ISpeakerDirectivityProvider p = DirectivityProviderFactory.Create(m);

            // 1 W of pink noise puts a seventh of its energy into each octave
            double[] bands = OctaveBands.EnergyFractions(m.SpectrumShapeByBand).Select(f => m.OnAxisSplDb + 10 * Math.Log10(f)).ToArray();
            if (!e.Sheet.HasOctaveLevels) Assert.Equal(e.Sheet.LevelDb.Value, m.OnAxisSplDb);
            bool both = m.ProfileSource == ProfileSourceType.WallMounted && m.HasTwoPlanes;
            double[] coverage = both ? m.CoverageAngleByBandDeg : m.MeanCoverageDeg();
            for (int k = 0; k < 7; k++)
            {
                if (!e.Sheet.HasOctaveLevels) Assert.Equal(bands[3], bands[k]);
                else if (e.Sheet.OctaveSplDb[k] is double l && l > e.Sheet.OctaveSplDb[3] - 40) Assert.InRange(bands[k] - (l - 10 * Math.Log10(7)), -0.11, 0.11);
                else Assert.True(bands[k] < bands.Max() - 38);

                if (e.Sheet.VerticalDeg == null && e.Sheet.HorizontalDeg?[k] is double h) Assert.Equal(h, coverage[k]);
                if (both)
                {
                    // Each plane has the sheet's own angle; all round is 0 dB there
                    double wide = m.CoverageAngleByBandDeg[k], high = m.VerticalAngleByBandDeg[k];
                    if (e.Sheet.HorizontalDeg[k] is double sheetH) Assert.Equal(sheetH, wide);
                    if (e.Sheet.VerticalDeg[k] is double sheetV) Assert.Equal(Math.Max(5, sheetV), high);
                    bool round = Math.Min(wide, high) >= 179;
                    Assert.InRange(SpeakerPolar.AttenuationDb(p, k, wide / 2), round || wide >= 359 ? -0.01 : -6.3, round || wide >= 359 ? 0.01 : -5.7);
                    Assert.InRange(SpeakerPolar.AttenuationDb(p, k, high / 2, true), round ? -0.01 : -6.3, round ? 0.01 : -5.7);
                    continue;
                }
                if (coverage == null) continue;     // the starting cone, and said (Product_NamesItsSheetAndHasData)
                double drop = SpeakerPolar.AttenuationDb(p, k, coverage[k] / 2);
                if (coverage[k] < 179) Assert.InRange(drop, -6.3, -5.7);
                else Assert.Equal(0, drop, 1);
            }
        }

        // Read again from the sheets by hand, one or more of each maker and kind of value
        [Theory]
        [InlineData("TOA HX-5B/W 60°", 96, "")]
        [InlineData("Axis C1310-E Mk II", 112.5, "more than")]      // 121 dB with 7 W
        [InlineData("Axis C1710", 97, "PoE class 4")]                  // 110 dB with 20 W
        [InlineData("Crestron SAROS IC4T", 85, "nominal")]
        [InlineData("Biamp IV6-1122/15", 100, "one element")]
        public void ProductOfAnotherMaker_HasThePrintedLevel(string name, double level, string said)
        {
            SpeakerLibraryEntry e = Named(name);
            Assert.Equal(level, e.Data.SensitivityDb.Value, 1);
            Assert.Contains(said, e.Sheet.Note);
        }

        [Fact]
        public void En54Level_IsTakenFrom4mTo1m()
        {
            var said = SpeakerCatalogue.All.Where(e => e.Sheet.Note.Contains("EN 54-24 measurement")).ToList();
            Assert.True(said.Count >= 11);
            Assert.All(said, e =>
            {
                double at4m = double.Parse(System.Text.RegularExpressions.Regex.Match(e.Sheet.Note, @"measurement: (\d+) dB for 1 W at 4 m").Groups[1].Value);
                Assert.Equal(at4m + 12, e.Sheet.BroadbandDb);
            });
        }

        [Fact]
        public void OneOpeningAngle_IsUsedForEveryBandAndSaid()
        {
            SpeakerLibraryEntry e = Named("Crestron SAROS IC4T");
            Assert.All(e.Data.CoverageAngleByBandDeg, a => Assert.Equal(110, a));
            Assert.Contains(e.Sheet.Assumptions(e.Data), t => t.StartsWith("Only one opening angle: used for every band."));
            Assert.DoesNotContain(e.Sheet.Assumptions(e.Data), t => t.Contains("bands beside"));
            Assert.Equal("110°", new SpeakerLibraryItem(e).AnglesText);
            SpeakerLibraryEntry round = Named("Biamp CM20T");       // 180° at 1 kHz
            Assert.Contains(round.Sheet.Assumptions(round.Data), t => t.StartsWith("Only one opening angle") && t.Contains("equally loud in every direction"));
            Assert.DoesNotContain(e.Sheet.Assumptions(e.Data), t => t.Contains("every direction"));
        }

        [Fact]
        public void WiderAngleAtLowFrequencies_IsKeptWhereTheSheetHasIt()
        {
            // The sheet of the R1-64Z: 100° × 100° at 400 Hz, 50° × 35° from 1 kHz up
            SpeakerProfileMapping d = Named("Biamp R1-64Z").Data;
            Assert.Equal(new double[] { 100, 100, 100, 50, 50, 50, 50 }, d.CoverageAngleByBandDeg);
            Assert.Equal(new double[] { 100, 100, 100, 35, 35, 35, 35 }, d.VerticalAngleByBandDeg);
        }

        // ------------------------------------------------------------------ data sheet to data

        [Fact]
        public void BandWithoutLevel_IsSilentAndSaid()
        {
            // Bosch's sheet of the LBC3018/01 before 2024
            var s = new SpeakerSheet
            {
                Mounting = SpeakerMounting.CeilingOrWall, OctaveSplDb = new double?[] { null, 84, 93, 94, 97, 97, 93 },
                HorizontalDeg = new double?[] { null, 180, 180, 120, 85, 55, 40 }, VerticalDeg = new double?[] { null, 180, 180, 80, 110, 60, 35 }
            };
            var m = new SpeakerProfileMapping();
            s.FillData(m);
            Assert.Equal(-40, m.SpectrumShapeByBand[0]);
            Assert.Contains(s.Assumptions(m), t => t.Contains("125 Hz") && t.Contains("silent"));
            Assert.Contains(s.Assumptions(m), t => t.Contains("opening angle") && t.Contains("125 Hz"));
            Assert.Equal(180, m.CoverageAngleByBandDeg[0]);
            Assert.Equal(180, m.VerticalAngleByBandDeg[0]);
            Assert.Equal(85, m.CoverageAngleByBandDeg[4]);
            Assert.Equal(110, m.VerticalAngleByBandDeg[4]);
            Assert.Equal(Math.Round(Math.Sqrt(85 * 110)), m.MeanCoverageDeg()[4]);        // on a ceiling
            Assert.Empty(Product("LBC3086/41").Sheet.Assumptions(Product("LBC3086/41").Data));
        }

        [Fact]
        public void AngleAt1And4k_IsInterpolatedBetweenAndKeptBeyond()
        {
            var s = new SpeakerSheet { HorizontalDeg = new double?[] { null, null, null, 160, null, 60, null } };
            var m = new SpeakerProfileMapping();
            s.FillData(m);
            Assert.Equal(new double[] { 160, 160, 160, 160, 110, 60, 60 }, m.CoverageAngleByBandDeg);
            Assert.Equal(ProfileSourceType.SimpleConical, m.ProfileSource);   // omni would ignore the angles
        }

        [Fact]
        public void SheetWithoutPower_UsesTheLevelAtOneWatt()
        {
            var e = new SpeakerLibraryEntry { Name = "x" }.With(new SpeakerSheet { Sensitivity1kDb = 87 });
            Assert.Equal(87, SpeakerLibrary.Apply(e, null).OnAxisSplDb);
            Assert.Equal(97, SpeakerLibrary.Apply(e, new SpeakerProfileMapping { TapPowerW = 10 }).OnAxisSplDb);
        }

        [Fact]
        public void EntrySavedWithoutSheet_ShowsItsOwnData()
        {
            SpeakerProfileMapping data = Product("LBC3086/41").Data;
            SpeakerSheet s = SpeakerSheet.FromData(data);
            var back = new SpeakerProfileMapping();
            s.FillData(back);
            Assert.Equal(data.SensitivityDb.Value, back.SensitivityDb.Value, 1);
            for (int k = 0; k < 7; k++) Assert.Equal(data.SpectrumShapeByBand[k], back.SpectrumShapeByBand[k], 1);
            Assert.Equal(data.CoverageAngleByBandDeg, back.CoverageAngleByBandDeg);
            for (int k = 0; k < 7; k++) Assert.Equal(Product("LBC3086/41").Sheet.OctaveSplDb[k].Value, s.OctaveSplDb[k].Value, 0);
        }

        [Fact]
        public void EditedSheet_DropsWhatItNoLongerSays()
        {
            SpeakerLibraryEntry e = Product("LBC3086/41");
            SpeakerSheet s = e.Sheet.Clone();
            s.OctaveSplDb = null;
            s.HorizontalDeg = null;
            SpeakerProfileMapping d = e.With(s).Data;
            Assert.Null(d.SpectrumShapeByBand);
            Assert.Null(d.CoverageAngleByBandDeg);
            Assert.Equal(90, d.SensitivityDb);
            Assert.NotNull(e.Data.SpectrumShapeByBand);   // the product itself did not change
        }

        // ------------------------------------------------------------------ finding and using

        [Theory]
        [InlineData("TOA", "BS-1030W", "TOA BS-1030B/W")]                 // a colour
        [InlineData("", "ic6-1062/00b", "Biamp IC6-1062/00")]
        [InlineData("Axis", "AXIS C1410 Mk II", "Axis C1410 Mk II")]
        [InlineData("Ecler", "ARQIS208i+", "Ecler ARQIS208i+")]          // told apart by the sign
        [InlineData("Ecler", "ARQIS208i", "Ecler ARQIS208i")]
        [InlineData("TOA", "HX-5B", null)]                               // four settings: the user's choice
        [InlineData("Bosch", "BS-1030W", null)]
        public void FamilyModelCode_OfAnotherMaker(string maker, string code, string expected) =>
            Assert.Equal(expected, SpeakerLibrary.FindForFamily(SpeakerCatalogue.All, new SpeakerFamilyData { Manufacturer = maker, Model = code })?.Name);

        [Fact]
        public void OtherCodes_AreFoundShownAndKept()
        {
            SpeakerLibraryEntry e = Named("TOA BS-1030B/W");
            var item = new SpeakerLibraryItem(e);
            Assert.True(item.Matches("bs 1030w", ""));
            Assert.Contains(item.Values, v => v.Key == "Also" && v.Value == "BS-1030B, BS-1030W");
            Assert.DoesNotContain(new SpeakerLibraryItem(Product("LBC3086/41")).Values, v => v.Key == "Also");

            var d = new SpeakerDraft(e);
            Assert.True(d.TryBuild(out SpeakerLibraryEntry own), d.Problem);
            Assert.Equal(e.Codes, own.Codes);
            Assert.Equal(e.Codes, JsonConvert.DeserializeObject<SpeakerLibraryEntry>(JsonConvert.SerializeObject(own)).Codes);
            Assert.DoesNotContain("Codes", JsonConvert.SerializeObject(Product("LBC3086/41")));
            d.Model = "BS-2000";
            Assert.True(d.TryBuild(out SpeakerLibraryEntry other));
            Assert.Null(other.Codes);
        }

        [Fact]
        public void Form_OwnVersionOfEveryBuiltIn_CanBeSaved() =>
            Assert.All(SpeakerCatalogue.All, e => { var d = new SpeakerDraft(e); Assert.True(d.TryBuild(out _), e.Name + ": " + d.Problem); });

        [Fact]
        public void FamilyModelCode_FindsTheProduct()
        {
            // As in the office's families
            var family = new SpeakerFamilyData { Manufacturer = "Bosch", Model = "LBC3018/01", PowerW = 6 };
            var library = SpeakerLibrary.WithCatalogue(null);
            SpeakerProfileMapping m = SpeakerFamilyData.StartMapping("F : Pinnapealne", family, library, out SpeakerLibraryEntry used);
            Assert.Equal("Bosch LBC3018/01", used.Name);
            Assert.Equal(ProfileSourceType.SimpleConical, m.ProfileSource);
            Assert.Equal(6, m.TapPowerW);
            Assert.Equal(m.SensitivityDb.Value + 7.8, m.OnAxisSplDb, 1);
            Assert.Equal("Bosch LBC3018/01", m.Product);
            Assert.StartsWith("Bosch data sheet V23", m.ProductSource);
        }

        [Fact]
        public void OwnSpeaker_ComesBeforeTheBuiltIn()
        {
            var own = new SpeakerLibraryEntry { Name = "BOSCH lbc3086/41", Model = "LBC 3086/41", Data = new SpeakerProfileMapping { OnAxisSplDb = 77 } };
            var all = SpeakerLibrary.WithCatalogue(new[] { own });
            Assert.Equal(SpeakerCatalogue.All.Count, all.Count);
            Assert.Same(own, all[0]);
            var renamed = new SpeakerLibraryEntry { Name = "Office ceiling speaker", Model = "LBC 3086/41" };
            all = SpeakerLibrary.WithCatalogue(new[] { renamed });
            Assert.Equal(SpeakerCatalogue.All.Count + 1, all.Count);
            Assert.Same(renamed, SpeakerLibrary.FindForFamily(all, new SpeakerFamilyData { Manufacturer = "Bosch", Model = "LBC3086/41" }));
        }

        [Fact]
        public void Apply_KeepsWhatBelongsToTheInstallation()
        {
            var current = new SpeakerProfileMapping { TypeKey = "F : T", ProfileSource = ProfileSourceType.WallMounted, TiltDownDeg = 15, TapPowerW = 1.5 };
            SpeakerProfileMapping m = SpeakerLibrary.Apply(Product("LB1-UM06E-1"), current);
            Assert.Equal("F : T", m.TypeKey);
            Assert.Equal(15, m.TiltDownDeg);
            Assert.Equal(1.5, m.TapPowerW);
            Assert.Equal(ProfileSourceType.WallMounted, m.ProfileSource);
            Assert.Equal(ProfileSourceType.SimpleConical, SpeakerLibrary.Apply(Product("LB1-UM06E-1"), current, SpeakerMounting.Ceiling).ProfileSource);
            Assert.Equal(ProfileSourceType.SimpleConical, SpeakerLibrary.Apply(Product("LBC3086/41"), current).ProfileSource);
        }

        [Fact]
        public void ChangedData_IsNoLongerTheProducts()
        {
            SpeakerProfileMapping m = SpeakerLibrary.Apply(Product("LBC3086/41"), null);
            Assert.True(SpeakerLibrary.HasProductData(m));
            m.TapPowerW = 1.5;
            m.TiltDownDeg = 10;
            m.UpdateLevel();
            Assert.True(SpeakerLibrary.HasProductData(m));   // the installation's, not the product's
            m.CoverageAngleByBandDeg[3] = 90;
            Assert.False(SpeakerLibrary.HasProductData(m));
            Assert.False(SpeakerLibrary.HasProductData(new SpeakerProfileMapping()));
        }

        [Fact]
        public void SavedType_KeepsTheSheetAndSaysWhatIsOwn()
        {
            SpeakerProfileMapping m = SpeakerLibrary.Apply(Product("LBC3086/41"), new SpeakerProfileMapping { TypeKey = "F : A" });
            var type = new SpeakerTypeGroup { TypeKey = "F : A", FamilyName = "F", TypeName = "A", Mapping = m };
            SpeakerLibraryEntry same = SpeakerLibrary.FromType(type, SpeakerCatalogue.All);
            Assert.Equal("Bosch LBC3086/41", same.Name);
            Assert.False(same.IsBuiltIn);
            Assert.StartsWith("Bosch data sheet V9", same.Sheet.Source);
            Assert.Null(same.Data.Product);

            m.SensitivityDb = 91;
            SpeakerLibraryEntry changed = SpeakerLibrary.FromType(type, SpeakerCatalogue.All);
            Assert.StartsWith("Own values; before them Bosch data sheet V9", changed.Sheet.Source);
            Assert.Equal(91, changed.SheetOrData.OctaveSplDb.Length == 7 ? SpeakerSheet.PinkNoiseLevelDb(changed.Sheet.OctaveSplDb).Value : 0, 1);
            Assert.StartsWith("Bosch data sheet V9", Product("LBC3086/41").Sheet.Source);
        }

        [Fact]
        public void SavedTypeOfAnotherProduct_GetsNoForeignSheet()
        {
            SpeakerProfileMapping m = SpeakerLibrary.Apply(Product("LBC3086/41"), null);
            var type = new SpeakerTypeGroup
            {
                TypeKey = "F : A", FamilyName = "F", TypeName = "A", Mapping = m, FamilyData = new SpeakerFamilyData { Manufacturer = "Audac", Model = "CENA506" }
            };
            SpeakerLibraryEntry e = SpeakerLibrary.FromType(type, SpeakerCatalogue.All);
            Assert.Equal("Audac CENA506", e.Name);
            Assert.Null(e.Sheet);
        }

        [Fact]
        public void Import_NeverReplacesOwnSpeakers()
        {
            var mine = new SpeakerLibraryEntry { Name = "A", Model = "mine" };
            var all = SpeakerLibrary.Import(new[] { mine }, new[] { new SpeakerLibraryEntry { Name = "a", Model = "theirs" }, new SpeakerLibraryEntry { Name = "B" } }, out int added);
            Assert.Equal(1, added);
            Assert.Equal(new[] { "A", "B" }, all.Select(e => e.Name));
            Assert.Same(mine, all[0]);
        }

        // ------------------------------------------------------------------ stored files

        [Fact]
        public void LibrarySavedBeforeSheets_LoadsUnchanged()
        {
            const string old = @"[{""Name"":""Bosch LB1-UM06E-1"",""Manufacturer"":""Bosch"",""Model"":""LB1-UM06E-1"",
                ""Data"":{""ProfileSource"":2,""OnAxisSplDb"":92.8,""SensitivityDb"":88.0,""TapPowerW"":3.0,""ConeHalfAngleDeg"":70.0}}]";
            var e = JsonConvert.DeserializeObject<List<SpeakerLibraryEntry>>(old, SettingsStore.JsonSettings).Single();
            Assert.Null(e.Sheet);
            Assert.False(e.IsBuiltIn);
            Assert.Equal(88, e.Data.SensitivityDb);
            Assert.Equal(88, e.SheetOrData.Sensitivity1kDb);
            Assert.Equal(SpeakerMounting.Wall, e.SheetOrData.Mounting);
            SpeakerProfileMapping m = SpeakerLibrary.Apply(e, null);
            Assert.Equal(92.8, m.OnAxisSplDb);
            Assert.Equal(ProfileSourceType.WallMounted, m.ProfileSource);
        }

        [Fact]
        public void Sheet_SurvivesTheFile()
        {
            SpeakerLibraryEntry e = Product("LBC3018/01");
            string json = JsonConvert.SerializeObject(new[] { e }, SettingsStore.JsonSettings);
            SpeakerLibraryEntry back = JsonConvert.DeserializeObject<List<SpeakerLibraryEntry>>(json, SettingsStore.JsonSettings).Single();
            Assert.False(back.IsBuiltIn);
            Assert.Equal(e.Sheet.OctaveSplDb, back.Sheet.OctaveSplDb);
            Assert.Equal(e.Sheet.VerticalDeg, back.Sheet.VerticalDeg);
            Assert.Equal(e.Sheet.Source, back.Sheet.Source);
            Assert.DoesNotContain("IsBuiltIn", json);
            Assert.DoesNotContain("SheetOrData", json);
        }

        [Fact]
        public void LibraryFile_ReadExportedAndImported()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sc_lib_" + Guid.NewGuid().ToString("N"));
            string old = SpeakerLibraryStore.FilePath;
            try
            {
                SpeakerLibraryStore.FilePath = Path.Combine(dir, "speaker-library.json");
                Assert.True(SpeakerLibraryStore.TryRead(out var none, out _));
                Assert.Empty(none);
                Assert.True(SpeakerLibraryStore.Save(none, new[] { Product("LBC3018/01") }, out _));
                Assert.True(SpeakerLibraryStore.TryRead(out var one, out _));
                Assert.Single(one);
                // In use elsewhere: said, so that a change does not start from an empty library and overwrite it
                using (new FileStream(SpeakerLibraryStore.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    Assert.False(SpeakerLibraryStore.TryRead(out _, out string why) || string.IsNullOrEmpty(why));

                string file = Path.Combine(dir, "from a colleague.json");
                Assert.True(SpeakerLibraryStore.Export(file, one, out _));
                Assert.True(SpeakerLibraryStore.TryImport(file, out var theirs, out _));
                Assert.Equal("Bosch LBC3018/01", theirs.Single().Name);
                File.WriteAllText(file, "[]");
                Assert.False(SpeakerLibraryStore.TryImport(file, out _, out string empty));
                Assert.Contains("no speakers", empty);
                File.WriteAllText(file, "name;level");
                Assert.False(SpeakerLibraryStore.TryImport(file, out _, out string other));
                Assert.Contains("not a SoundCalcs speaker library", other);
                Assert.False(SpeakerLibraryStore.TryImport(file + ".missing", out _, out _));
            }
            finally
            {
                SpeakerLibraryStore.FilePath = old;
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        // ------------------------------------------------------------------ the list and the card

        [Fact]
        public void Search_ForgivesSpacesInCodes()
        {
            var item = new SpeakerLibraryItem(Product("LBC3086/41"));
            Assert.True(item.Matches("lbc 3086", ""));
            Assert.True(item.Matches("bosch ceiling", "Bosch"));
            Assert.True(item.Matches("LBC3086/41", ""));
            Assert.True(item.Matches("", ""));
            Assert.False(item.Matches("lbc 3018", ""));
            Assert.False(item.Matches("", "TOA"));
            Assert.False(item.Matches("ceiling horn", ""));
        }

        [Fact]
        public void Card_ExplainsBothLevels()
        {
            var item = new SpeakerLibraryItem(Product("LBC3086/41"));
            var values = item.Values.ToDictionary(v => v.Key, v => v.Value);
            Assert.Equal("90 dB (1 W, 1 m)", values["Level at 1 kHz"]);
            Assert.StartsWith("93.5 dB (1 W, 1 m), the mean energy", values["Level calculated with"]);
            Assert.Equal("101.3 dB at 1 m", values["At 6 W"]);
            Assert.Equal("6 W, at most 9 W", values["Power"]);
            Assert.Equal("90 Hz to 20 kHz", values["Frequency range"]);
            Assert.Equal("160° / 50°", item.AnglesText);
            Assert.Equal(new[] { "dB", "Angle °" }, item.Bands.Select(b => b.Name));
            Assert.Equal("", item.Remarks);
            Assert.StartsWith("https://", item.SourceUrl);
            var cabinet = new SpeakerLibraryItem(Product("LBC3018/01"));
            Assert.Equal(new[] { "dB", "Horiz. °", "Vert. °" }, cabinet.Bands.Select(b => b.Name));
            Assert.Equal("–", cabinet.Bands[1].Values[0]);
            Assert.True(cabinet.HangsEitherWay);
        }

        [Fact]
        public void Card_SaysOnlyWhatTheSheetHas()
        {
            Assert.Equal("dB: 1 W in the octave band, 1 m. Angle: full opening angle to −6 dB.", new SpeakerLibraryItem(Product("LBC3086/41")).BandsText);
            Assert.Equal("Angle: full opening angle to −6 dB.", new SpeakerLibraryItem(Named("Crestron SAROS IC4T")).BandsText);
            var horn = new SpeakerLibraryItem(Named("TOA SC-630"));     // no octave levels, no angles
            Assert.Equal("", horn.BandsText);
            Assert.Empty(horn.Bands);
            // A number and its unit are never on two lines
            Assert.Equal("Horn loudspeaker, 8\u00a0Ω, 30\u00a0W", horn.Description);
            Assert.True(horn.Matches("30 W", ""));
        }

        [Fact]
        public void Card_OfASpeakerSavedLongAgo()
        {
            var item = new SpeakerLibraryItem(new SpeakerLibraryEntry { Name = "Old", Data = new SpeakerProfileMapping { OnAxisSplDb = 95 } });
            Assert.True(item.IsOwn);
            Assert.Null(item.LevelAt1k);
            Assert.Equal("Entered by hand, no source given", item.Source);
            Assert.Equal("", item.SourceUrl);
            Assert.Equal("95 dB at 1 m", item.Values.Single(v => v.Key == "Level calculated with").Value);
            Assert.Contains("equally loud in every direction", item.Remarks);
            Assert.All(item.Polar().Curves, c => Assert.All(c.AttenuationDb, a => Assert.Equal(0, a, 6)));
        }

        [Theory]
        [InlineData("javascript:alert(1)")]
        [InlineData("file:///C:/x.exe")]
        [InlineData("C:\\x.exe")]
        [InlineData("not an address")]
        public void SourceAddress_OnlyWebPagesOpen(string url) =>
            Assert.Equal("", new SpeakerLibraryItem(new SpeakerLibraryEntry { Name = "x", Sheet = new SpeakerSheet { SourceUrl = url } }).SourceUrl);

        [Fact]
        public void Polar_IsWhatIsCalculated()
        {
            SpeakerPolar p = new SpeakerLibraryItem(Product("LBC3086/41")).Polar();
            Assert.Equal(new[] { "500", "1k", "2k", "4k", "8k" }, p.Curves.Select(c => c.Label));
            double[] at4k = p.Curves[3].AttenuationDb;
            Assert.Equal(91, at4k.Length);
            Assert.Equal(0, at4k[0], 6);
            Assert.InRange(at4k[12], -6.1, -5.0);        // 24° of the 25° half angle
            Assert.InRange(at4k[13], -7.5, -6.0);        // 26°
            Assert.Equal(-12, at4k[90], 1);
        }

        // ------------------------------------------------------------------ entering a speaker

        [Fact]
        public void Form_NewSpeakerFromPastedSheet()
        {
            var d = new SpeakerDraft(null);
            Assert.False(d.TryBuild(out _));
            Assert.Equal("Give the speaker a name.", d.Problem);
            d.Name = " TOA X-1 ";
            Assert.StartsWith("Enter the levels per octave band", d.Problem);      // follows the typing after the first try
            d.Paste("no data here");
            Assert.StartsWith("Nothing was recognised", d.Note);
            d.Paste("Hz 125 250 500 1000 2000 4000 8000\nSPL 80 84 88 90 91 90 86\nAngle 180 180 170 150 110 70 50\nRated power 6 / 3 / 1.5 W");
            Assert.StartsWith("Filled in: levels in 7 bands, opening angles in 7 bands, power", d.Note);
            Assert.Equal("", d.Problem);
            d.Mounting = SpeakerMounting.Wall;
            d.Source = "TOA data sheet, 2023";
            Assert.True(d.TryBuild(out SpeakerLibraryEntry e));
            Assert.Equal("TOA X-1", e.Name);
            Assert.Equal("TOA data sheet, 2023", e.Sheet.Source);
            Assert.Equal(new double?[] { 80, 84, 88, 90, 91, 90, 86 }, e.Sheet.OctaveSplDb);
            Assert.Equal(new double[] { 6, 3, 1.5 }, e.Sheet.TapsW);
            Assert.Equal(ProfileSourceType.WallMounted, e.Data.ProfileSource);
            Assert.Equal(6, e.Data.TapPowerW);
            Assert.False(e.IsBuiltIn);
            Assert.Equal("", d.OldName);
        }

        [Fact]
        public void Form_OwnVersionOfABuiltIn()
        {
            const string model = "LBC3492/12";
            var d = new SpeakerDraft(Product(model));
            Assert.Equal("", d.OldName);
            Assert.Equal("", d.Levels[0]);
            Assert.True(d.TryBuild(out SpeakerLibraryEntry same));
            Assert.Equal(Product(model).Sheet.Source, same.Sheet.Source);
            Assert.Equal(Product(model).Data.SpectrumShapeByBand, same.Data.SpectrumShapeByBand);

            d.Levels[0] = "72,5";
            Assert.True(d.TryBuild(out SpeakerLibraryEntry changed));
            Assert.Equal(72.5, changed.Sheet.OctaveSplDb[0]);
            Assert.StartsWith("Own values; before them Bosch data sheet V6", changed.Sheet.Source);
            Assert.Null(Product(model).Sheet.OctaveSplDb[0]);
        }

        [Theory]
        [InlineData("4000", "abc", "Level at 4k Hz: “abc” is not a number.")]
        [InlineData("4000", "900", "Level at 4k Hz: enter a value from 30 to 140 dB.")]
        [InlineData("4000", "", "Enter the levels from 500 Hz to 4 kHz")]
        public void Form_SaysWhichFieldIsWrong(string band, string typed, string problem)
        {
            var d = new SpeakerDraft(Product("LBC3086/41"));
            d.Levels[Array.IndexOf(OctaveBands.CenterFrequencies, double.Parse(band))] = typed;
            Assert.False(d.TryBuild(out _));
            Assert.StartsWith(problem, d.Problem);
        }

        [Fact]
        public void Form_KeepsWhatItDoesNotShow()
        {
            var old = new SpeakerLibraryEntry
            {
                Name = "Old", Data = new SpeakerProfileMapping { ProfileSource = ProfileSourceType.WallMounted, OnAxisSplDb = 95, ConeHalfAngleDeg = 45, OffAxisAttenuationDb = -20 }
            };
            var d = new SpeakerDraft(old) { Name = "Renamed" };
            Assert.True(d.TryBuild(out SpeakerLibraryEntry e));
            Assert.Equal("Old", d.OldName);
            Assert.Equal(95, e.Data.OnAxisSplDb);
            Assert.Equal(45, e.Data.ConeHalfAngleDeg);
            Assert.Equal(-20, e.Data.OffAxisAttenuationDb);
            Assert.Equal(ProfileSourceType.WallMounted, e.Data.ProfileSource);
        }

        // ------------------------------------------------------------------ text copied from a data sheet

        [Fact]
        public void Text_TableWithBandsInTheHeader()
        {
            SpeakerSheet s = SpeakerSheetText.Parse(@"Acoustical performance specified per octave
                Octave bands, 1W/1m
                125 Hz 250 Hz 500 Hz 1000 Hz 2000 Hz 4000 Hz 8000 Hz
                SPL 1.1 55.1 93.1 93.9 102.0 100.1 97.2 87.4
                SPL max. 64.7 103.1 103.9 112 110.1 107.2 97.4
                Q-factor - 1.7 2.8 5.9 11.4 37.2 57.4
                Efficiency - 1.5 1.1 3.4 1.1 0.2 -
                H. angle - 360 360 120 72 35 22
                V. angle - 360 360 125 76 36 24
                Electrical
                Maximum power 15 W
                Rated power 10 / 5 / 2.5 / 1.25 W
                Sound pressure level at 10 W / 1 W (1 kHz, 1 m) 112 dB / 102 dB (SPL)
                Effective frequency range (-10 dB) 280 Hz to 5.8 kHz");
            SpeakerSheet known = Product("LH1-10M10E").Sheet;
            Assert.Equal(known.OctaveSplDb, s.OctaveSplDb);
            Assert.Equal(known.HorizontalDeg, s.HorizontalDeg);
            Assert.Equal(known.VerticalDeg, s.VerticalDeg);
            Assert.Equal(known.TapsW, s.TapsW);
            Assert.Equal(10, s.RatedPowerW);
            Assert.Equal(15, s.MaxPowerW);
            Assert.Equal(102, s.Sensitivity1kDb);
            Assert.Equal(280, s.LowHz);
            Assert.Equal(5800, s.HighHz);
            Assert.Equal("levels in 7 bands, opening angles in 6 bands, sensitivity at 1 kHz, power, frequency range", SpeakerSheetText.Summary(s));
        }

        [Fact]
        public void Text_TableWithABandPerRow()
        {
            SpeakerSheet s = SpeakerSheetText.Parse(@"Sound pressure level per octave (dB SPL)
                1 W / 1 m  Rated power
                125 Hz 92 100
                250 Hz 90 98
                500 Hz 85 93
                1000 Hz 90 98
                2000 Hz 96 104
                4000 Hz 98 106
                8000 Hz 92 100
                Opening angle (-6 dB)
                125 Hz 160°
                250 Hz 160°
                500 Hz 180°
                1000 Hz 160°
                2000 Hz 90°
                4000 Hz 50°
                8000 Hz 40°");
            SpeakerSheet known = Product("LBC3086/41").Sheet;
            Assert.Equal(known.OctaveSplDb, s.OctaveSplDb);
            Assert.Equal(known.HorizontalDeg, s.HorizontalDeg);
            Assert.Null(s.VerticalDeg);
        }

        [Fact]
        public void Text_CopiedFromASpreadsheet()
        {
            // No units, tabs, decimal commas, octaves the calculation does not use
            SpeakerSheet s = SpeakerSheetText.Parse("Hz\t63\t125\t250\t500\t1000\t2000\t4000\t8000\t16000\nSPL (dB)\t70\t92\t90,5\t85\t90\t96\t98\t92\t80\nHorizontal\t360\t160\t160\t180\t160\t90\t50\t40\t20\r\nVertical\t360\t160\t160\t180\t160\t60\t40\t30\t20");
            Assert.Equal(new double?[] { 92, 90.5, 85, 90, 96, 98, 92 }, s.OctaveSplDb);
            Assert.Equal(new double?[] { 160, 160, 180, 160, 90, 50, 40 }, s.HorizontalDeg);
            Assert.Equal(new double?[] { 160, 160, 180, 160, 60, 40, 30 }, s.VerticalDeg);
        }

        [Fact]
        public void Text_OneColumnOfAnglesWithBothHeadingsBefore()
        {
            SpeakerSheet s = SpeakerSheetText.Parse("Sound pressure level and opening angle\n250 Hz 180\n500 Hz 180\n1 kHz 160\n2 kHz 90\n4 kHz 50");
            Assert.Null(s.OctaveSplDb);
            Assert.Equal(new double?[] { null, 180, 180, 160, 90, 50, null }, s.HorizontalDeg);
        }

        [Theory]
        [InlineData("Nennleistung 6 / 3 / 1,5 / 0,75 W\nSchalldruckpegel bei 6 W / 1 W (1 kHz, 1 m) 98 dB / 90 dB (SPL)\nÜbertragungsbereich (-10 dB) 90 Hz bis 20 kHz\nÖffnungswinkel bei 1 kHz/4 kHz (-6 dB) 160° / 50°", 6, 90, 90, 20000, 160, 50)]
        [InlineData("Puissance nominale : 6 W\nSensibilité : 91,5 dB (1 W / 1 m)\nBande passante 70 Hz à 18 kHz", 6, 91.5, 70, 18000, null, null)]
        [InlineData("Nimivõimsus 10 W\nTundlikkus 92 dB (1 W, 1 m)\nSagedusvahemik 80 Hz – 16 000 Hz", 10, 92, 80, 16000, null, null)]
        [InlineData("Power taps 20/10/5 W @ 100 V. Sensitivity (1W/1m) 89 dB. Frequency response 65 Hz - 20 kHz", 20, 89, 65, 20000, null, null)]
        public void Text_SingleLines(string text, double power, double level, double low, double high, int? at1k, int? at4k)
        {
            SpeakerSheet s = SpeakerSheetText.Parse(text);
            Assert.Equal(power, s.RatedPowerW);
            Assert.Equal(level, s.Sensitivity1kDb);
            Assert.Equal(low, s.LowHz);
            Assert.Equal(high, s.HighHz);
            Assert.Equal(at1k, (int?)s.HorizontalDeg?[3]);
            Assert.Equal(at4k, (int?)s.HorizontalDeg?[5]);
            Assert.False(s.HasOctaveLevels);
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("The quick brown fox, 12 May 2020, page 4 of 7")]
        [InlineData("125 250 500")]
        public void Text_WithoutSpeakerData_GivesNothing(string text) => Assert.Null(SpeakerSheetText.Parse(text));
    }
}
