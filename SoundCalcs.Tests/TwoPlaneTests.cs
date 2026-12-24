using System;
using System.Collections.Generic;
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
    /// <summary>Speakers with angles of their own in the horizontal and the vertical plane: columns, line arrays, rectangular horns.</summary>
    public class TwoPlaneTests
    {
        static double[] All(double v) => Enumerable.Repeat(v, 7).ToArray();

        static SpeakerProfileMapping Type(double[] horizontal, double[] vertical, double offAxis = SpeakerProfileMapping.ColumnOffAxisDb) => new SpeakerProfileMapping
        {
            ProfileSource = ProfileSourceType.WallMounted, CoverageAngleByBandDeg = horizontal, VerticalAngleByBandDeg = vertical, OffAxisAttenuationDb = offAxis
        };

        static ISpeakerDirectivityProvider Speaker(double horizontal, double vertical, double offAxis = SpeakerProfileMapping.ColumnOffAxisDb) =>
            DirectivityProviderFactory.Create(Type(All(horizontal), All(vertical), offAxis));

        static double Db(double gain) => 20 * Math.Log10(gain);

        /// <summary>A direction <paramref name="aside"/> degrees to the left of a speaker's aim and <paramref name="up"/> above it.</summary>
        static Vec3 Dir(double aimDeg, double aside, double up)
        {
            double a = (aimDeg + aside) * Math.PI / 180, e = up * Math.PI / 180;
            return new Vec3(Math.Cos(e) * Math.Cos(a), Math.Cos(e) * Math.Sin(a), Math.Sin(e));
        }

        [Theory]
        [InlineData(94, 22)]       // LA1-UM20E-1 at 4 kHz
        [InlineData(210, 80)]      // at 1 kHz: −6 dB behind the side
        [InlineData(97, 6)]
        [InlineData(60, 100)]      // wider upwards
        [InlineData(90, 130)]
        public void EachPlane_IsMinus6AtHalfItsOwnAngle(double horizontal, double vertical)
        {
            ISpeakerDirectivityProvider p = Speaker(horizontal, vertical);
            foreach (double aim in new[] { 0.0, 35, 190 })
            {
                Vec3 facing = Dir(aim, 0, 0);
                Assert.Equal(1, p.GetDirectivityGainForBand(facing, facing, 5), 9);
                foreach (int side in new[] { -1, 1 })
                {
                    Assert.Equal(-6.02, Db(p.GetDirectivityGainForBand(facing, Dir(aim, side * horizontal / 2, 0), 5)), 2);
                    Assert.Equal(-6.02, Db(p.GetDirectivityGainForBand(facing, Dir(aim, 0, side * vertical / 2), 5)), 2);
                }
                Assert.Equal(-20, Db(p.GetDirectivityGainForBand(facing, Dir(aim, 180, 0), 5)), 1);
                // Square to the wide plane nothing but the off-axis level is left: above a standing column, beside one lying down
                Vec3 end = horizontal > vertical ? new Vec3(0, 0, 1) : Dir(aim, 90, 0);
                Assert.Equal(-20, Db(p.GetDirectivityGainForBand(facing, end, 5)), 1);
            }
        }

        [Fact]
        public void TiltedColumn_TurnsItsBeamWithIt()
        {
            ISpeakerDirectivityProvider p = Speaker(100, 20);
            Vec3 facing = Dir(30, 0, -15);
            Assert.Equal(0, Db(p.GetDirectivityGainForBand(facing, Dir(30, 0, -15), 4)), 6);
            Assert.Equal(-6.02, Db(p.GetDirectivityGainForBand(facing, Dir(30, 0, -5), 4)), 2);
            Assert.Equal(-6.02, Db(p.GetDirectivityGainForBand(facing, Dir(30, 0, -25), 4)), 2);
            // Straight ahead of the wall it is now 15° out of the beam
            Assert.True(Db(p.GetDirectivityGainForBand(facing, Dir(30, 0, 0), 4)) < -10);
        }

        [Fact]
        public void AllRoundColumn_IsAsLoudBehindItButNotAboveIt()
        {
            ISpeakerDirectivityProvider p = Speaker(360, 60);
            for (int a = 0; a < 360; a += 15) Assert.Equal(0, Db(p.GetDirectivityGainForBand(new Vec3(1, 0, 0), Dir(0, a, 0), 2)), 6);
            for (int a = 0; a < 360; a += 15) Assert.Equal(-6.02, Db(p.GetDirectivityGainForBand(new Vec3(1, 0, 0), Dir(0, a, 30), 2)), 2);
            Assert.Equal(-20, Db(p.GetDirectivityGainForBand(new Vec3(1, 0, 0), new Vec3(0, 0, 1), 2)), 1);
        }

        [Fact]
        public void SameAngleInBothPlanes_IsTheCone()
        {
            double[] angles = { 180, 180, 140, 100, 90, 70, 60 }, other = (double[])angles.Clone();
            other[6] = 20;       // only 8 kHz differs
            ISpeakerDirectivityProvider cone = DirectivityProviderFactory.Create(Type(angles, null, -12));
            ISpeakerDirectivityProvider two = DirectivityProviderFactory.Create(Type(angles, other, -12));
            Assert.IsType<SimpleConeProvider>(cone);
            Assert.IsType<TwoPlaneProvider>(two);
            Assert.IsType<SimpleConeProvider>(DirectivityProviderFactory.Create(Type(angles, (double[])angles.Clone(), -12)));
            for (int k = 0; k < 6; k++)
                for (int a = 0; a < 360; a += 25)
                    for (int e = -80; e <= 80; e += 20)
                        Assert.Equal(cone.GetDirectivityGainForBand(new Vec3(1, 0, 0), Dir(0, a, e), k), two.GetDirectivityGainForBand(new Vec3(1, 0, 0), Dir(0, a, e), k), 9);
        }

        /// <summary>Angles that differ by a degree must not sound unlike the cone of the angle between.</summary>
        [Theory]
        [InlineData(60)]
        [InlineData(100)]
        [InlineData(140)]
        public void NearlySameAngles_AreNearlyTheCone(double angle)
        {
            ISpeakerDirectivityProvider cone = Speaker(angle, angle, -12), two = Speaker(angle, angle + 1, -12);
            for (int a = 0; a < 360; a += 5)
                for (int e = -85; e <= 85; e += 5)
                {
                    double c = Db(cone.GetDirectivityGainForBand(new Vec3(1, 0, 0), Dir(0, a, e), 3)), t = Db(two.GetDirectivityGainForBand(new Vec3(1, 0, 0), Dir(0, a, e), 3));
                    Assert.InRange(t - c, -1.5, 4.5);      // past −6 dB, where no sheet says anything, the cone drops faster
                    if (c > -6) Assert.InRange(t - c, -1.0, 1.0);
                }
        }

        [Fact]
        public void Pattern_HasNoJumps()
        {
            foreach (var (h, v) in new[] { (94.0, 22.0), (210.0, 80.0), (360.0, 67.0), (60.0, 100.0), (180.0, 30.0) })
            {
                ISpeakerDirectivityProvider p = Speaker(h, v);
                for (double e = -90; e <= 90; e += 1)
                    for (double a = 0; a < 360; a += 5)
                    {
                        double here = p.GetDirectivityGainForBand(new Vec3(1, 0, 0), Dir(0, a, e), 3);
                        Assert.InRange(here, 0.1 - 1e-9, 1 + 1e-9);
                        Assert.InRange(Math.Abs(here - p.GetDirectivityGainForBand(new Vec3(1, 0, 0), Dir(0, a, Math.Min(90, e + 1)), 3)), 0, 0.12);
                        Assert.InRange(Math.Abs(here - p.GetDirectivityGainForBand(new Vec3(1, 0, 0), Dir(0, a + 1, e), 3)), 0, 0.05);
                    }
            }
        }

        // ------------------------------------------------------------------ against the maker's measurements

        /// <summary>
        /// Horizontal angle, vertical angle and Q factor per octave as Bosch prints them for LBC3200/00 (V7), LBC3201/00 (V9)
        /// and LBC3210/00 (V10), where the horizontal angle has an edge. Q says how much sound goes elsewhere: exactly what feeds
        /// the reverberant field.
        /// </summary>
        static readonly double[][] BoschQ =
        {
            new[] { 220, 70, 4.5 }, new[] { 190, 32, 11.6 }, new[] { 130, 18, 25.7 }, new[] { 100, 10, 58.9 },
            new[] { 210, 50, 6.5 }, new[] { 192, 33, 12.6 }, new[] { 132, 22, 23.4 }, new[] { 100, 12, 53.3 },
            new[] { 180, 60, 2.7 }, new[] { 170, 55, 6.3 }, new[] { 160, 34, 10.8 }, new[] { 90, 18, 22.6 }, new[] { 60, 10, 32.3 }
        };

        static double RmsAgainstBosch(Func<double, double, ISpeakerDirectivityProvider> speaker) =>
            Math.Sqrt(BoschQ.Average(r => Math.Pow(10 * Math.Log10(SPLCalculator.DirectivityQ(speaker(r[0], r[1]), new Vec3(1, 0, 0), 3) / r[2]), 2)));

        [Fact]
        public void RadiatedPower_AgreesWithTheQFactorsOfTheSheets()
        {
            double column = RmsAgainstBosch((h, v) => Speaker(h, v));
            Assert.InRange(column, 0, 1.6);
            // The cone of the mean angle, which is what a column was calculated as before
            double before = RmsAgainstBosch((h, v) => new SimpleConeProvider(90, 60, -12, All(Math.Sqrt(h * v))));
            Assert.True(before > 2 * column, $"{before:0.0} dB before, {column:0.0} dB now");
            // The starting value for columns is the best whole step
            foreach (double other in new[] { -12.0, -16, -25, -30 }) Assert.True(RmsAgainstBosch((h, v) => Speaker(h, v, other)) > column);
        }

        /// <summary>A beam 6° high must not fall between the steps of the sum, however the column is tilted.</summary>
        [Fact]
        public void NarrowBeam_IsAddedUpFinely()
        {
            var p = (TwoPlaneProvider)Speaker(97, 6);
            double exact = 0;
            const int n = 1440, m = 360;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < m; j++)
                {
                    double e = -90 + (i + 0.5) * 180 / n, g = p.GetDirectivityGainForBand(new Vec3(1, 0, 0), Dir(0, j + 0.5, e), 6);
                    exact += g * g * Math.Cos(e * Math.PI / 180) * (Math.PI / n) * (2 * Math.PI / m);
                }
            foreach (double tilt in new[] { 0.0, 3, 10, 25 })
                Assert.InRange(10 * Math.Log10(SPLCalculator.DirectivityQ(p, Dir(20, 0, -tilt), 6) / (4 * Math.PI / exact)), -0.15, 0.15);
        }

        // ------------------------------------------------------------------ data

        [Fact]
        public void CeilingSpeaker_IsCalculatedWithTheMean()
        {
            SpeakerProfileMapping m = Type(All(120), All(80), -12);
            m.ProfileSource = ProfileSourceType.SimpleConical;
            ISpeakerDirectivityProvider p = DirectivityProviderFactory.Create(m), cone = new SimpleConeProvider(90, 60, -12, All(98));
            var down = new Vec3(0, 0, -1);
            for (int a = 0; a < 360; a += 30) Assert.Equal(cone.GetDirectivityGainForBand(down, Dir(0, a, -50), 4), p.GetDirectivityGainForBand(down, Dir(0, a, -50), 4), 9);
        }

        [Fact]
        public void OffAxisLevel_FollowsTheAnglesUntilTheUserSetsIt()
        {
            var m = new SpeakerProfileMapping();
            var column = new SpeakerSheet { HorizontalDeg = new double?[] { null, null, null, 210, null, 94, null }, VerticalDeg = new double?[] { null, null, null, 80, null, 22, null } };
            column.FillData(m);
            Assert.True(m.IsColumn);
            Assert.Equal(-20, m.OffAxisAttenuationDb);
            Assert.Equal(new double[] { 80, 80, 80, 80, 51, 22, 22 }, m.VerticalAngleByBandDeg);
            new SpeakerSheet { HorizontalDeg = new double?[] { null, null, null, 120, null, 60, null } }.FillData(m);
            Assert.Null(m.VerticalAngleByBandDeg);
            Assert.Equal(-12, m.OffAxisAttenuationDb);
            m.OffAxisAttenuationDb = -15;
            column.FillData(m);
            Assert.Equal(-15, m.OffAxisAttenuationDb);

            // A cone somebody set to −20 dB is no column
            var cone = new SpeakerProfileMapping { OffAxisAttenuationDb = -20 };
            new SpeakerSheet { HorizontalDeg = new double?[] { null, null, null, 120, null, 60, null } }.FillData(cone);
            Assert.Equal(-20, cone.OffAxisAttenuationDb);
        }

        [Fact]
        public void SpeakersPage_VerticalAngles()
        {
            var type = new SpeakerTypeGroup { TypeKey = "F : A", FamilyName = "F", TypeName = "A" };
            var vm = new SpeakerGroupViewModel(type);
            Assert.False(vm.Vertical.HasValues);
            vm.Vertical[5] = "22";                       // typed first: the other bands and the horizontal plane start from the cone
            Assert.Equal(120, type.Mapping.CoverageAngleByBandDeg[5]);
            Assert.Equal(new double[] { 120, 120, 120, 120, 120, 22, 120 }, type.Mapping.VerticalAngleByBandDeg);
            Assert.Equal(-20, vm.OffAxisAttenuationDb);
            vm.ClearVertical();
            Assert.False(vm.Vertical.HasValues);
            Assert.True(vm.Coverage.HasValues);
            Assert.Equal(-12, vm.OffAxisAttenuationDb);
            vm.Coverage[4] = "90";
            Assert.Equal("90", vm.Coverage[4]);
            vm.ClearCoverage();
            Assert.True(type.Mapping.IsDefault);
        }

        [Fact]
        public void VerticalAngles_ChangeTheFingerprintTheProductAndTheComparison()
        {
            AnalysisArea Area(SpeakerProfileMapping m) => new AnalysisArea { SpeakerGroups = { new SpeakerTypeGroup { TypeKey = "F : A", Mapping = m } } };
            SpeakerProfileMapping one = Type(All(120), null), same = Type(All(120), All(120)), two = Type(All(120), All(40));
            Assert.Equal(AreaFingerprint.Compute(Area(one)), AreaFingerprint.Compute(Area(same)));
            Assert.NotEqual(AreaFingerprint.Compute(Area(one)), AreaFingerprint.Compute(Area(two)));

            SpeakerLibraryEntry column = SpeakerCatalogue.All.Single(e => e.Model == "LA1-UM40E-1");
            SpeakerProfileMapping used = SpeakerLibrary.Apply(column, null);
            Assert.True(SpeakerLibrary.HasProductData(used));
            Assert.NotSame(column.Data.VerticalAngleByBandDeg, used.VerticalAngleByBandDeg);
            used.VerticalAngleByBandDeg[5] = 20;
            Assert.False(SpeakerLibrary.HasProductData(used));
            Assert.Equal(12, column.Data.VerticalAngleByBandDeg[5]);

            // Saved to the library with that change: both planes go along, the sheet's note does not
            SpeakerLibraryEntry saved = SpeakerLibrary.FromType(new SpeakerTypeGroup { TypeKey = "F : A", FamilyName = "F", TypeName = "A", Mapping = used }, SpeakerCatalogue.All);
            Assert.Equal(20, saved.Sheet.VerticalDeg[5]);
            Assert.Equal(92, saved.Sheet.HorizontalDeg[5]);
            Assert.True(saved.Data.IsColumn);
        }

        [Fact]
        public void OwnColumnSavedBefore_GetsBothPlanes()
        {
            SpeakerLibraryEntry e = SpeakerCatalogue.All.Single(x => x.Model == "LA1-UM20E-1");
            SpeakerProfileMapping old = e.Data.Clone();
            old.CoverageAngleByBandDeg = old.MeanCoverageDeg();
            old.VerticalAngleByBandDeg = null;
            old.OffAxisAttenuationDb = -12;
            var own = new SpeakerLibraryEntry { Name = "Mine", Data = old, Sheet = e.Sheet.Clone() };
            SpeakerProfileMapping changed = old.Clone();
            own.TakeBothPlanes();
            Assert.Equal(e.Data.CoverageAngleByBandDeg, own.Data.CoverageAngleByBandDeg);
            Assert.Equal(e.Data.VerticalAngleByBandDeg, own.Data.VerticalAngleByBandDeg);
            Assert.Equal(-20, own.Data.OffAxisAttenuationDb);

            // Angles the user changed since stay as they are
            changed.CoverageAngleByBandDeg[3] = 77;
            own = new SpeakerLibraryEntry { Name = "Mine", Data = changed, Sheet = e.Sheet.Clone() };
            own.TakeBothPlanes();
            Assert.Null(own.Data.VerticalAngleByBandDeg);
        }

        [Fact]
        public void StoredMapping_KeepsBothPlanes()
        {
            string json = JsonConvert.SerializeObject(Type(All(100), All(20)), SettingsStore.JsonSettings);
            Assert.DoesNotContain("IsColumn", json);
            Assert.DoesNotContain("HasTwoPlanes", json);
            Assert.Equal(All(20), JsonConvert.DeserializeObject<SpeakerProfileMapping>(json, SettingsStore.JsonSettings).VerticalAngleByBandDeg);
        }

        [Fact]
        public void ColumnWithTheCeilingProfile_IsWarnedAbout()
        {
            SpeakerProfileMapping m = SpeakerLibrary.Apply(SpeakerCatalogue.All.Single(e => e.Model == "LBC3200/00"), new SpeakerProfileMapping { TypeKey = "F : A" });
            bool Warned() => RunPreflight.Check(new PreflightInput { IncludedSpeakers = { new SpeakerInstance() }, SpeakerTypes = new List<SpeakerProfileMapping> { m } }).Any(i => i.Title.StartsWith("Column speaker"));
            Assert.False(Warned());
            m.ProfileSource = ProfileSourceType.SimpleConical;
            Assert.True(Warned());
        }

        [Fact]
        public void Library_ShowsBothPlanes()
        {
            var item = new SpeakerLibraryItem(SpeakerCatalogue.All.Single(e => e.Model == "LA1-UM20E-1"));
            Assert.Equal("210×80° / 94×22°", item.AnglesText);
            Assert.Equal(new[] { "dB", "Horiz. °", "Vert. °" }, item.Bands.Select(b => b.Name));
            Assert.Contains(item.Values, v => v.Key == "Outside the beam" && v.Value.StartsWith("20 dB"));
            SpeakerPolar p = item.Polar();
            Assert.True(p.HasTwoPlanes);
            SpeakerPolarCurve at4k = p.Curves[3];
            Assert.InRange(at4k.VerticalDb[5], -6, -4);        // 10° of the 11° half angle
            Assert.InRange(at4k.AttenuationDb[23], -6.1, -5.5);  // 46° of 47°
            Assert.False(new SpeakerLibraryItem(SpeakerCatalogue.All.Single(e => e.Model == "LBC3086/41")).Polar().HasTwoPlanes);
        }
    }
}
