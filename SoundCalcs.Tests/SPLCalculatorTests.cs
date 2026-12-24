using System;
using System.Collections.Generic;
using System.Threading;
using Xunit;
using SoundCalcs.Compute;
using SoundCalcs.Domain;

namespace SoundCalcs.Tests
{
    /// <summary>
    /// Unit tests for <see cref="SPLCalculator"/> verifying per-receiver Sound Pressure Level
    /// calculations: inverse-square-law falloff, multi-source summing, wall attenuation,
    /// per-band energy consistency, and early/late band-data output.
    ///
    /// All tests use Draft quality (no 2nd-order or ceiling/floor reflections) with no rooms
    /// defined, so no reverberant field is added.  This isolates the direct-path propagation
    /// physics and makes expected values analytically tractable.
    /// </summary>
    public class SPLCalculatorTests
    {
        // ---------------------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------------------

        private static AcousticJobInput BuildInput(
            Vec3 sourcePos,
            Vec3 sourceFacing,
            double onAxisSplDb,
            IEnumerable<Vec3> receiverPositions,
            List<ComputeWall>? walls = null,
            CalculationQuality quality = CalculationQuality.Draft,
            List<ComputeSource>? extraSources = null)
        {
            var sources = new List<ComputeSource>
            {
                new ComputeSource
                {
                    Position = sourcePos,
                    FacingDirection = sourceFacing,
                    Profile = new SpeakerProfileMapping
                    {
                        ProfileSource = ProfileSourceType.SimpleOmni,
                        OnAxisSplDb = onAxisSplDb
                    }
                }
            };

            if (extraSources != null)
                sources.AddRange(extraSources);

            var receivers = new List<ReceiverPoint>();
            int idx = 0;
            foreach (Vec3 pos in receiverPositions)
                receivers.Add(new ReceiverPoint(pos, idx++));

            return new AcousticJobInput
            {
                Sources = sources,
                Receivers = receivers,
                Walls = walls ?? new List<ComputeWall>(),
                Rooms = new List<RoomPolygon>(), // no rooms → no reverberant field
                Environment = new EnvironmentSettings
                {
                    TemperatureC = 20.0,
                    RT60ByBand = new double[] { 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5 },
                    BackgroundNoiseByBand = new double[] { 30, 30, 30, 30, 30, 30, 30 }
                },
                Quality = quality
            };
        }

        // ---------------------------------------------------------------------------
        // Input / output count tests
        // ---------------------------------------------------------------------------

        [Fact]
        public void SPL_EmptyReceiverList_ReturnsEmptyResults()
        {
            var input = BuildInput(new Vec3(0, 0, 0), new Vec3(1, 0, 0), 90.0,
                Array.Empty<Vec3>());

            var calc = new SPLCalculator();
            var (results, bandData) = calc.Calculate(input, CancellationToken.None, null);

            Assert.Empty(results);
            Assert.Empty(bandData);
        }

        [Fact]
        public void SPL_ResultCount_MatchesReceiverCount()
        {
            var positions = new[] {
                new Vec3(1, 0, 0), new Vec3(2, 0, 0), new Vec3(3, 0, 0),
                new Vec3(4, 0, 0), new Vec3(5, 0, 0)
            };
            var input = BuildInput(new Vec3(0, 0, 0), new Vec3(1, 0, 0), 90.0, positions);

            var calc = new SPLCalculator();
            var (results, bandData) = calc.Calculate(input, CancellationToken.None, null);

            Assert.Equal(5, results.Count);
            Assert.Equal(5, bandData.Count);
        }

        // ---------------------------------------------------------------------------
        // Acoustic physics tests
        // ---------------------------------------------------------------------------

        [Fact]
        public void SPL_AtOneMeter_IsNearOnAxisRating()
        {
            // Omni source at origin, receiver at 1 m.
            // Expected: SPL ≈ OnAxisSplDb (≈ 90 dB) with negligible air absorption.
            var input = BuildInput(new Vec3(0, 0, 0), new Vec3(1, 0, 0), 90.0,
                new[] { new Vec3(1, 0, 0) });

            var calc = new SPLCalculator();
            var (results, _) = calc.Calculate(input, CancellationToken.None, null);

            Assert.InRange(results[0].SplDb, 88.0, 91.5);
        }

        [Fact]
        public void SPL_InverseSquareLaw_DoublingDistanceDrops6dB()
        {
            // Receivers at 1 m and 2 m from the same omni source.
            // For free-field direct sound: ΔSPl = 20·log10(2) ≈ 6.02 dB.
            // Air absorption at 20 °C adds ~0.04 dB extra broadband loss
            // over the 1 m gap (dominated by high-frequency bands), so the
            // expected difference is ≈ 6.06 dB.
            var input = BuildInput(new Vec3(0, 0, 0), new Vec3(1, 0, 0), 90.0,
                new[] { new Vec3(1, 0, 0), new Vec3(2, 0, 0) });

            var calc = new SPLCalculator();
            var (results, _) = calc.Calculate(input, CancellationToken.None, null);

            results.Sort((a, b) => a.ReceiverIndex.CompareTo(b.ReceiverIndex));
            double diff = results[0].SplDb - results[1].SplDb;

            Assert.InRange(diff, 5.9, 6.3);
        }

        [Fact]
        public void SPL_SPLMonotonicallyDecreasesWithDistance()
        {
            // Receivers at 1–10 m from the source (no walls, Draft, no reverb).
            var positions = new List<Vec3>();
            for (int i = 1; i <= 10; i++)
                positions.Add(new Vec3(i, 0, 0));

            var input = BuildInput(new Vec3(0, 0, 0), new Vec3(1, 0, 0), 90.0, positions);

            var calc = new SPLCalculator();
            var (results, _) = calc.Calculate(input, CancellationToken.None, null);

            results.Sort((a, b) => a.ReceiverIndex.CompareTo(b.ReceiverIndex));

            for (int i = 1; i < results.Count; i++)
            {
                Assert.True(results[i].SplDb < results[i - 1].SplDb,
                    $"SPL at index {i} ({results[i].SplDb:F1} dB) should be less than at " +
                    $"index {i - 1} ({results[i - 1].SplDb:F1} dB)");
            }
        }

        [Fact]
        public void SPL_AddingSecondSource_RaisesSPL()
        {
            Vec3 recvPos = new Vec3(3, 0, 0);

            // Single source
            var input = BuildInput(new Vec3(0, 0, 0), new Vec3(1, 0, 0), 90.0,
                new[] { recvPos });
            var calc = new SPLCalculator();
            var (res1, _) = calc.Calculate(input, CancellationToken.None, null);
            double splSingle = res1[0].SplDb;

            // Two equal sources equidistant from the receiver
            var secondSource = new ComputeSource
            {
                Position = new Vec3(6, 0, 0),
                FacingDirection = new Vec3(-1, 0, 0),
                Profile = new SpeakerProfileMapping
                {
                    ProfileSource = ProfileSourceType.SimpleOmni,
                    OnAxisSplDb = 90.0
                }
            };
            var input2 = BuildInput(new Vec3(0, 0, 0), new Vec3(1, 0, 0), 90.0,
                new[] { recvPos }, extraSources: new List<ComputeSource> { secondSource });
            var (res2, _) = calc.Calculate(input2, CancellationToken.None, null);
            double splDouble = res2[0].SplDb;

            Assert.True(splDouble > splSingle,
                $"Two-source SPL ({splDouble:F1} dB) must exceed one-source SPL ({splSingle:F1} dB)");
        }

        [Fact]
        public void SPL_WallBetweenSourceAndReceiver_AttenuatesSPL()
        {
            Vec3 srcPos = new Vec3(0, 0, 0);
            Vec3 recvPos = new Vec3(5, 0, 0);

            // No wall
            var inputNoWall = BuildInput(srcPos, new Vec3(1, 0, 0), 90.0, new[] { recvPos });
            var calcA = new SPLCalculator();
            var (resNoWall, _) = calcA.Calculate(inputNoWall, CancellationToken.None, null);
            double splNoWall = resNoWall[0].SplDb;

            // STC-40 wall perpendicular to the direct path at x = 2.5 m
            var wall = new ComputeWall
            {
                Start = new Vec2(2.5, -5),
                End = new Vec2(2.5, 5),
                StcRating = 40,
                HalfThicknessM = 0.1
            };
            var inputWithWall = BuildInput(srcPos, new Vec3(1, 0, 0), 90.0, new[] { recvPos },
                walls: new List<ComputeWall> { wall });
            var calcB = new SPLCalculator();
            var (resWithWall, _) = calcB.Calculate(inputWithWall, CancellationToken.None, null);
            double splWithWall = resWithWall[0].SplDb;

            Assert.True(splWithWall < splNoWall,
                $"SPL behind wall ({splWithWall:F1} dB) must be less than without wall ({splNoWall:F1} dB)");
        }

        [Fact]
        public void SPL_HigherSTCWall_AttenuatesMoreThanLowerSTCWall()
        {
            // Transmission loss scales with STC rating:
            //   TL_k = max(0, STC + StcBandOffsets[k] − FieldPenalty)
            // A STC-60 wall must always produce lower receiver SPL than a STC-20 wall.
            Vec3 srcPos = new Vec3(0, 0, 0);
            Vec3 recvPos = new Vec3(5, 0, 0);

            var wallLow = new ComputeWall
            {
                Start = new Vec2(2.5, -5), End = new Vec2(2.5, 5),
                StcRating = 20, HalfThicknessM = 0.1
            };
            var (resLow, _) = new SPLCalculator().Calculate(
                BuildInput(srcPos, new Vec3(1, 0, 0), 90.0, new[] { recvPos },
                    walls: new List<ComputeWall> { wallLow }),
                CancellationToken.None, null);

            var wallHigh = new ComputeWall
            {
                Start = new Vec2(2.5, -5), End = new Vec2(2.5, 5),
                StcRating = 60, HalfThicknessM = 0.1
            };
            var (resHigh, _) = new SPLCalculator().Calculate(
                BuildInput(srcPos, new Vec3(1, 0, 0), 90.0, new[] { recvPos },
                    walls: new List<ComputeWall> { wallHigh }),
                CancellationToken.None, null);

            Assert.True(resHigh[0].SplDb < resLow[0].SplDb,
                $"STC-60 SPL ({resHigh[0].SplDb:F1} dB) must be lower than STC-20 SPL ({resLow[0].SplDb:F1} dB)");
        }

        [Fact]
        public void SPL_TwoWallsInSeries_EachOnItsOwnContour()
        {
            // Two STC-40 walls across the path: each loses max(0, 40 + offset − 5) per band; the dBs add.
            // (Summing the ratings first and applying the contour once gave 75 − 16 = 59 dB at 125 Hz, not 38.)
            Vec3 srcPos = new Vec3(0, 0, 0), recvPos = new Vec3(9, 0, 0);
            ComputeWall W(double x) => new ComputeWall { Start = new Vec2(x, -1000), End = new Vec2(x, 1000), StcRating = 40, HalfThicknessM = 0.1 };
            var (free, _) = new SPLCalculator().Calculate(BuildInput(srcPos, new Vec3(1, 0, 0), 90.0, new[] { recvPos }), CancellationToken.None, null);
            var (two, _) = new SPLCalculator().Calculate(BuildInput(srcPos, new Vec3(1, 0, 0), 90.0, new[] { recvPos },
                walls: new List<ComputeWall> { W(3), W(6) }), CancellationToken.None, null);
            double tl125 = free[0].SplDbByBand[0] - two[0].SplDbByBand[0];
            Assert.InRange(tl125, 37.0, 39.0);
        }

        [Fact]
        public void SPL_WallPerBandAttenuation_MatchesStcContour()
        {
            // For a STC-40 wall perpendicular to the direct path, the incremental
            // per-band attenuation (with-wall minus no-wall loss) must match the
            // STC contour formula: TL_k = max(0, STC + StcBandOffsets[k] − FieldPenalty=5)
            //
            // In this geometry the image source coincides with the receiver, so no
            // first-order reflection is valid → the only change is direct-path TL.
            // The wall is 2 km long so diffraction around its ends is negligible.
            //
            //   No-wall TL: 0 dB for all bands (wallStcSum=0 → no field penalty applied)
            //
            //   TL added by STC-40 wall = max(0, 40 + StcBandOffsets[k] - 5):
            //   (E413 / ISO 717-1 reference contour: −16, −7, 0, +3, +4, +4, +4)
            //   k=0 (125 Hz):19 | k=1:28 | k=2:35 | k=3:38 | k=4:39 | k=5:39 | k=6:39
            Vec3 srcPos = new Vec3(0, 0, 0);
            Vec3 recvPos = new Vec3(5, 0, 0);
            var wall = new ComputeWall
            {
                Start = new Vec2(2.5, -1000), End = new Vec2(2.5, 1000),
                StcRating = 40, HalfThicknessM = 0.1
            };

            var (resNoWall, _) = new SPLCalculator().Calculate(
                BuildInput(srcPos, new Vec3(1, 0, 0), 90.0, new[] { recvPos }),
                CancellationToken.None, null);
            var (resWall, _) = new SPLCalculator().Calculate(
                BuildInput(srcPos, new Vec3(1, 0, 0), 90.0, new[] { recvPos },
                    walls: new List<ComputeWall> { wall }),
                CancellationToken.None, null);

            // With the fix, no-wall TL = 0 for all bands.
            // Incremental TL equals the full STC-40 contour for every band:
            //   TL_k = max(0, 40 + StcBandOffsets[k] - FieldPenalty=5)
            int[] expectedTL = { 19, 28, 35, 38, 39, 39, 39 };

            for (int k = 0; k < OctaveBands.Count; k++)
            {
                double actualTL = resNoWall[0].SplDbByBand[k] - resWall[0].SplDbByBand[k];
                Assert.InRange(actualTL, expectedTL[k] - 1.0, expectedTL[k] + 1.0);
            }
        }

        [Fact]
        public void SPL_ReflectiveWall_BehindReceiver_IncreasesReceiverSPL()
        {
            // A wall placed behind the receiver reflects energy back toward it.
            // Geometry: source at x=0, receiver at x=2, wall at x=4 (behind receiver).
            //
            // The direct path (0→2) does NOT cross the wall at x=4.
            // A first-order reflection adds: image source at x=8, path length = 6 m.
            // Per IEC 60268-16 the reflected path is classified as early if it arrives
            // within 50 ms of the direct, so it adds to both SPL and early energy.
            //
            // Expected: SPL with the reflective wall > SPL without any wall.
            Vec3 srcPos = new Vec3(0, 0, 0);
            Vec3 recvPos = new Vec3(2, 0, 0);

            // Baseline: no wall
            var (resNoWall, _) = new SPLCalculator().Calculate(
                BuildInput(srcPos, new Vec3(1, 0, 0), 90.0, new[] { recvPos }),
                CancellationToken.None, null);
            double splBaseline = resNoWall[0].SplDb;

            // With a low-STC reflective wall behind the receiver at x=4
            var reflWall = new ComputeWall
            {
                Start = new Vec2(4, -5), End = new Vec2(4, 5),
                StcRating = 0,         // minimal transmission loss — acts primarily as reflector
                HalfThicknessM = 0.1
            };
            var (resRefl, _) = new SPLCalculator().Calculate(
                BuildInput(srcPos, new Vec3(1, 0, 0), 90.0, new[] { recvPos },
                    walls: new List<ComputeWall> { reflWall }),
                CancellationToken.None, null);
            double splReflected = resRefl[0].SplDb;

            Assert.True(splReflected > splBaseline,
                $"SPL with reflective wall ({splReflected:F2} dB) must exceed " +
                $"baseline ({splBaseline:F2} dB)");
        }

        // ---------------------------------------------------------------------------
        // Per-band / broadband consistency
        // ---------------------------------------------------------------------------

        [Fact]
        public void SPL_BroadbandSPL_EqualsEnergySum_OfPerBandValues()
        {
            // The broadband SplDb must equal 10·log10( Σ 10^(SplDbByBand[k]/10) ).
            var input = BuildInput(new Vec3(0, 0, 0), new Vec3(1, 0, 0), 90.0,
                new[] { new Vec3(2, 0, 0) });

            var calc = new SPLCalculator();
            var (results, _) = calc.Calculate(input, CancellationToken.None, null);

            var r = results[0];
            double totalLinear = 0;
            for (int k = 0; k < OctaveBands.Count; k++)
                totalLinear += Math.Pow(10.0, r.SplDbByBand[k] / 10.0);
            double reconstructed = 10.0 * Math.Log10(totalLinear);

            Assert.InRange(r.SplDb - reconstructed, -0.05, 0.05);
        }

        [Fact]
        public void SPL_BandData_EarlyPlusLate_SumsToTotalBroadbandEnergy()
        {
            // With no reverberant field and one source, every path is classified as
            // early or late, so the total early+late linear energy must equal the
            // total energy that produced SplDb (for the full-range program; with the
            // default speech test signal the band split follows the speech spectrum).
            var input = BuildInput(new Vec3(0, 0, 0), new Vec3(1, 0, 0), 90.0,
                new[] { new Vec3(3, 0, 0) });
            input.Environment.UseSpeechSpectrumForSti = false;

            var calc = new SPLCalculator();
            var (results, bandData) = calc.Calculate(input, CancellationToken.None, null);

            var bd = bandData[0];
            double totalEarlyPlusLate = 0;
            for (int k = 0; k < OctaveBands.Count; k++)
                totalEarlyPlusLate += bd.EarlyLinearByBand[k] + bd.LateLinearByBand[k];

            double bandDataSpl = 10.0 * Math.Log10(totalEarlyPlusLate);

            Assert.InRange(bandDataSpl - results[0].SplDb, -0.05, 0.05);
        }

        [Fact]
        public void SPL_SingleDirectSource_AllEnergyClassifiedAsEarly()
        {
            // With one source and no reflections (Draft, no walls), the direct path is
            // the earliest (and only) arrival, so all energy must be "early".
            var input = BuildInput(new Vec3(0, 0, 0), new Vec3(1, 0, 0), 90.0,
                new[] { new Vec3(4, 0, 0) });

            var calc = new SPLCalculator();
            var (_, bandData) = calc.Calculate(input, CancellationToken.None, null);

            var bd = bandData[0];
            for (int k = 0; k < OctaveBands.Count; k++)
            {
                Assert.True(bd.EarlyLinearByBand[k] > 0,
                    $"Band {k}: early energy should be positive");
                Assert.Equal(0.0, bd.LateLinearByBand[k]);
            }
        }

        [Fact]
        public void SPL_TwoEquidistantEqualSources_Adds3dB()
        {
            // Two identical omni sources placed symmetrically around the receiver
            // (source A at x=0, source B at x=6, receiver at x=3 → both at 3 m).
            // Equal power + equal distance → total energy doubles →
            //   ΔSPL = 10·log10(2) ≈ 3.01 dB.
            Vec3 recvPos = new Vec3(3, 0, 0);

            var inputOne = BuildInput(new Vec3(0, 0, 0), new Vec3(1, 0, 0), 90.0,
                new[] { recvPos });
            var (resOne, _) = new SPLCalculator().Calculate(inputOne, CancellationToken.None, null);
            double splOne = resOne[0].SplDb;

            var secondSource = new ComputeSource
            {
                Position = new Vec3(6, 0, 0),
                FacingDirection = new Vec3(-1, 0, 0),
                Profile = new SpeakerProfileMapping
                {
                    ProfileSource = ProfileSourceType.SimpleOmni,
                    OnAxisSplDb = 90.0
                }
            };
            var inputTwo = BuildInput(new Vec3(0, 0, 0), new Vec3(1, 0, 0), 90.0,
                new[] { recvPos }, extraSources: new List<ComputeSource> { secondSource });
            var (resTwo, _) = new SPLCalculator().Calculate(inputTwo, CancellationToken.None, null);
            double splTwo = resTwo[0].SplDb;

            double increase = splTwo - splOne;
            Assert.InRange(increase, 2.9, 3.2);
        }

        [Fact]
        public void SPL_FlatSpectrumSource_AllBandsAtExpectedLevel()
        {
            // A SimpleOmni source splits broadband energy equally across all 7 octave bands.
            // With no walls (wallStcSum = 0) no field penalty is applied to any band, so each
            // per-band SPL must be within 0.2 dB of:
            //   OnAxisSplDb - 10·log10(7) ≈ 90 - 8.451 = 81.549 dB
            // The only allowed deviations are from frequency-dependent air absorption
            // (< 0.12 dB at 8 kHz for a 1 m path at 20 °C).
            var input = BuildInput(new Vec3(0, 0, 0), new Vec3(1, 0, 0), 90.0,
                new[] { new Vec3(1, 0, 0) });

            var calc = new SPLCalculator();
            var (results, _) = calc.Calculate(input, CancellationToken.None, null);

            var r = results[0];
            double expectedPerBand = 90.0 - 10.0 * Math.Log10(OctaveBands.Count); // ≈ 81.549

            for (int k = 0; k < OctaveBands.Count; k++)
            {
                Assert.InRange(r.SplDbByBand[k], expectedPerBand - 0.2, expectedPerBand + 0.2);
            }
        }

        // ---------------------------------------------------------------------------
        // Cancellation test
        // ---------------------------------------------------------------------------

        [Fact]
        public void SPL_CancelledToken_ThrowsOperationCanceledException()
        {
            var positions = new List<Vec3>();
            for (int i = 1; i <= 20; i++)
                positions.Add(new Vec3(i, 0, 0));

            var input = BuildInput(new Vec3(0, 0, 0), new Vec3(1, 0, 0), 90.0, positions);

            using var cts = new CancellationTokenSource();
            cts.Cancel(); // pre-cancel

            var calc = new SPLCalculator();
            Assert.Throws<OperationCanceledException>(() =>
                calc.Calculate(input, cts.Token, null));
        }

        // ---------------------------------------------------------------------------
        // Progress
        // ---------------------------------------------------------------------------

        [Fact]
        public void Progress_OnlyGoesUp_AndEndsAtOne()
        {
            var positions = new List<Vec3>();
            for (int i = 1; i <= 2000; i++)
                positions.Add(new Vec3(1 + i * 0.01, 0, 0));
            var input = BuildInput(new Vec3(0, 0, 0), new Vec3(1, 0, 0), 90.0, positions);

            var seen = new SlowEverySecondReport();
            new SPLCalculator().Calculate(input, CancellationToken.None, seen);

            Assert.True(seen.Values.Count > 1);
            for (int i = 1; i < seen.Values.Count; i++)
                Assert.True(seen.Values[i] >= seen.Values[i - 1], $"{seen.Values[i]} after {seen.Values[i - 1]}");
            Assert.Equal(1.0, seen.Values[seen.Values.Count - 1]);
        }

        /// <summary>Takes its time with every second report, so that another thread's later one can get past it.</summary>
        private class SlowEverySecondReport : IProgress<double>
        {
            public readonly List<double> Values = new List<double>();
            private int _calls;

            public void Report(double value)
            {
                if (Interlocked.Increment(ref _calls) % 2 == 1) Thread.Sleep(5);
                lock (Values) Values.Add(value);
            }
        }
    }
}
