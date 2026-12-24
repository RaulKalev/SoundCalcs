using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Xunit;
using SoundCalcs.Compute;
using SoundCalcs.Domain;

namespace SoundCalcs.Tests
{
    /// <summary>
    /// Regression tests for acoustic-model bugs found with the headless harness:
    /// spurious wall blocking near walls, reflections using plan distance, reverberant
    /// field missing from SPL / double-counted in STI, C80 using the 50 ms split, and
    /// the directivity step behind speakers.
    /// </summary>
    public class PhysicsRegressionTests
    {
        private static readonly double[] Anechoic = Enumerable.Repeat(1.0, 7).ToArray();

        private static ComputeSource Omni(double x, double y, double z, double spl = 90) => new ComputeSource
        {
            Position = new Vec3(x, y, z),
            FacingDirection = new Vec3(0, 0, -1),
            Profile = new SpeakerProfileMapping { ProfileSource = ProfileSourceType.SimpleOmni, OnAxisSplDb = spl }
        };

        private static ComputeWall Wall(double x1, double y1, double x2, double y2, int stc, double[] absorption = null) =>
            new ComputeWall { Start = new Vec2(x1, y1), End = new Vec2(x2, y2), StcRating = stc, HalfThicknessM = 0.05, AbsorptionByBand = absorption };

        private static RoomPolygon Room(double x0, double y0, double x1, double y1, double enclosure) => new RoomPolygon
        {
            Vertices = { new Vec2(x0, y0), new Vec2(x1, y0), new Vec2(x1, y1), new Vec2(x0, y1) },
            EnclosureRatio = enclosure,
            CeilingHeightM = 3.0
        };

        private static (List<ReceiverResult> R, List<ReceiverBandData> B) Run(
            List<ComputeSource> sources, List<Vec3> receivers, List<ComputeWall> walls = null,
            List<RoomPolygon> rooms = null, CalculationQuality quality = CalculationQuality.Draft, double rt60 = 0.5)
        {
            var input = new AcousticJobInput
            {
                Sources = sources,
                Receivers = receivers.Select((p, i) => new ReceiverPoint(p, i) { RoomIndex = rooms != null ? 0 : -1 }).ToList(),
                Walls = walls ?? new List<ComputeWall>(),
                Rooms = rooms ?? new List<RoomPolygon>(),
                Environment = new EnvironmentSettings
                {
                    RT60ByBand = Enumerable.Repeat(rt60, 7).ToArray(),
                    BackgroundNoiseByBand = Enumerable.Repeat(20.0, 7).ToArray()
                },
                Quality = quality
            };
            return new SPLCalculator().Calculate(input, CancellationToken.None, null);
        }

        [Fact]
        public void WallBeyondTheReceiver_DoesNotBlock()
        {
            // Wall along y = −5 from x = −10 to 10. Receiver at (−9.7, −4.7): the infinite line
            // through speaker and receiver crosses the wall just beyond the receiver, which
            // used to count as blocked (≈60 dB loss).
            var walls = new List<ComputeWall> { Wall(-10.1, -5, 10.1, -5, 50, Anechoic) };
            var (res, _) = Run(new List<ComputeSource> { Omni(-5, 0, 1.2) },
                new List<Vec3> { new Vec3(-9.7, -4.7, 1.2) }, walls);

            double d = Math.Sqrt(4.7 * 4.7 * 2);
            double freeField = 90 - 20 * Math.Log10(d);
            Assert.InRange(res[0].SplDb, freeField - 0.3, freeField + 0.1);
        }

        [Fact]
        public void WallBehindAWallMountedSpeaker_BlocksAtEveryDistance()
        {
            // Speaker 10 cm in front of an STC 50 wall. Crossings near the path's ends used to be ignored
            // as a fraction (2 %) of the path, so beyond ~5 m the room behind got the direct sound unblocked.
            var walls = new List<ComputeWall> { Wall(0, -30, 0, 30, 50, Anechoic) };
            var receivers = new List<Vec3> { new Vec3(-2, 0, 1.2), new Vec3(-10, 0, 1.2), new Vec3(-25, 0, 1.2) };
            var (res, _) = Run(new List<ComputeSource> { Omni(0.1, 0, 1.2) }, receivers, walls);
            for (int i = 0; i < receivers.Count; i++)
            {
                double freeField = 90 - 20 * Math.Log10(0.1 - receivers[i].X);
                Assert.True(res[i].SplDb < freeField - 30, $"{receivers[i]}: {res[i].SplDb} dB, free field {freeField:F1} dB");
            }
        }

        [Theory]
        [InlineData(0.012)]
        [InlineData(0.018)]
        [InlineData(-0.018)]
        [InlineData(0.04)]
        public void TwoWallsOverlappingBesideEachOther_LetNoReflectionThrough(double stepM)
        {
            // A wall that goes on as another model's, its line a little to the side, their ends overlapping: a path
            // bouncing to and fro between the two used to come out behind them without paying for either
            var receivers = Enumerable.Range(0, 25).Select(i => new Vec3(8, -0.3 + 0.025 * i, 1.2)).ToList();
            var source = new List<ComputeSource> { Omni(0, 0, 1.2) };
            var (one, _) = Run(source, receivers, new List<ComputeWall> { Wall(5, -30, 5, 30, 50) }, quality: CalculationQuality.Full);
            var (two, _) = Run(source, receivers, new List<ComputeWall> { Wall(5, -30, 5, 0.1, 50), Wall(5 + stepM, -0.1, 5 + stepM, 30, 50) },
                quality: CalculationQuality.Full);
            for (int i = 0; i < receivers.Count; i++)
                Assert.True(two[i].SplDb < one[i].SplDb + 0.5, $"{receivers[i]}: {two[i].SplDb} dB, one wall {one[i].SplDb} dB");
        }

        [Fact]
        public void SpeakerInsideAThickWall_IsNotBlockedByIt_AlongTheWall()
        {
            // An in-wall speaker 5 cm in front of the centreline of a 300 mm wall, listener along the wall
            var walls = new List<ComputeWall> { Wall(0, -30, 0, 30, 50, Anechoic) };
            walls[0].HalfThicknessM = 0.15;
            var (res, _) = Run(new List<ComputeSource> { Omni(0.05, 0, 1.2) }, new List<Vec3> { new Vec3(0.4, 6, 1.2) }, walls);
            double freeField = 90 - 20 * Math.Log10(Math.Sqrt(0.35 * 0.35 + 36));
            Assert.InRange(res[0].SplDb, freeField - 0.5, freeField + 0.1);
        }

        [Fact]
        public void ReverberantField_UsesTheDirectivityOfEachBand()
        {
            // A cone beams at high frequencies and is nearly omni at low ones; the reverberant field is fed by
            // the power radiated in each band. One broadband Q (4 for this cone) put 5 dB too little reverberant
            // energy at 125 Hz and 4 dB too much at 8 kHz.
            var cone = new SimpleConeProvider(90, 60, -12);
            var down = new Vec3(0, 0, -1);
            Assert.Equal(1.0, SPLCalculator.DirectivityQ(new SimpleOmniProvider(90), down, 3), 2);
            double q125 = SPLCalculator.DirectivityQ(cone, down, 0), q8k = SPLCalculator.DirectivityQ(cone, down, 6);
            Assert.InRange(q125, 1.1, 1.6);
            Assert.InRange(q8k, 9, 13);
            for (int k = 1; k < 7; k++)
                Assert.True(SPLCalculator.DirectivityQ(cone, down, k) > SPLCalculator.DirectivityQ(cone, down, k - 1));
            // Orientation does not change Q
            Assert.Equal(SPLCalculator.DirectivityQ(cone, down, 4), SPLCalculator.DirectivityQ(cone, new Vec3(1, 0, 0), 4), 1);
        }

        [Fact]
        public void ReflectedPath_ThroughAPartition_PaysItsTl()
        {
            // 16 × 8 m, STC 55 partition at x = 10. Second-order path: speaker → through the partition → east wall →
            // back off the partition's far face → listener. Reflecting walls used to be skipped on every leg, so
            // the crossing on the first leg was free and ~40 dB leaked into the small room (8 kHz at 42 dB).
            var walls = new List<ComputeWall>
            {
                Wall(-0.1, 0, 16.1, 0, 55), Wall(16, -0.1, 16, 8.1, 55), Wall(16.1, 8, -0.1, 8, 55),
                Wall(0, 8.1, 0, -0.1, 55), Wall(10, -0.1, 10, 8.1, 55)
            };
            var (res, _) = Run(new List<ComputeSource> { Omni(5, 4, 1.5) }, new List<Vec3> { new Vec3(13.3, 3.8, 1.2) },
                walls, quality: CalculationQuality.Full);
            // In front: ≈ 90 − 8.5 (band share) − 20·log(8.3) ≈ 63 dB at 8 kHz; the partition takes 54 dB
            Assert.True(res[0].SplDbByBand[6] < 20, $"8 kHz behind the partition: {res[0].SplDbByBand[6]} dB");
        }

        private static ComputeSource WallSpeaker(double x, double y, double z, Vec3 facing) => new ComputeSource
        {
            Position = new Vec3(x, y, z),
            FacingDirection = facing,
            Profile = new SpeakerProfileMapping { ProfileSource = ProfileSourceType.WallMounted, OnAxisSplDb = 90, ConeHalfAngleDeg = 60, OffAxisAttenuationDb = -12 }
        };

        [Fact]
        public void WallSpeakerExactlyOnThePartitionLine_DoesNotRadiateThroughIt()
        {
            // Detail line traced along the face the speaker hangs on: the speaker is on the line, facing away
            var walls = new List<ComputeWall> { Wall(0, -20, 0, 20, 50, Anechoic) };
            var receivers = new List<Vec3> { new Vec3(4, 0, 1.2), new Vec3(-4, 0, 1.2) };
            var (res, _) = Run(new List<ComputeSource> { WallSpeaker(0, 0, 2.5, new Vec3(1, 0, 0)) }, receivers, walls);
            Assert.True(res[0].SplDb - res[1].SplDb > 30, $"in front {res[0].SplDb} dB, behind {res[1].SplDb} dB");
        }

        [Fact]
        public void ReflectionAtAJunction_IsNotALeak()
        {
            // Partition x = 8 meets the wall y = 6 exactly where a second-order path (walls x = 0, y = 6) would bounce
            var walls = new List<ComputeWall>
            {
                Wall(-0.1, 0, 16.1, 0, 50), Wall(16, -0.1, 16, 6.1, 50), Wall(16.1, 6, -0.1, 6, 50),
                Wall(0, 6.1, 0, -0.1, 50), Wall(8, -0.1, 8, 6.1, 50)
            };
            // Receivers on the line from the image (−4, 9) through the corner (8, 6)
            var receivers = Enumerable.Range(1, 6).Select(i => new Vec3(8 + 0.5 * i, 6 - 0.125 * i, 1.2)).ToList();
            var (res, _) = Run(new List<ComputeSource> { Omni(4, 3, 1.2) }, receivers, walls, quality: CalculationQuality.Full);
            double spread = res.Max(r => r.SplDbByBand[3]) - res.Min(r => r.SplDbByBand[3]);
            Assert.True(spread < 6, $"1 kHz behind the partition varies by {spread:F1} dB");
        }

        [Fact]
        public void CollinearWallPieces_AreCrossedOnce()
        {
            // A partition drawn as two lines meeting at y = 0: their extended ends overlap there
            // (long walls: diffraction around far ends must not matter)
            var one = new List<ComputeWall> { Wall(0, -1000, 0, 1000, 40, Anechoic) };
            var two = new List<ComputeWall> { Wall(0, -1000, 0, 0.1, 40, Anechoic), Wall(0, -0.1, 0, 1000, 40, Anechoic) };
            var at = new List<Vec3> { new Vec3(3, 0, 1.2) };
            var (a, _) = Run(new List<ComputeSource> { Omni(-3, 0, 1.2) }, at, one);
            var (b, _) = Run(new List<ComputeSource> { Omni(-3, 0, 1.2) }, at, two);
            Assert.Equal(a[0].SplDbByBand[3], b[0].SplDbByBand[3], 1);
        }

        [Fact]
        public void ColumnFacePartlyOnAWallLine_DoesNotReflect()
        {
            // A 1 m column face at the end of a wall, 0.4 m of it on the wall's line. The 0.6 m left of the face after the
            // overlap is removed belongs to the column: it blocks sound but is no mirror.
            ComputeWall Face(double y1, double y2)
            {
                ComputeWall f = Wall(5, y1, 5, y2, 50);
                f.IsObstacle = true;
                return f;
            }
            ComputeWall wall = Wall(5, -4, 5, 0, 50);
            var at = new List<Vec3> { new Vec3(3, 0.9, 1.2) };   // the bounce off the open part of the face would land here
            var (overlapping, _) = Run(new List<ComputeSource> { Omni(3, -0.3, 1.2) }, at, new List<ComputeWall> { wall, Face(-0.4, 0.6) });
            var (separate, _) = Run(new List<ComputeSource> { Omni(3, -0.3, 1.2) }, at, new List<ComputeWall> { wall, Face(0, 0.6) });
            for (int k = 0; k < 7; k++)
                Assert.Equal(separate[0].SplDbByBand[k], overlapping[0].SplDbByBand[k], 6);
        }

        [Fact]
        public void WallCutByAnOverlap_KeepsAllItsProperties()
        {
            var cut = new ComputeWall
            {
                Start = new Vec2(0, 3), End = new Vec2(0, 9), StcRating = 41, HalfThicknessM = 0.17, HeightM = 2.6,
                BaseElevationM = 3.3, IsObstacle = true, AbsorptionByBand = Enumerable.Repeat(0.3, 7).ToArray(),
                InsulationByBand = Enumerable.Repeat(38.0, 7).ToArray()
            };
            List<ComputeWall> result = JobInputBuilder.RemoveCollinearOverlaps(new List<ComputeWall> { Wall(0, 0, 0, 5, 50), cut });
            Assert.Equal(2, result.Count);
            Assert.Equal(5, result[1].Start.Y, 6);
            Assert.Equal(9, result[1].End.Y, 6);

            // Every property, so that one added to ComputeWall later can't be forgotten: it must be set above and copied
            var plain = new ComputeWall();
            foreach (System.Reflection.PropertyInfo p in typeof(ComputeWall).GetProperties())
            {
                if (p.Name == nameof(ComputeWall.Start) || p.Name == nameof(ComputeWall.End)) continue;
                Assert.False(Equals(p.GetValue(plain), p.GetValue(cut)), $"set {p.Name} in this test");
                Assert.Equal(p.GetValue(cut), p.GetValue(result[1]));
            }
        }

        [Fact]
        public void BarronTail_StartsWhereTheExplicitReflectionsLeaveOff()
        {
            // 20 × 12 × 3 m, T = 1 s, omni at mid height, listener 8 m away (image sources + Barron remainder, no lattice).
            // C80 of the reflected part must follow Barron's decay: the explicit reflections are its head, so the
            // remainder is its later part, not a new decay from the direct sound (that made C80 up to 5 dB too high).
            var room = Room(0, 0, 20, 12, 1.0);
            var input = new AcousticJobInput
            {
                Sources = new List<ComputeSource> { Omni(6, 6, 1.5) },
                Receivers = new List<ReceiverPoint> { new ReceiverPoint(new Vec3(14, 6, 1.5), 0) { RoomIndex = 0 } },
                Walls = new List<ComputeWall> { Wall(0, 0, 20, 0, 50), Wall(20, 0, 20, 12, 50), Wall(20, 12, 0, 12, 50), Wall(0, 12, 0, 0, 50) },
                Rooms = new List<RoomPolygon> { room },
                Environment = new EnvironmentSettings
                {
                    RT60ByBand = Enumerable.Repeat(1.0, 7).ToArray(), BackgroundNoiseByBand = Enumerable.Repeat(-50.0, 7).ToArray(),
                    UseRoomShapeModel = false
                },
                Quality = CalculationQuality.Full
            };
            var (results, bands) = new SPLCalculator().Calculate(input, CancellationToken.None, null);
            STICalculator.ComputeC80D50(results, bands);

            // Barron: direct 1/r², reflected R·e^(−t0/τ) with R = 16π/A (omni), of which 1 − e^(−0.08/τ) within 80 ms
            double c = 331.3 + 0.606 * 20, tau = 1.0 / 13.82, r = 8, t0 = r / c;
            double a = 0.161 * 20 * 12 * 3 / 1.0;
            double reflected = 16 * Math.PI / a * Math.Exp(-t0 / tau);
            double early = 1 / (r * r) + reflected * (1 - Math.Exp(-0.08 / tau));
            double late = reflected * Math.Exp(-0.08 / tau);
            double expected = 10 * Math.Log10(early / late);
            Assert.InRange(results[0].C80Db, expected - 1.0, expected + 1.0);
        }

        [Fact]
        public void PathGrazingPastWallEnd_AtACornerGap_StillBlocks()
        {
            // Wall x = 0 from y = −5 to y = 1.00 whose end meets a second wall (y = 1.1): a
            // detail-line gap at a corner. The path from (−2, 1.03) to (2, 1.03) passes 3 cm
            // above the end (half-thickness 5 cm) → bridged gap, counts as blocked.
            var walls = new List<ComputeWall>
            {
                Wall(0, -5, 0, 1.0, 40, Anechoic),
                Wall(0, 1.1, -5, 1.1, 40, Anechoic),
            };
            var (res, _) = Run(new List<ComputeSource> { Omni(-2, 1.03, 1.2) },
                new List<Vec3> { new Vec3(2, 1.03, 1.2) }, walls);
            Assert.True(res[0].SplDb < 90 - 20 * Math.Log10(4) - 15, $"got {res[0].SplDb}");
        }

        [Fact]
        public void PathGrazingPastAFreeWallEnd_LosesAboutFiveDb()
        {
            // Same path past a free-standing wall's end: at the shadow boundary diffraction
            // around the edge gives ≈ 5 dB (Kurze–Anderson / Maekawa, N → 0), not the wall's TL.
            var walls = new List<ComputeWall> { Wall(0, -5, 0, 1.0, 40, Anechoic) };
            var (res, _) = Run(new List<ComputeSource> { Omni(-2, 1.03, 1.2) },
                new List<Vec3> { new Vec3(2, 1.03, 1.2) }, walls);
            double freeField = 90 - 20 * Math.Log10(4);
            Assert.InRange(freeField - res[0].SplDb, 4.0, 7.0);
        }

        [Theory]
        [InlineData(0.0, 5.0)]
        [InlineData(1.0, 13.1)]      // 5 + 20·log10(√(2π)/tanh√(2π)) = 13.10
        [InlineData(-0.1, 2.9)]      // bright zone: 5 + 20·log10(√(0.2π)/tan√(0.2π))
        [InlineData(-0.2, 0.0)]      // bright zone ends
        [InlineData(100.0, 25.0)]    // capped
        public void DiffractionAttenuation_FollowsKurzeAnderson(double n, double expectedDb)
        {
            Assert.Equal(expectedDb, SPLCalculator.DiffractionAttenuationDb(n == 0 ? 1e-12 : n), 1);
        }

        [Fact]
        public void LowScreen_BlocksBelowItsTop_AndSoundGoesOverIt()
        {
            // 1.19 m screen between a 1.2 m-high source and receiver 4 m apart: the path clears
            // its top by 1 cm → bright-zone diffraction ≈ 5 dB, not the screen's STC. A 3 m high
            // speaker's path to the receiver passes well over the screen → no loss.
            var screen = new ComputeWall
            {
                Start = new Vec2(0, -20), End = new Vec2(0, 20), StcRating = 30,
                HalfThicknessM = 0.05, HeightM = 1.19, AbsorptionByBand = Anechoic
            };
            var recv = new List<Vec3> { new Vec3(2, 0, 1.2) };
            double freeField = 90 - 20 * Math.Log10(4);
            var low = Run(new List<ComputeSource> { Omni(-2, 0, 1.2) }, recv, new List<ComputeWall> { screen }).R[0];
            Assert.InRange(freeField - low.SplDb, 4.0, 7.0);

            var high = Run(new List<ComputeSource> { Omni(-2, 0, 3.0) }, recv, new List<ComputeWall> { screen }).R[0];
            double d = Math.Sqrt(16 + 1.8 * 1.8);
            Assert.InRange(high.SplDb, 90 - 20 * Math.Log10(d) - 0.1, 90 - 20 * Math.Log10(d) + 0.01);
        }

        [Fact]
        public void WallReflection_UsesThreeDimensionalPathLength()
        {
            // Source at 3 m, receiver at 1.2 m, a fully reflective wall 2 m to the side.
            // Mirror-image path: plan length 4 m, height difference 1.8 m → 4.39 m.
            var reflective = Enumerable.Repeat(0.0, 7).ToArray();
            var walls = new List<ComputeWall> { Wall(-2, -50, -2, 50, 0, reflective) };
            var withWall = Run(new List<ComputeSource> { Omni(0, 0, 3) }, new List<Vec3> { new Vec3(0, 0, 1.2) }, walls).R[0];
            var without = Run(new List<ComputeSource> { Omni(0, 0, 3) }, new List<Vec3> { new Vec3(0, 0, 1.2) }).R[0];

            double reflected = Math.Pow(10, withWall.SplDb / 10) - Math.Pow(10, without.SplDb / 10);
            double expected = Math.Pow(10, 9) / (4 * 4 + 1.8 * 1.8); // air loss negligible at 4 m
            Assert.InRange(10 * Math.Log10(reflected), 10 * Math.Log10(expected) - 0.3, 10 * Math.Log10(expected) + 0.1);
        }

        [Fact]
        public void ReverberantField_RaisesFarFieldSpl_ToBarronLevel()
        {
            // 20×20 m closed room, RT60 1 s, omni at the centre, receiver 9 m away.
            var room = Room(-10, -10, 10, 10, 1.0);
            var src = new List<ComputeSource> { Omni(0, 0, 1.2) };
            var recv = new List<Vec3> { new Vec3(9, 0, 1.2) };
            var open = Run(src, recv).R[0];
            var closed = Run(src, recv, rooms: new List<RoomPolygon> { room }, rt60: 1.0).R[0];

            double vol = 400 * 3.0, sabineA = 0.161 * vol / 1.0;
            double c = 331.3 + 0.606 * 20;
            double barron = Math.Pow(10, 9) * 16 * Math.PI / sabineA * Math.Exp(-13.82 * 9 / (c * 1.0));
            double expected = 10 * Math.Log10(Math.Pow(10, open.SplDb / 10) + barron);
            Assert.InRange(closed.SplDb, expected - 0.1, expected + 0.1);
            Assert.True(closed.SplDb > open.SplDb + 5, $"reverberant field should dominate at 9 m: {open.SplDb} → {closed.SplDb}");
        }

        [Fact]
        public void ReverberantField_IsNotDoubleCountedInSti()
        {
            // Speech 30 dB above noise; RT60 0.5 s. The old model treated the reverberant energy
            // both as MTF decay and as noise and put STI in the "poor" range.
            var room = Room(-10, -10, 10, 10, 1.0);
            var (res, bd) = Run(new List<ComputeSource> { Omni(0, 0, 1.2) },
                new List<Vec3> { new Vec3(9, 0, 1.2) }, rooms: new List<RoomPolygon> { room });
            STICalculator.Calculate(res, bd, Enumerable.Repeat(20.0, 7).ToArray(), Enumerable.Repeat(0.5, 7).ToArray());
            Assert.InRange(res[0].Sti, 0.65, 0.85);
        }

        [Fact]
        public void SpeakerResponse_IsNormalised_BroadbandLevelUnchanged()
        {
            // A strongly shaped response must not change the broadband on-axis level at 1 m.
            var shaped = Omni(0, 0, 1.2);
            shaped.Profile.SpectrumShapeByBand = new double[] { -12, -5, -1, 0, 0, -2, -6 };
            var (res, _) = Run(new List<ComputeSource> { shaped }, new List<Vec3> { new Vec3(1, 0, 1.2) });
            Assert.InRange(res[0].SplDb, 89.9, 90.0);   // only air absorption over 1 m
            // …and the band levels follow the shape (1 kHz vs 125 Hz: 12 dB apart)
            Assert.InRange(res[0].SplDbByBand[3] - res[0].SplDbByBand[0], 11.9, 12.1);
        }

        [Fact]
        public void StiSignal_IsIecSpeechThroughSpeakerResponse()
        {
            // Flat speaker, 1 m: STI band energies follow the IEC male speech spectrum,
            // normalised to the speaker's broadband level; SPL stays flat.
            var (res, bd) = Run(new List<ComputeSource> { Omni(0, 0, 1.2) }, new List<Vec3> { new Vec3(1, 0, 1.2) });
            double[] e = Enumerable.Range(0, 7).Select(k => bd[0].EarlyLinearByBand[k] + bd[0].LateLinearByBand[k]).ToArray();
            double[] speech = OctaveBands.EnergyFractions(OctaveBands.MaleSpeechSpectrumDb);
            double total = e.Sum();
            for (int k = 0; k < 5; k++)   // below 4 kHz air absorption over 1 m is negligible
                Assert.InRange(e[k] / total, speech[k] * 0.995, speech[k] * 1.005);
            Assert.InRange(10 * Math.Log10(total), 89.9, 90.0);
            Assert.InRange(res[0].SplDbByBand[3] - res[0].SplDbByBand[0], -0.05, 0.05);
        }

        private static double[] A(WallAbsorptionPreset p) => OctaveBands.AbsorptionPresets[p];

        [Fact]
        public void Rt60FromGeometry_ClosedBox_MatchesHandCalculation()
        {
            // 10 × 8 × 3 m, concrete walls fully on the perimeter, concrete floor, plasterboard ceiling.
            var walls = new[] { (36.0, A(WallAbsorptionPreset.Concrete)) };
            double[] rt = RoomAcoustics.EstimateRt60FromGeometry(80, 36, 3, walls, 36,
                A(WallAbsorptionPreset.Concrete), A(WallAbsorptionPreset.Drywall), 0, 20, 50);

            // Hand calculation at 500 Hz (k = 2): S = 2·80 + 36·3 = 268 m², V = 240 m³
            double alpha = (80 * 0.02 + 80 * 0.05 + 108 * 0.02) / 268.0;
            double m = OctaveBands.ComputeAirAbsorption(20, 50)[2] / 4.3429;
            double expected = 0.161 * 240 / (-268 * Math.Log(1 - alpha) + 4 * m * 240);
            Assert.Equal(Math.Round(expected, 2), rt[2], 2);
            Assert.InRange(rt[2], 4.0, 5.0);
        }

        [Fact]
        public void Rt60FromGeometry_OpenBoundaryOccupantsAndPartitionsShortenIt()
        {
            var concrete = A(WallAbsorptionPreset.Concrete);
            double Rt(double lineLength, double covered, int people) => RoomAcoustics.EstimateRt60FromGeometry(
                80, 36, 3, new[] { (lineLength, concrete) }, covered, concrete, concrete, people, 20, 50)[3];

            double closed = Rt(36, 36, 0);
            Assert.True(Rt(18, 18, 0) < closed * 0.5, "half the perimeter open: sound leaves the room");
            Assert.True(Rt(36, 36, 40) < closed * 0.6, "40 people absorb ≈18 m² at 1 kHz");
            // 10 m internal partition: both faces add (hard) surface → slightly shorter, never longer
            Assert.True(Rt(46, 36, 0) < closed);
        }

        [Fact]
        public void Rt60FromGeometry_AirAbsorptionShortensHighBandsInLargeHalls()
        {
            // 40 × 30 × 12 m hall, hard surfaces: at 8 kHz air absorption dominates.
            var concrete = A(WallAbsorptionPreset.Concrete);
            double[] rt = RoomAcoustics.EstimateRt60FromGeometry(1200, 140, 12, new[] { (140.0, concrete) }, 140,
                concrete, concrete, 0, 20, 50);
            Assert.True(rt[6] < rt[3] * 0.5, $"8 kHz {rt[6]} s vs 1 kHz {rt[3]} s");
        }

        [Fact]
        public void C80_UsesEightyMillisecondSplit()
        {
            // An echo 65 ms after the direct sound is late for D50 but early for C80.
            var bd = new ReceiverBandData
            {
                Early80LinearByBand = Enumerable.Repeat(2.0, 7).ToArray(),
                Late80LinearByBand = Enumerable.Repeat(0.0, 7).ToArray()
            };
            for (int k = 0; k < 7; k++) { bd.EarlyLinearByBand[k] = 1; bd.LateLinearByBand[k] = 1; }
            var r = new List<ReceiverResult> { new ReceiverResult() };
            STICalculator.ComputeC80D50(r, new List<ReceiverBandData> { bd });
            Assert.Equal(0.5, r[0].D50, 3);
            Assert.Equal(15.0, r[0].C80Db);
        }

        [Fact]
        public void ConeSpeaker_LowBandsHaveShallowRearFloor_AndNoStepAt90Degrees()
        {
            var cone = new SimpleConeProvider(90, 60, -12);
            Vec3 facing = new Vec3(1, 0, 0);
            double Db(double g) => 20 * Math.Log10(g);

            // Behind: −12 dB at ≥ 1 kHz, −1.5 dB at 125 Hz
            Assert.Equal(-12.0, Db(cone.GetDirectivityGainForBand(facing, new Vec3(-1, 0, 0), 3)), 3);
            Assert.Equal(-1.5, Db(cone.GetDirectivityGainForBand(facing, new Vec3(-1, 0, 0), 0)), 3);

            // Continuity across 90° for every band
            Vec3 justFront = new Vec3(Math.Cos(Math.PI / 2 - 0.01), Math.Sin(Math.PI / 2 - 0.01), 0);
            Vec3 justBehind = new Vec3(Math.Cos(Math.PI / 2 + 0.01), Math.Sin(Math.PI / 2 + 0.01), 0);
            for (int k = 0; k < 7; k++)
            {
                double step = Db(cone.GetDirectivityGainForBand(facing, justFront, k))
                            - Db(cone.GetDirectivityGainForBand(facing, justBehind, k));
                Assert.True(Math.Abs(step) < 3.0, $"band {k}: {step:F2} dB step at 90°");
            }
        }
    }
}
