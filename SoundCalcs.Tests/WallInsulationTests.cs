using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using SoundCalcs.Compute;
using SoundCalcs.Domain;
using SoundCalcs.IO;
using Xunit;

namespace SoundCalcs.Tests
{
    public class WallInsulationTests
    {
        // Published octave values and Rw of glazing (EN 12758 generic values, Pilkington Optiphon leaflet). The published
        // Rw is rated from 1/3 octaves, so the octave values may give 1 dB more or less.
        [Theory]
        [InlineData(31, new double[] { 18, 23, 30, 35, 27, 32 })]   // 6 mm float
        [InlineData(33, new double[] { 23, 26, 32, 31, 32, 39 })]   // 10 mm float
        [InlineData(33, new double[] { 20, 25, 32, 35, 34, 42 })]   // 8 mm laminated
        [InlineData(34, new double[] { 24, 26, 33, 33, 35, 44 })]   // 10 mm laminated
        [InlineData(29, new double[] { 21, 17, 25, 35, 37, 31 })]   // 4-(6..16)-4
        [InlineData(31, new double[] { 20, 18, 28, 38, 34, 38 })]   // 6-(6..16)-6
        public void Rating_MatchesPublishedRw(int rw, double[] octaves) => Assert.InRange(WallInsulation.Rating(octaves), rw - 1, rw + 1);

        [Fact]
        public void Rating_OfNothing_IsZero_AndOfALittle_StaysAWall()
        {
            Assert.Equal(0, WallInsulation.Rating(null));
            Assert.Equal(0, WallInsulation.Rating(new double[7]));
            Assert.Equal(1, WallInsulation.Rating(new double[] { 0, 0, 0, 0, 1, 1, 1 }));
        }

        [Fact]
        public void CatalogCurves_HaveTheRatingInTheirName()
        {
            foreach (WallTypeInfo t in WallTypeCatalog.All)
            {
                Assert.True(WallInsulation.IsValid(t.InsulationByBand), t.Key);
                Assert.True(WallInsulation.Rating(t.InsulationByBand) == t.StcRating, $"{t.Key}: {WallInsulation.Rating(t.InsulationByBand)}");
                Assert.EndsWith("STC " + t.StcRating, t.DisplayName);
            }
        }

        [Theory]
        [InlineData("18 23 30 35 27 32")]
        [InlineData("18\t23\t30\t35\t27\t32\t32")]
        [InlineData("18,23,30,35,27,32")]
        [InlineData("18,0; 23,0; 30,0; 35,0; 27,0; 32,0")]
        [InlineData("125 18\n250 23\n500 30\n1000 35\n2000 27\n4000 32")]
        [InlineData("125\t250\t500\t1000\t2000\t4000\n18\t23\t30\t35\t27\t32")]
        public void Parse_ReadsOctaveValues(string text) =>
            Assert.Equal(new double[] { 18, 23, 30, 35, 27, 32, 32 }, WallInsulation.Parse(text, out _));

        [Fact]
        public void Parse_CombinesThirdOctaves_ByTransmittedEnergy()
        {
            // 100 … 3150 Hz, decimal commas
            string text = "30,0 30,0 30,0 40,0 40,0 40,0 50,0 50,0 40,0 55 55 55 60 60 60 62";
            double[] r = WallInsulation.Parse(text, out string error);
            Assert.Null(error);
            Assert.Equal(new[] { 30, 40, 44.0, 55, 60, 62, 62 }, r);   // −10·log((10^-5 + 10^-5 + 10^-4) / 3) = 44.0

            // The same as two columns of frequency and value
            double[] f = { 100, 125, 160, 200, 250, 315, 400, 500, 630, 800, 1000, 1250, 1600, 2000, 2500, 3150 };
            string columns = string.Join("\n", f.Zip(text.Split(' '), (a, b) => a + "\t" + b));
            Assert.Equal(r, WallInsulation.Parse(columns, out _));
        }

        [Theory]
        [InlineData("")]
        [InlineData("Rw")]
        [InlineData("48")]
        [InlineData("18 23 30 35 27 32 31 2 3")]
        [InlineData("18 23 30 35 27 132")]
        [InlineData("250 23\n500 30\n1000 35\n2000 27\n4000 32")]
        public void Parse_SaysWhatIsWrong(string text)
        {
            Assert.Null(WallInsulation.Parse(text, out string error));
            Assert.False(string.IsNullOrEmpty(error));
        }

        private static WallLineGroup Group(string type, double[] own = null) => new WallLineGroup
        {
            LineStyleName = "W", WallType = WallTypeCatalog.FindByKey(type), InsulationByBand = own, UserEdited = own != null,
            Segments = { new WallSegment2D { Start = new Vec2(0, 0), End = new Vec2(4, 0), ThicknessM = 0.1 } }
        };

        private static readonly double[] Own = { 20, 30, 40, 50, 55, 50, 50 };

        [Fact]
        public void BuildWalls_UsesOwnValues_ElseTheTypes()
        {
            ComputeWall typed = JobInputBuilder.BuildWalls(new[] { Group("concrete_200", Own) }).Single();
            Assert.Equal(Own, typed.InsulationByBand);
            Assert.Equal(WallInsulation.Rating(Own), typed.StcRating);
            Assert.Equal(OctaveBands.AbsorptionPresets[WallAbsorptionPreset.Concrete], typed.AbsorptionByBand);

            ComputeWall type = JobInputBuilder.BuildWalls(new[] { Group("concrete_200") }).Single();
            Assert.Equal(WallTypeCatalog.FindByKey("concrete_200").InsulationByBand, type.InsulationByBand);
            Assert.Equal(55, type.StcRating);

            // An opening stays open, whatever was typed before
            Assert.Equal(0, JobInputBuilder.BuildWalls(new[] { Group("open", Own) }).Single().StcRating);
        }

        [Fact]
        public void WallLoss_IsTheLabValueLessTheFieldPenalty()
        {
            var wall = new ComputeWall { StcRating = 30, InsulationByBand = new double[] { 3, 20, 30, 40, 45, 40, 40 } };
            Assert.Equal(new double[] { 0, 15, 25, 35, 40, 35, 35 }, SPLCalculator.WallLossByBand(wall));

            // Job files from before the bands: the contour of the rating
            Assert.Equal(new double[] { 9, 18, 25, 28, 29, 29, 29 }, SPLCalculator.WallLossByBand(new ComputeWall { StcRating = 30 }));
            Assert.All(SPLCalculator.WallLossByBand(new ComputeWall()), v => Assert.Equal(0, v));
        }

        [Fact]
        public void OwnValues_SurviveSavingAndAreCopiedNotShared()
        {
            var settings = new PluginSettings { WallGroups = new List<WallLineGroup> { Group("stud_single", Own), Group("glass_single") } };
            string json = JsonConvert.SerializeObject(settings, SettingsStore.JsonSettings);
            PluginSettings back = JsonConvert.DeserializeObject<PluginSettings>(json, SettingsStore.JsonSettings);
            Assert.Equal(Own, back.WallGroups[0].InsulationByBand);
            Assert.Null(back.WallGroups[1].InsulationByBand);

            WallLineGroup copy = back.WallGroups[0].Clone();
            copy.InsulationByBand[0] = 1;
            Assert.Equal(20, back.WallGroups[0].InsulationByBand[0]);
        }

        [Fact]
        public void OwnValues_AreKeptWhenTheWallsAreReadAgain_AndChangeTheFingerprint()
        {
            var fresh = new List<WallLineGroup> { Group("concrete_200") };
            ModelSync.KeepWallSettings(new[] { Group("stud_single", Own) }, fresh);
            Assert.Equal(Own, fresh[0].InsulationByBand);

            string Print(WallLineGroup g) => AreaFingerprint.Compute(new AnalysisArea { WallGroups = { g } });
            Assert.NotEqual(Print(Group("stud_single")), Print(Group("stud_single", Own)));
            Assert.Equal(Print(Group("stud_single", Own)), Print(Group("stud_single", (double[])Own.Clone())));
        }
    }
}
