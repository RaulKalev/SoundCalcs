using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.IO;
using Xunit;

namespace SoundCalcs.Tests
{
    /// <summary>Speaker data from Revit families, the speaker library, finding speakers in the boundary, tilt.</summary>
    [Collection("Speaker library file")]     // SpeakerLibraryStore.FilePath is shared
    public class SpeakerDataTests
    {
        static FamilyParameterValue T(string name, string text) => new FamilyParameterValue { Name = name, Text = text };
        static FamilyParameterValue N(string name, double v) => new FamilyParameterValue { Name = name, Number = v };

        // The parameters of EN_Heli_Kõlar, the speaker family of real projects
        static List<FamilyParameterValue> OfficeFamily(double power = 6, string model = "LB1-UM06E-1") => new List<FamilyParameterValue>
        {
            T("Model", "Tahvli kõlar"), T("Manufacturer", ""), T("Description", "Süvis"),
            T("ELENEA_ÜLD 001_Nimetus", "Helisüsteemi karpkõlar"), T("ELENEA_ÜLD 900_Tootja", "Bosch"),
            T("ELENEA_ÜLD 905_Mudel", model), T("ELENEA_ÜLD 915_Kasutus-ja-hooldusjuhend", "/"), N("Võimsus", power)
        };

        static SpeakerInstance Inst(int id, SpeakerFamilyData family, string type = "Fam : A") =>
            new SpeakerInstance { ElementId = id, TypeKey = type, Position = new Vec3(id, 0, 3), FamilyData = family };

        static SpeakerLibraryEntry Bosch() => new SpeakerLibraryEntry
        {
            Name = "Bosch LB1-UM06E-1", Manufacturer = "Bosch", Model = "LB1-UM06E-1",
            Data = new SpeakerProfileMapping { ProfileSource = ProfileSourceType.WallMounted, SensitivityDb = 88, TapPowerW = 3, OnAxisSplDb = 92.8, ConeHalfAngleDeg = 70 }
        };

        [Fact]
        public void OfficeFamily_GivesPowerMakerAndProductCode()
        {
            SpeakerFamilyData f = SpeakerFamilyData.FromParameters(OfficeFamily());
            Assert.Equal("Bosch", f.Manufacturer);
            Assert.Equal("LB1-UM06E-1", f.Model);   // not the built-in Model, which holds a description here
            Assert.Equal(6, f.PowerW);
            Assert.Null(f.SensitivityDb);
            Assert.Null(f.CoverageDeg);
            Assert.Equal("Bosch LB1-UM06E-1, 6 W", f.Summary);
        }

        [Fact]
        public void UnfilledTemplateValues_AreNoProduct()
        {
            SpeakerFamilyData f = SpeakerFamilyData.FromParameters(new[] { T("ELENEA_ÜLD 900_Tootja", "/"), T("ELENEA_ÜLD 905_Mudel", "/") });
            Assert.True(f.IsEmpty);
        }

        [Theory]
        [InlineData("Tundlikkus", "88 dB (1 W / 1 m)", 88.0)]
        [InlineData("Sensitivity_1W/1m", "91,5", 91.5)]
        [InlineData("SPL 1W/1m", "90 dB", 90.0)]
        [InlineData("Sensitivity", "0.5 V", null)]
        public void Sensitivity_IsReadFromText(string name, string text, double? expected) =>
            Assert.Equal(expected, SpeakerFamilyData.FromParameters(new[] { T(name, text) }).SensitivityDb);

        [Theory]
        [InlineData("Tap power", "6 W", 6.0)]
        [InlineData("Võimsus", "6 / 3 / 1.5 W", null)]    // which tap is used can't be known
        [InlineData("Võimsus", "6 W / 3 W", null)]
        [InlineData("Power Factor", "1", null)]
        [InlineData("Power supply", "24", null)]
        [InlineData("Power", "24 V", null)]
        public void Power_TakesOnlyAClearValue(string name, string text, double? expected) =>
            Assert.Equal(expected, SpeakerFamilyData.FromParameters(new[] { T(name, text) }).PowerW);

        [Fact]
        public void TappedPowerWinsOverRatedPower()
        {
            var f = SpeakerFamilyData.FromParameters(new[] { N("Rated power", 30), N("Tap power", 7.5) });
            Assert.Equal(7.5, f.PowerW);
        }

        [Fact]
        public void PowerThatDiffersBetweenSpeakers_IsNotTakenForTheType()
        {
            SpeakerFamilyData c = SpeakerFamilyData.Combine(new[]
                { new SpeakerFamilyData { Model = "X", PowerW = 6 }, new SpeakerFamilyData { Model = "X", PowerW = 3 } });
            Assert.Null(c.PowerW);
            Assert.True(c.PowerVaries);
            Assert.Equal("X", c.Model);
        }

        [Theory]
        [InlineData(88, 1, 88.0)]
        [InlineData(88, 6, 95.8)]
        [InlineData(90, 0.5, 87.0)]
        public void Level_IsSensitivityPlusTenLogPower(double s, double p, double expected)
        {
            var m = new SpeakerProfileMapping { SensitivityDb = s, TapPowerW = p };
            m.UpdateLevel();
            Assert.Equal(expected, m.OnAxisSplDb, 6);
        }

        [Fact]
        public void Level_StaysAsTypedWhileAValueIsMissing()
        {
            var m = new SpeakerProfileMapping { OnAxisSplDb = 97, TapPowerW = 6 };
            m.UpdateLevel();
            Assert.Equal(97, m.OnAxisSplDb);
        }

        [Fact]
        public void NewType_TakesLevelAndCoverageFromTheFamily()
        {
            var family = new SpeakerFamilyData { SensitivityDb = 90, PowerW = 10, CoverageDeg = 120 };
            var r = ModelSync.MergeSpeakers(null, new[] { Inst(1, family) }, new[] { 1 }, null);
            SpeakerTypeGroup g = r.Groups.Single();
            Assert.Equal(100, g.Mapping.OnAxisSplDb, 6);
            Assert.Equal(60, g.Mapping.ConeHalfAngleDeg);
            Assert.Equal(ProfileSourceType.SimpleConical, g.Mapping.ProfileSource);
            Assert.Equal("Fam : A", g.Mapping.TypeKey);
            Assert.NotNull(g.FamilyData);
            Assert.Null(g.Instances[0].FamilyData);
        }

        [Fact]
        public void NewType_GetsTheLibraryDataOfItsModel_AtTheFamilysPower()
        {
            SpeakerFamilyData family = SpeakerFamilyData.FromParameters(OfficeFamily(model: "lb1 um06e 1"));
            var r = ModelSync.MergeSpeakers(null, new[] { Inst(1, family) }, new[] { 1 }, null, null, new[] { Bosch() });
            SpeakerProfileMapping m = r.Groups.Single().Mapping;
            Assert.Equal(1, r.FromLibrary);
            Assert.Equal(ProfileSourceType.WallMounted, m.ProfileSource);
            Assert.Equal(6, m.TapPowerW);
            Assert.Equal(95.8, m.OnAxisSplDb, 6);
        }

        [Fact]
        public void TypeSetByTheUser_KeepsItsLevel_WhenFamilyAndLibraryKnowMore()
        {
            var set = new SpeakerProfileMapping { TypeKey = "Fam : A", OnAxisSplDb = 97 };
            var family = new SpeakerFamilyData { Model = "LB1-UM06E-1", SensitivityDb = 80, PowerW = 6 };
            var r = ModelSync.MergeSpeakers(null, new[] { Inst(1, family) }, new[] { 1 }, new[] { set }, null, new[] { Bosch() });
            SpeakerProfileMapping m = r.Groups.Single().Mapping;
            Assert.Equal(97, m.OnAxisSplDb);
            Assert.Null(m.SensitivityDb);
            Assert.Equal(6, m.TapPowerW);        // ready for when the sensitivity is entered
            Assert.Null(set.TapPowerW);          // the old settings are untouched, so Undo restores them
        }

        [Fact]
        public void Refresh_FollowsANewTapPower_UnlessTheUserChangedIt()
        {
            SpeakerTypeGroup Current(double tap) => new SpeakerTypeGroup
            {
                TypeKey = "Fam : A", FamilyData = new SpeakerFamilyData { PowerW = 6 }, Instances = { Inst(1, null) },
                Mapping = new SpeakerProfileMapping { TypeKey = "Fam : A", SensitivityDb = 90, TapPowerW = tap, OnAxisSplDb = 90 + 10 * Math.Log10(tap) }
            };
            SpeakerSyncResult Refresh(double tap) => ModelSync.MergeSpeakers(new[] { Current(tap) },
                new[] { Inst(1, new SpeakerFamilyData { PowerW = 10 }) }, new[] { 1 }, null);

            SpeakerSyncResult followed = Refresh(6);
            Assert.Equal(100, followed.Groups[0].Mapping.OnAxisSplDb, 6);
            Assert.Equal(1, followed.FamilyUpdates);

            SpeakerSyncResult kept = Refresh(3);
            Assert.Equal(3, kept.Groups[0].Mapping.TapPowerW);
            Assert.Equal(0, kept.FamilyUpdates);
        }

        [Fact]
        public void Refresh_OfATypeWithOnlyATypedPower_KeepsThePower()
        {
            var current = new SpeakerTypeGroup
            {
                TypeKey = "Fam : A", FamilyData = new SpeakerFamilyData { PowerW = 6 }, Instances = { Inst(1, null) },
                Mapping = new SpeakerProfileMapping { TypeKey = "Fam : A", TapPowerW = 3 }
            };
            var r = ModelSync.MergeSpeakers(new[] { current }, new[] { Inst(1, new SpeakerFamilyData { PowerW = 6 }) }, new[] { 1 }, null);
            Assert.Equal(3, r.Groups[0].Mapping.TapPowerW);
        }

        [Fact]
        public void LibraryEntry_FromAType_LeavesOutWhatBelongsToTheProject()
        {
            var type = new SpeakerTypeGroup
            {
                FamilyName = "Fam", TypeName = "A", FamilyData = SpeakerFamilyData.FromParameters(OfficeFamily()),
                Mapping = new SpeakerProfileMapping { TypeKey = "Fam : A", SensitivityDb = 88, TapPowerW = 6, TiltDownDeg = 20 }
            };
            SpeakerLibraryEntry e = SpeakerLibrary.FromType(type);
            Assert.Equal("Bosch LB1-UM06E-1", e.Name);
            Assert.Equal("", e.Data.TypeKey);
            Assert.Equal(0, e.Data.TiltDownDeg);
            Assert.Equal(20, type.Mapping.TiltDownDeg);

            type.FamilyData = null;
            Assert.Equal("Fam : A", SpeakerLibrary.FromType(type).Name);
            Assert.Single(SpeakerLibrary.With(new[] { e }, new SpeakerLibraryEntry { Name = "BOSCH lb1-um06e-1" }));
        }

        [Fact]
        public void Library_SameCodeFromTwoMakers_NeedsTheMaker()
        {
            var a = new SpeakerLibraryEntry { Name = "a", Manufacturer = "Bosch", Model = "C6" };
            var b = new SpeakerLibraryEntry { Name = "b", Manufacturer = "Audac", Model = "C6" };
            Assert.Null(SpeakerLibrary.FindForFamily(new[] { a, b }, new SpeakerFamilyData { Model = "C6" }));
            Assert.Same(b, SpeakerLibrary.FindForFamily(new[] { a, b }, new SpeakerFamilyData { Model = "C6", Manufacturer = "AUDAC" }));
        }

        [Fact]
        public void LibraryFile_RoundTrips_AndKeepsAnUnreadableOne()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sc_lib_" + Guid.NewGuid().ToString("N"));
            string old = SpeakerLibraryStore.FilePath;
            try
            {
                SpeakerLibraryStore.FilePath = Path.Combine(dir, "speaker-library.json");
                Assert.Empty(SpeakerLibraryStore.Load());
                Assert.True(SpeakerLibraryStore.Save(new SpeakerLibraryEntry[0], new[] { Bosch() }, out _));
                Assert.True(SpeakerLibraryStore.Save(new SpeakerLibraryEntry[0], new[] { Bosch() }, out _));   // over an existing file
                SpeakerLibraryEntry e = SpeakerLibraryStore.Load().Single();
                Assert.Equal(88, e.Data.SensitivityDb);
                Assert.Equal(ProfileSourceType.WallMounted, e.Data.ProfileSource);

                File.WriteAllText(SpeakerLibraryStore.FilePath, "{ not json");
                Assert.Empty(SpeakerLibraryStore.Load());
                Assert.True(File.Exists(Path.Combine(dir, "speaker-library.bad.json")));
            }
            finally
            {
                SpeakerLibraryStore.FilePath = old;
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        [Theory]
        [InlineData("EN_Heli_Kõlar", "Ripplaekõlar", null, true)]
        [InlineData("EN_Heli", "Õue ruupor", null, true)]
        [InlineData("Ceiling Speaker", "8 in", null, true)]
        [InlineData("Seade", "Tüüp 1", "SPEAKER", true)]
        [InlineData("EN_SIDE_Pistik_2xRJ45", "Seinal", null, false)]
        [InlineData("Thorn", "A", null, false)]
        [InlineData("Kõlari helitugevuse regulaator", "A", null, false)]
        [InlineData("Minu pere", "A", null, false)]
        public void IsSpeaker_TellsSpeakersFromSockets(string family, string type, string ifc, bool expected)
        {
            Assert.Equal(expected, SpeakerFinder.IsSpeaker(family, type, ifc, new List<string>()));
            Assert.True(SpeakerFinder.IsSpeaker(family, type, ifc, new List<string> { family }));
        }

        [Fact]
        public void InsideBoundary_TakesTheLevelsSpeakers_WallSpeakersOnTheEdgeToo()
        {
            var floor2 = new RoomPolygon
            {
                Vertices = new List<Vec2> { new Vec2(0, 0), new Vec2(10, 0), new Vec2(10, 8), new Vec2(0, 8) }, FloorElevationM = 4
            };
            SpeakerInstance S(int id, double x, double y, double level) =>
                new SpeakerInstance { ElementId = id, Position = new Vec3(x, y, level + 3), LevelElevationM = level };
            var found = SpeakerFinder.InsideBoundary(new[] { S(1, 5, 5, 4), S(2, 5, 5, 0), S(3, -0.1, 4, 4), S(4, 20, 4, 4) },
                new[] { floor2 }, out int otherLevels);
            Assert.Equal(new[] { 1, 3 }, found.Select(s => s.ElementId));
            Assert.Equal(1, otherLevels);
        }

        [Fact]
        public void Tilt_TurnsTheWallSpeakerDown_AndOnlyIt()
        {
            Vec3 f = JobInputBuilder.ResolveFacing(ProfileSourceType.WallMounted, new Vec3(0, 2, 0), 30);
            Assert.Equal(0, f.X, 9);
            Assert.Equal(Math.Cos(Math.PI / 6), f.Y, 9);
            Assert.Equal(-0.5, f.Z, 9);
            Assert.True(JobInputBuilder.ResolveFacing(ProfileSourceType.WallMounted, new Vec3(0, 2, 0), -30).Z > 0);
            Assert.Equal(new Vec3(0, 0, -1), JobInputBuilder.ResolveFacing(ProfileSourceType.SimpleConical, new Vec3(0, 2, 0), 30));
        }

        [Fact]
        public void Fingerprint_ChangesWithTheTilt_OnlyForWallSpeakers()
        {
            string Print(ProfileSourceType p, double tilt)
            {
                var a = new AnalysisArea();
                a.SpeakerGroups.Add(new SpeakerTypeGroup { TypeKey = "t", Mapping = new SpeakerProfileMapping { ProfileSource = p, TiltDownDeg = tilt } });
                return AreaFingerprint.Compute(a);
            }
            Assert.NotEqual(Print(ProfileSourceType.WallMounted, 0), Print(ProfileSourceType.WallMounted, 20));
            Assert.Equal(Print(ProfileSourceType.SimpleConical, 0), Print(ProfileSourceType.SimpleConical, 20));
        }

        [Fact]
        public void Checklist_WarnsAboutGllAndUnusedOrUnreadableDirectivityFiles()
        {
            List<PreflightItem> Check(SpeakerProfileMapping m)
            {
                var speakers = new List<SpeakerInstance> { Inst(1, null) };
                return RunPreflight.Check(new PreflightInput { Speakers = speakers, IncludedSpeakers = speakers, SpeakerTypes = { m } })
                    .Where(i => i.IsWarning).ToList();
            }
            Assert.Contains(Check(new SpeakerProfileMapping { ProfileSource = ProfileSourceType.GllFile }), i => i.Title.Contains("GLL"));
            Assert.Contains(Check(new SpeakerProfileMapping { DirectivityFilePath = "x.csv" }), i => i.Title.Contains("not used"));
            Assert.Contains(Check(new SpeakerProfileMapping { ProfileSource = ProfileSourceType.WallMounted, DirectivityFilePath = "/no/such.csv" }),
                i => i.Title.Contains("can't be read"));
            Assert.Empty(Check(new SpeakerProfileMapping { ProfileSource = ProfileSourceType.SimpleConical, OnAxisSplDb = 96 }));
            // The mounting alone is not a speaker's data
            Assert.Contains(Check(new SpeakerProfileMapping { ProfileSource = ProfileSourceType.SimpleConical }), i => i.Title.Contains("no data"));
        }
    }
}
