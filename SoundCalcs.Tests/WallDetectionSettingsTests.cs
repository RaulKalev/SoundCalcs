using System.Collections.Generic;
using Newtonsoft.Json;
using SoundCalcs.Domain;
using Xunit;

namespace SoundCalcs.Tests
{
    public class WallDetectionSettingsTests
    {
        static LinkSelection Ifc(int id, string file = "") => new LinkSelection { LinkInstanceId = id, LinkName = "EK" + id, IsIfc = true, IfcFilePath = file };

        [Fact]
        public void EveryModelIsUsed_UntilItIsLeftOut()
        {
            var s = new WallDetectionSettings();
            Assert.True(s.Uses(WallDetectionSettings.OpenModel));
            Assert.True(s.Uses(501));
            s.SetUsed(501, false);
            s.SetUsed(501, false);
            Assert.False(s.Uses(501));
            Assert.True(s.Uses(502));   // linked later
            s.SetUsed(501, true);
            Assert.Empty(s.NotUsed);
        }

        [Fact]
        public void IfcFile_IsTheChosenOne_ElseTheOneNextToTheLink()
        {
            var s = new WallDetectionSettings();
            Assert.Equal(@"Y:\EK.ifc", s.IfcFileOf(Ifc(7, @"Y:\EK.ifc")));
            s.ChooseIfcFile(7, "\"C:\\koopia\\EK.ifc\" ");
            Assert.Equal(@"C:\koopia\EK.ifc", s.IfcFileOf(Ifc(7, @"Y:\EK.ifc")));
            Assert.Equal("", s.ChosenIfcFile(8));
            s.ChooseIfcFile(7, "");
            Assert.Equal(@"Y:\EK.ifc", s.IfcFileOf(Ifc(7, @"Y:\EK.ifc")));
        }

        [Fact]
        public void AnAreaFromBefore_KeepsTheFileChosenForItsLink_AndUsesEveryModel()
        {
            var old = JsonConvert.DeserializeObject<AnalysisArea>(
                @"{""LinkSelection"":{""LinkName"":""AR.ifc"",""LinkInstanceId"":42,""IsIfc"":true,""IfcFileOverride"":""C:\\AR.ifc""},""WallsDetected"":true}");
            var project = new SoundCalcsProject { Areas = { old } };
            project.Normalise();
            WallDetectionSettings s = project.Areas[0].WallDetection;
            Assert.Equal(@"C:\AR.ifc", s.ChosenIfcFile(42));
            Assert.Empty(s.NotUsed);
            Assert.Null(s.CutElevationM);

            // Going back to the file next to the link must not bring the old choice back
            s.ChooseIfcFile(42, "");
            project.Normalise();
            Assert.Equal("", project.Areas[0].WallDetection.ChosenIfcFile(42));
        }

        [Fact]
        public void StoredWithTheArea_AndCopiedWithIt()
        {
            var area = new AnalysisArea { WallDetection = new WallDetectionSettings { PlanViewId = 9, LevelName = "10. korrus", LevelElevationM = 30, CutElevationM = 31.2 } };
            area.WallDetection.SetUsed(3, false);
            area.WallDetection.ChooseIfcFile(4, "EK.ifc");
            var back = JsonConvert.DeserializeObject<AnalysisArea>(JsonConvert.SerializeObject(area)).WallDetection;
            Assert.False(back.Uses(3));
            Assert.Equal("EK.ifc", back.ChosenIfcFile(4));
            Assert.Equal(31.2, back.CutElevationM);

            AnalysisArea copy = area.DeepCopy();
            copy.WallDetection.SetUsed(5, false);
            copy.WallDetection.ChooseIfcFile(4, "");
            Assert.True(area.WallDetection.Uses(5));
            Assert.Equal("EK.ifc", area.WallDetection.ChosenIfcFile(4));

            WallDetectionSettings next = area.WallDetection.ForNewArea();
            Assert.False(next.Uses(3));
            Assert.Equal(0, next.PlanViewId);
            Assert.Null(next.CutElevationM);
        }

        [Theory]
        [InlineData("AcousticRating(Pset_WallCommon)", true)]
        [InlineData("Acoustic Rating", true)]
        [InlineData("STC", true)]
        [InlineData("Rw (dB)", true)]
        [InlineData("R'w", true)]
        [InlineData("Helipidavus", true)]
        [InlineData("Õhumüra isolatsioon", true)]
        [InlineData("Sound Transmission Class", true)]
        [InlineData("Rwall", false)]
        [InlineData("Fire Rating", false)]
        [InlineData("Tulepüsivus", false)]
        [InlineData("Structural Material", false)]
        [InlineData("", false)]
        public void RatingParameters_AreToldByTheirName(string name, bool isRating) =>
            Assert.Equal(isRating, WallTypeEstimator.NamesARating(name));

        [Fact]
        public void ADoorsPanels_AreNoGlass()
        {
            Assert.Equal("door_solid", WallTypeEstimator.EstimateOpening("U-3 Door_Interior_Double_2_Panel_Wood", true).Key);
            Assert.Equal("glass_double", WallTypeEstimator.EstimateOpening("System Panel Glazed door", true).Key);
        }
    }
}
