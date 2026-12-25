using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SoundCalcs.Compute;
using SoundCalcs.Domain;
using SoundCalcs.Report;
using SoundCalcs.UI.ViewModels;
using SoundCalcs.Visualization;

namespace SoundCalcs.Harness
{
    /// <summary>A scenario plus the physics it is expected to reproduce.</summary>
    public class Scenario
    {
        public ScenarioSpec Spec { get; set; }

        /// <summary>Scenario-specific checks; generic visual checks always run too.</summary>
        public Action<ScenarioRun, CheckContext> Checks { get; set; }

        public VisualizationMode[] ViewerModes { get; set; } =
            { VisualizationMode.SPL, VisualizationMode.STI };

        public VisualizationMode[] RevitModes { get; set; } = { VisualizationMode.SPL };

        /// <summary>Another layout of the same place to compare this one with (side by side and as a difference map); null = none.</summary>
        public ScenarioSpec Before { get; set; }

        /// <summary>False for scenarios that only exercise calculators directly.</summary>
        public bool HasScene { get; set; } = true;

        /// <summary>Makes the run whose images and report are written; null = calculate <see cref="Spec"/> as it is.</summary>
        public Func<ScenarioRun> Execute { get; set; }

        /// <summary>A picture of its own besides the usual ones: its name and what writes the file.</summary>
        public (string Name, Action<ScenarioRun, string> Draw)? ExtraImage { get; set; }
    }

    public class ScenarioRun
    {
        /// <summary>The area the run belongs to when it is not the spec's own (a suggested layout).</summary>
        public AnalysisArea Area { get; set; }

        public ScenarioSpec Spec { get; set; }
        public AcousticJobInput Input { get; set; }
        public AcousticJobOutput Output { get; set; }

        /// <summary>The run of <see cref="Scenario.Before"/>, when there is one.</summary>
        public ScenarioRun Before { get; set; }

        /// <summary>This run against <paramref name="before"/>, judged by the default criteria.</summary>
        public AreaComparison CompareWith(ScenarioRun before) =>
            AreaComparison.Build(Spec.Name, Input, Output, before.Spec.Name, before.Input, before.Output, new ReportCriteria());

        public static ScenarioRun Execute(ScenarioSpec spec)
        {
            var input = spec.BuildInput();
            var output = JobRunner.Compute(input, System.Threading.CancellationToken.None, null);
            return new ScenarioRun { Spec = spec, Input = input, Output = output };
        }

        public ReceiverResult Nearest(double x, double y) =>
            Output.Results.OrderBy(r => Sq(r.Position.X - x) + Sq(r.Position.Y - y)).First();

        static double Sq(double v) => v * v;
    }

    /// <summary>Closed-form expectations, derived independently of SPLCalculator.</summary>
    public static class Analytic
    {
        /// <summary>
        /// Direct-path band power from an omni (or on-axis) source: flat 7-band split,
        /// inverse-square spreading, ISO 9613-1 air absorption and optional per-band TL.
        /// </summary>
        public static double[] DirectBandPower(double splAt1m, double distance, double[] airDbPerM,
            double[] tlDb = null, double[] gainDb = null)
        {
            var p = new double[7];
            double perBand = Math.Pow(10, splAt1m / 10) / 7;
            for (int k = 0; k < 7; k++)
            {
                double lossDb = airDbPerM[k] * distance + (tlDb?[k] ?? 0) - (gainDb?[k] ?? 0);
                p[k] = perBand / (distance * distance) * Math.Pow(10, -lossDb / 10);
            }
            return p;
        }

        public static double Db(double linear) => 10 * Math.Log10(linear);

        /// <summary>
        /// Directivity factor per band, Q = 4π / ∫ g² dΩ: integrated independently of SPLCalculator
        /// (equal-area bands in cos θ, fine grid). The reverberant field is fed per band. A speaker flush in
        /// the ceiling (<paramref name="flush"/>) radiates into the lower half-space only.
        /// </summary>
        public static double[] BandQ(ISpeakerDirectivityProvider p, bool flush = false)
        {
            var q = new double[7];
            const int nU = 400, nPhi = 180;
            var axis = new Vec3(0, 0, -1);
            for (int k = 0; k < 7; k++)
            {
                double sum = 0;
                for (int i = 0; i < nU; i++)
                {
                    double u = -1 + (i + 0.5) * 2.0 / nU;          // cos θ, equal solid angle per step
                    if (flush && u < 0) continue;                   // above the ceiling (θ from straight down)
                    double sin = Math.Sqrt(1 - u * u);
                    for (int j = 0; j < nPhi; j++)
                    {
                        double phi = (j + 0.5) * 2 * Math.PI / nPhi;
                        double g = p.GetDirectivityGainForBand(axis, new Vec3(sin * Math.Cos(phi), sin * Math.Sin(phi), -u), k);
                        sum += g * g * (2.0 / nU) * (2 * Math.PI / nPhi);
                    }
                }
                q[k] = 4 * Math.PI / sum;
            }
            return q;
        }

        public static double Sum(IEnumerable<double[]> bandPowers) => bandPowers.Sum(b => b.Sum());

        /// <summary>Documented wall model, one wall: TL_k = max(0, STC + StcBandOffsets[k] − 5 dB field penalty).</summary>
        public static double[] WallTl(double stcSum) =>
            OctaveBands.StcBandOffsets.Select(o => stcSum > 0 ? Math.Max(0, stcSum + o - 5.0) : 0).ToArray();

        /// <summary>The same for a wall with laboratory values per band: TL_k = max(0, R_k − 5 dB field penalty).</summary>
        public static double[] WallTl(double[] labByBand) => labByBand.Select(r => Math.Max(0, r - 5.0)).ToArray();
    }

    public static class BuiltInScenarios
    {
        public static List<Scenario> All()
        {
            return new List<Scenario>
            {
                FreeFieldOmni(),
                TwoSourcesSum(),
                WallPartition(),
                ConeCeiling(),
                WallMountedAim(),
                SpeakerRotation(),
                WallSpeakerTilt(),
                WallMaterials(),
                ScreenDiffraction(),
                TwoRooms(),
                WallInsulationPerBand(),
                SelectedRoom(),
                RoomHeightAndNoise(),
                CeilingMaterials(),
                LayoutScenarios.SuggestedLayout(),
                PlacementScenarios.PlacedLayout(),
                OpenOutline(),
                WideOpening(),
                CompareLayouts(),
                DirectivityData(),
                LibrarySpeaker(),
                ColumnSpeaker(),
                ReverberantRoom(),
                RoomShape(),
                StiReference(),
                MeasurementComparison(),
                IfcScenarios.IfcWalls(),
                WallModelScenarios.ThreeModels(),
            };
        }

        static double Dist(Vec3 a, Vec3 b) => (a - b).Length;

        static double[] Air(ScenarioSpec s) =>
            OctaveBands.ComputeAirAbsorption(s.Environment.TemperatureC, s.Environment.RelativeHumidityPct);

        // -----------------------------------------------------------------
        // 1. Free field: one omni, no walls, no reflections → inverse square law
        // -----------------------------------------------------------------
        static Scenario FreeFieldOmni()
        {
            var spec = new ScenarioSpec
            {
                Name = "free_field_omni",
                Description = "Single 90 dB omni at ear height in an open 16×16 m area, Draft quality " +
                              "(no reflections), no walls. SPL must follow 90 − 20·log10(r) − air absorption.",
                Boundary = ScenarioSpec.Rectangle(-8, -8, 8, 8),
                Quality = CalculationQuality.Draft,
                Speakers = { new SpeakerSpec { X = 0, Y = 0, HeightM = 1.2, Profile = ScenarioSpec.Omni(90) } }
            };

            return new Scenario
            {
                Spec = spec,
                ViewerModes = new[] { VisualizationMode.SPL, VisualizationMode.STI, VisualizationMode.SPL_8k },
                RevitModes = new[] { VisualizationMode.SPL, VisualizationMode.STI },
                Checks = (run, ctx) =>
                {
                    var air = Air(run.Spec);
                    var src = run.Input.Sources[0].Position;

                    double worst = 0; ReceiverResult worstR = null;
                    foreach (var r in run.Output.Results)
                    {
                        double d = Dist(r.Position, src);
                        if (d < 0.5) continue;
                        double expect = Analytic.Db(Analytic.DirectBandPower(90, d, air).Sum());
                        double err = Math.Abs(r.SplDb - expect);
                        if (err > worst) { worst = err; worstR = r; }
                    }
                    ctx.Assert("SPL matches 90 − 20log(r) − air at every receiver (±0.05 dB)", worst <= 0.05,
                        $"worst error {CheckContext.F(worst)} dB at {worstR?.Position}");

                    var r2 = run.Nearest(2.2, 0.3); var r4 = run.Nearest(4.2, 0.3);
                    double d2 = Dist(r2.Position, src), d4 = Dist(r4.Position, src);
                    ctx.Near("inverse square: level drop between r and ≈2r", r2.SplDb - r4.SplDb,
                        20 * Math.Log10(d4 / d2), 0.1, " dB");

                    var loudest = run.Output.Results.OrderByDescending(r => r.SplDb).First();
                    ctx.Assert("loudest receiver is the one nearest the speaker",
                        Math.Abs(loudest.Position.X - src.X) <= run.Spec.GridSpacingM &&
                        Math.Abs(loudest.Position.Y - src.Y) <= run.Spec.GridSpacingM,
                        $"loudest at {loudest.Position}, speaker at {src}");

                    ctx.Near("no walls → room enclosure ratio 0 (no reverberant field)",
                        run.Input.Rooms[0].EnclosureRatio, 0, 1e-9);
                    ctx.Assert("no late energy → D50 = 1 and C80 = +15 dB everywhere",
                        run.Output.Results.All(r => r.D50 == 1.0 && r.C80Db == 15.0),
                        $"D50 range {run.Output.Results.Min(r => r.D50)}..{run.Output.Results.Max(r => r.D50)}");

                    // Free field, so STI follows from levels alone: the 2020 male speech spectrum at the speaker's
                    // broadband level, minus spreading and air absorption, against the background noise.
                    double speechTotal = Analytic.Db(IecReference.MaleSpectrum.Sum(l => Math.Pow(10, l / 10)));
                    double worstSti = run.Output.Results.Where(r => Dist(r.Position, src) >= 0.5).Max(r =>
                    {
                        double d = Dist(r.Position, src);
                        double[] speech = IecReference.MaleSpectrum
                            .Select((l, k) => 90 + l - speechTotal - 20 * Math.Log10(d) - air[k] * d).ToArray();
                        return Math.Abs(r.Sti - IecReference.Sti(speech, run.Spec.Environment.BackgroundNoiseByBand, IecReference.Fill(0)));
                    });
                    ctx.Assert("STI = IEC 60268-16:2020 male speech at the computed level (±0.002)", worstSti <= 0.002,
                        $"worst error {worstSti:0.####}");

                    // In a noisy space STI falls with distance as the SNR drops …
                    var noisySpec = run.Spec.Clone("_noisy");
                    noisySpec.Environment.BackgroundNoiseByBand = IecReference.Fill(60);
                    var noisy = ScenarioRun.Execute(noisySpec);
                    var near = noisy.Output.Results.Where(r => Dist(r.Position, src) < 2).Average(r => r.Sti);
                    var far = noisy.Output.Results.Where(r => Dist(r.Position, src) > 7).Average(r => r.Sti);
                    ctx.Assert("with 60 dB noise, STI falls with distance as SNR drops", near > far + 0.1,
                        $"mean STI < 2 m: {CheckContext.F(near)}, > 7 m: {CheckContext.F(far)}");

                    // … while in near-silence very loud speech is slightly less intelligible
                    // (IEC 60268-16 level-dependent auditory masking), so STI is highest far away.
                    var quietNear = run.Output.Results.Where(r => Dist(r.Position, src) < 2).Average(r => r.Sti);
                    var quietFar = run.Output.Results.Where(r => Dist(r.Position, src) > 7).Average(r => r.Sti);
                    ctx.Assert("in near-silence, loud speech near the speaker is masked slightly (IEC)",
                        quietNear < quietFar && quietNear > 0.9,
                        $"mean STI < 2 m: {CheckContext.F(quietNear)}, > 7 m: {CheckContext.F(quietFar)}");

                    double hf = run.Output.Results.Where(r => Dist(r.Position, src) > 7).Average(r => r.SplDbByBand[3] - r.SplDbByBand[6]);
                    double expHf = run.Output.Results.Where(r => Dist(r.Position, src) > 7)
                        .Average(r => (air[6] - air[3]) * Dist(r.Position, src));
                    ctx.Near("8 kHz band loses extra air absorption vs 1 kHz far away", hf, expHf, 0.05, " dB");

                    // The viewer must take its bitmap spacing from the results, not from the live
                    // Grid Spacing field, so editing that field after a run can't scramble it.
                    double viewerSpacing = HeatmapMath.ViewerGridSpacing(run.Output.Results);
                    ctx.Near("viewer bitmap spacing = spacing the results were computed with",
                        viewerSpacing, run.Spec.GridSpacingM, 1e-6, " m");
                }
            };
        }

        // -----------------------------------------------------------------
        // 2. Two incoherent sources add in energy (+3 dB at equal distance)
        // -----------------------------------------------------------------
        static Scenario TwoSourcesSum()
        {
            var spec = new ScenarioSpec
            {
                Name = "two_sources_sum",
                Description = "Two identical 90 dB omnis 6 m apart, Draft, no walls. Levels add as " +
                              "energies: +3.01 dB on the perpendicular bisector.",
                // 0.3 m boundary offset + 0.5 m grid → receivers on x = 0, ±0.5, …
                Boundary = ScenarioSpec.Rectangle(-8.3, -6.3, 8.3, 6.3),
                Quality = CalculationQuality.Draft,
                Speakers =
                {
                    new SpeakerSpec { X = -3, Y = 0, HeightM = 1.2, Profile = ScenarioSpec.Omni(90) },
                    new SpeakerSpec { X = 3, Y = 0, HeightM = 1.2, Profile = ScenarioSpec.Omni(90) },
                }
            };

            return new Scenario
            {
                Spec = spec,
                Checks = (run, ctx) =>
                {
                    var air = Air(run.Spec);
                    double worst = 0;
                    foreach (var r in run.Output.Results)
                    {
                        var powers = run.Input.Sources.Select(s =>
                            Analytic.DirectBandPower(90, Math.Max(0.01, Dist(r.Position, s.Position)), air));
                        double expect = Analytic.Db(Analytic.Sum(powers));
                        worst = Math.Max(worst, Math.Abs(r.SplDb - expect));
                    }
                    ctx.Assert("SPL = energy sum of both sources at every receiver (±0.05 dB)", worst <= 0.05,
                        $"worst error {CheckContext.F(worst)} dB");

                    var mid = run.Output.Results.Where(r => Math.Abs(r.Position.X) < 1e-6).ToList();
                    ctx.Assert("receivers exist on the bisector x = 0", mid.Count > 0, $"{mid.Count}");
                    double gain = mid.Average(r =>
                    {
                        double d = Dist(r.Position, run.Input.Sources[0].Position);
                        return r.SplDb - Analytic.Db(Analytic.DirectBandPower(90, d, air).Sum());
                    });
                    ctx.Near("equidistant receivers are +3 dB over one source", gain, 3.01, 0.1, " dB");
                }
            };
        }

        // -----------------------------------------------------------------
        // 3. Partition wall: shadow side attenuated by the documented STC model,
        //    open side untouched (catches spurious wall hits near boundaries)
        // -----------------------------------------------------------------
        static Scenario WallPartition()
        {
            var walls = ScenarioSpec.RectangleWalls(-10, -5, 10, 5, 50);
            walls.Add(new WallSpec { X1 = 0, Y1 = -5, X2 = 0, Y2 = 5, Stc = 45 });
            var spec = new ScenarioSpec
            {
                Name = "wall_partition",
                Description = "20×10 m room of STC-50 walls split by a full-width STC-45 partition at x=0. " +
                              "Omni at (−5,0), Draft, walls made fully absorbing so only direct sound and " +
                              "transmission remain. Left half must be pure free field; right half must " +
                              "carry exactly one partition's per-band TL.",
                Walls = walls,
                AnechoicWalls = true,
                Quality = CalculationQuality.Draft,
                Speakers = { new SpeakerSpec { X = -5, Y = 0, HeightM = 1.2, Profile = ScenarioSpec.Omni(90) } }
            };

            return new Scenario
            {
                Spec = spec,
                RevitModes = new[] { VisualizationMode.SPL, VisualizationMode.SPL_125 },
                ViewerModes = new[] { VisualizationMode.SPL, VisualizationMode.SPL_125, VisualizationMode.STI },
                Checks = (run, ctx) =>
                {
                    var air = Air(run.Spec);
                    var src = run.Input.Sources[0].Position;
                    var tl = Analytic.WallTl(45);

                    var left = run.Output.Results.Where(r => r.Position.X < -0.2).ToList();
                    var right = run.Output.Results.Where(r => r.Position.X > 0.2).ToList();

                    var leftBad = left.Where(r => Math.Abs(r.SplDb -
                        Analytic.Db(Analytic.DirectBandPower(90, Dist(r.Position, src), air).Sum())) > 0.05).ToList();
                    ctx.Assert("source side: no wall attenuation on unobstructed paths", leftBad.Count == 0,
                        $"{leftBad.Count}/{left.Count} receivers attenuated although the straight path to the speaker " +
                        $"crosses no wall; e.g. {Describe(leftBad, src, air)}");

                    var rightBad = right.Where(r => Math.Abs(r.SplDb -
                        Analytic.Db(Analytic.DirectBandPower(90, Dist(r.Position, src), air, tl).Sum())) > 0.05).ToList();
                    ctx.Assert("shadow side: exactly one STC-45 partition in the path", rightBad.Count == 0,
                        $"{rightBad.Count}/{right.Count} receivers deviate from the one-wall TL; e.g. {Describe(rightBad, src, air, tl)}");

                    var a = run.Nearest(-9.5, 0); var b = run.Nearest(-0.5, 0); var c = run.Nearest(0.5, 0);
                    ctx.InRange("level step across the partition", b.SplDb - c.SplDb, 20, 45, " dB");
                    ctx.Assert("receiver behind the speaker (same room) louder than one behind the wall",
                        a.SplDb > c.SplDb, $"{CheckContext.F(a.SplDb)} vs {CheckContext.F(c.SplDb)} dB");
                }
            };
        }

        static string Describe(List<ReceiverResult> bad, Vec3 src, double[] air, double[] tl = null)
        {
            if (bad.Count == 0) return "-";
            var r = bad[0];
            double expect = Analytic.Db(Analytic.DirectBandPower(90, Dist(r.Position, src), air, tl).Sum());
            return $"({r.Position.X:F1}, {r.Position.Y:F1}) got {r.SplDb:F1} dB, expected {expect:F1} dB";
        }

        // -----------------------------------------------------------------
        // 4. Ceiling cone speaker: −6 dB at the rated half-angle, beaming with frequency
        // -----------------------------------------------------------------
        static Scenario ConeCeiling()
        {
            var spec = new ScenarioSpec
            {
                Name = "cone_ceiling",
                Description = "One 90 dB conical speaker (60° half-angle @1 kHz, −12 dB off-axis) at 3 m " +
                              "aiming down, Draft, no walls. Level relative to on-axis must be 0 dB below the " +
                              "speaker, −6 dB at 60°, never below −12 dB, and narrower at high frequencies.",
                Boundary = ScenarioSpec.Rectangle(-8, -8, 8, 8),
                Quality = CalculationQuality.Draft,
                Speakers = { new SpeakerSpec { X = 0, Y = 0, HeightM = 3.0, Profile = ScenarioSpec.Cone(90, 60, -12) } }
            };

            return new Scenario
            {
                Spec = spec,
                ViewerModes = new[] { VisualizationMode.SPL, VisualizationMode.SPL_1k, VisualizationMode.SPL_8k },
                Checks = (run, ctx) =>
                {
                    var air = Air(run.Spec);
                    var src = run.Input.Sources[0].Position;
                    double bandRef = 90 - 10 * Math.Log10(7);

                    // Directivity excess in dB for band k: measured − (on-axis spreading + air)
                    double Excess(ReceiverResult r, int k)
                    {
                        double d = Dist(r.Position, src);
                        return r.SplDbByBand[k] - (bandRef - 20 * Math.Log10(d) - air[k] * d);
                    }
                    double Angle(ReceiverResult r)
                    {
                        var v = r.Position - src;
                        return Math.Acos(-v.Z / v.Length) * 180 / Math.PI;
                    }

                    var below = run.Nearest(src.X, src.Y);
                    ctx.Near("on-axis (straight below) 1 kHz excess ≈ 0 dB", Excess(below, 3), 0, 0.3, " dB");

                    var edge = run.Output.Results.Where(r => Math.Abs(Angle(r) - 60) < 1.5).ToList();
                    ctx.Assert("receivers exist near the 60° edge", edge.Count > 0, $"{edge.Count}");
                    if (edge.Count > 0)
                        ctx.Near("1 kHz excess at the rated 60° half-angle ≈ −6 dB", edge.Average(r => Excess(r, 3)), -6.02, 0.6, " dB");

                    double floor = run.Output.Results.Min(r => Enumerable.Range(0, 7).Min(k => Excess(r, k)));
                    ctx.Assert("no band drops below the −12 dB off-axis floor", floor >= -12.05,
                        $"lowest excess {CheckContext.F(floor)} dB");

                    var mid = run.Output.Results.Where(r => Math.Abs(Angle(r) - 45) < 2).ToList();
                    double e125 = mid.Average(r => Excess(r, 0)), e1k = mid.Average(r => Excess(r, 3)), e8k = mid.Average(r => Excess(r, 6));
                    ctx.Assert("beaming: at 45° off-axis 8 kHz < 1 kHz < 125 Hz", e8k < e1k && e1k < e125,
                        $"125 Hz {CheckContext.F(e125)}, 1 kHz {CheckContext.F(e1k)}, 8 kHz {CheckContext.F(e8k)} dB");

                    var loudest = run.Output.Results.OrderByDescending(r => r.SplDb).First();
                    ctx.Assert("loudest receiver directly below the speaker",
                        Math.Abs(loudest.Position.X) <= spec.GridSpacingM && Math.Abs(loudest.Position.Y) <= spec.GridSpacingM,
                        $"loudest at {loudest.Position}");
                }
            };
        }

        // -----------------------------------------------------------------
        // 5. Wall-mounted speaker aims horizontally along its drag line
        // -----------------------------------------------------------------
        static Scenario WallMountedAim()
        {
            var spec = new ScenarioSpec
            {
                Name = "wall_mounted_aim",
                Description = "Wall-mounted 90 dB speaker at (0,0) 2 m high, aimed +X, Draft, no walls. " +
                              "At 1 kHz the front must be ≈12 dB louder than the back; low bands radiate nearly all round.",
                Boundary = ScenarioSpec.Rectangle(-8.3, -6.3, 8.3, 6.3),
                Quality = CalculationQuality.Draft,
                Speakers =
                {
                    new SpeakerSpec { X = 0, Y = 0, HeightM = 2.0, FacingX = 1, FacingY = 0,
                                      Profile = ScenarioSpec.WallMount(90, 60, -12) }
                }
            };

            return new Scenario
            {
                Spec = spec,
                Checks = (run, ctx) =>
                {
                    ctx.Assert("facing resolved to horizontal +X",
                        run.Input.Sources[0].FacingDirection.Equals(new Vec3(1, 0, 0)),
                        $"{run.Input.Sources[0].FacingDirection}");

                    // Off-axis floor is −12 dB at ≥1 kHz and scales with f/1 kHz below that
                    var front = run.Nearest(4.2, 0.2); var back = run.Nearest(-4.2, 0.2);
                    ctx.InRange("front − back at 4 m, 1 kHz band", front.SplDbByBand[3] - back.SplDbByBand[3], 10.5, 12.5, " dB");
                    ctx.InRange("front − back at 4 m, 125 Hz band (nearly omni)", front.SplDbByBand[0] - back.SplDbByBand[0], 0, 3, " dB");

                    var byPos = run.Output.Results.ToDictionary(r => (Math.Round(r.Position.X, 2), Math.Round(r.Position.Y, 2)));
                    int mirrored = 0, louderFront = 0;
                    foreach (var r in run.Output.Results.Where(r => r.Position.X > 1))
                    {
                        if (byPos.TryGetValue((Math.Round(-r.Position.X, 2), Math.Round(r.Position.Y, 2)), out var m))
                        {
                            mirrored++;
                            if (r.SplDb > m.SplDb) louderFront++;
                        }
                    }
                    ctx.Assert("every receiver in front is louder than its mirror behind",
                        mirrored > 0 && louderFront == mirrored, $"{louderFront}/{mirrored}");

                    // Directivity should be continuous: the level change over x = −0.5 → 0 → +0.5
                    // across the speaker's 90° plane must not contain a step of many dB.
                    double worstJump = 0; int worstBand = 0; double worstY = 0;
                    foreach (var r in run.Output.Results.Where(r => Math.Abs(r.Position.X) < 1e-6 && Math.Abs(r.Position.Y) > 2))
                    {
                        if (!byPos.TryGetValue((Math.Round(r.Position.X + 0.5, 2), Math.Round(r.Position.Y, 2)), out var ahead)) continue;
                        if (!byPos.TryGetValue((Math.Round(r.Position.X - 0.5, 2), Math.Round(r.Position.Y, 2)), out var behind)) continue;
                        for (int k = 0; k < 7; k++)
                        {
                            // second difference: ~0 for a smooth falloff, large for a step
                            double jump = Math.Abs(ahead.SplDbByBand[k] - 2 * r.SplDbByBand[k] + behind.SplDbByBand[k]);
                            if (jump > worstJump) { worstJump = jump; worstBand = k; worstY = r.Position.Y; }
                        }
                    }
                    ctx.Assert("directivity continuous across the 90° plane (no step > 3 dB)", worstJump <= 3,
                        $"{CheckContext.F(worstJump)} dB step at {OctaveBands.Labels[worstBand]} Hz, y = {CheckContext.F(worstY)} m");
                }
            };
        }

        // -----------------------------------------------------------------
        // 5a. A wall speaker high up, tilted down: the loud spot moves to where its axis meets the listeners
        // -----------------------------------------------------------------
        static Scenario WallSpeakerTilt()
        {
            SpeakerProfileMapping tilted = ScenarioSpec.WallMount(95, 30, -20);
            tilted.TiltDownDeg = 45;
            var spec = new ScenarioSpec
            {
                Name = "wall_speaker_tilt",
                Description = "Wall speaker at (0,0), 5.2 m high, aimed +X, ±30° cone, tilted 45° down, Draft, no walls. " +
                              "Its axis meets the 1.2 m listener plane at x = 4 m.",
                Boundary = ScenarioSpec.Rectangle(-2.3, -6.3, 14.3, 6.3),
                Quality = CalculationQuality.Draft,
                Speakers = { new SpeakerSpec { X = 0, Y = 0, HeightM = 5.2, FacingX = 1, FacingY = 0, Profile = tilted } }
            };
            return new Scenario
            {
                Spec = spec,
                ViewerModes = new[] { VisualizationMode.SPL_2k },
                Checks = (run, ctx) =>
                {
                    var flatSpec = run.Spec.Clone("_flat");
                    flatSpec.Speakers[0].Profile.TiltDownDeg = 0;
                    var flat = ScenarioRun.Execute(flatSpec);

                    Vec3 f = run.Input.Sources[0].FacingDirection;
                    ctx.InRange("axis points 45° down", -f.Z, 0.7070, 0.7072, "");
                    ctx.Assert("still aimed at +X", f.X > 0.7 && Math.Abs(f.Y) < 1e-9, $"{f}");

                    // On the axis there is no off-axis loss: SPL = on-axis level − distance
                    var onAxis = run.Nearest(4, 0);
                    double d = Dist(onAxis.Position, run.Input.Sources[0].Position);
                    var free = ScenarioRun.Execute(OmniAt(run.Spec)).Nearest(4, 0);
                    ctx.InRange($"level on the axis ({CheckContext.F(d)} m) equals an omni's of the same level, 2 kHz",
                        onAxis.SplDbByBand[4] - free.SplDbByBand[4], -0.3, 0.3, " dB");

                    double near0 = flat.Nearest(4, 0).SplDbByBand[4];
                    ctx.Assert("tilting raises the level near the wall (x = 4 m) by at least 6 dB at 2 kHz",
                        onAxis.SplDbByBand[4] - near0 > 6, $"{CheckContext.F(onAxis.SplDbByBand[4] - near0)} dB");
                    double far = run.Nearest(13, 0).SplDbByBand[4], far0 = flat.Nearest(13, 0).SplDbByBand[4];
                    ctx.Assert("and lowers it far away (x = 13 m)", far < far0, $"{CheckContext.F(far - far0)} dB");
                }
            };
        }

        static ScenarioSpec OmniAt(ScenarioSpec spec)
        {
            ScenarioSpec omni = spec.Clone("_omni");
            omni.Speakers[0].Profile = ScenarioSpec.Omni(omni.Speakers[0].Profile.OnAxisSplDb);
            return omni;
        }

        // -----------------------------------------------------------------
        // 5b. Rotating speakers in the viewer: wall-mounted aim moves the coverage,
        //     ceiling speakers ignore it; wall speakers don't set the ceiling height
        // -----------------------------------------------------------------
        static Scenario SpeakerRotation()
        {
            var spec = new ScenarioSpec
            {
                Name = "speaker_rotation",
                Description = "12×12 m room. A wall-mounted speaker aimed +X, then rotated to +Y (the viewer " +
                              "drag): the loud lobe must follow the aim. A ceiling cone rotated the same way " +
                              "must give identical results. Only ceiling speakers set the ceiling height.",
                Walls = ScenarioSpec.RectangleWalls(-6.3, -6.3, 6.3, 6.3, 50),
                Quality = CalculationQuality.Full,
                Speakers =
                {
                    new SpeakerSpec { X = 0, Y = 0, HeightM = 2.2, FacingX = 1, FacingY = 0,
                                      Profile = ScenarioSpec.WallMount(90, 45, -12) }
                }
            };

            return new Scenario
            {
                Spec = spec,
                ViewerModes = new[] { VisualizationMode.SPL_2k },
                Checks = (run, ctx) =>
                {
                    ctx.Assert("aim is adjustable only for wall-mounted profiles",
                        JobInputBuilder.IsAimAdjustable(ProfileSourceType.WallMounted) &&
                        !JobInputBuilder.IsAimAdjustable(ProfileSourceType.SimpleConical) &&
                        !JobInputBuilder.IsAimAdjustable(ProfileSourceType.SimpleOmni) &&
                        !JobInputBuilder.IsAimAdjustable(ProfileSourceType.GllFile), "");

                    var rotatedSpec = run.Spec.Clone("_rotated");
                    rotatedSpec.Speakers[0].FacingX = 0; rotatedSpec.Speakers[0].FacingY = 1;
                    var rotated = ScenarioRun.Execute(rotatedSpec);

                    double ex0 = run.Nearest(4, 0).SplDbByBand[4], ey0 = run.Nearest(0, 4).SplDbByBand[4];
                    double ex1 = rotated.Nearest(4, 0).SplDbByBand[4], ey1 = rotated.Nearest(0, 4).SplDbByBand[4];
                    ctx.Assert("wall-mounted, aimed +X: 2 kHz louder at (4,0) than at (0,4)", ex0 > ey0 + 3,
                        $"{CheckContext.F(ex0)} vs {CheckContext.F(ey0)} dB");
                    ctx.Assert("wall-mounted, rotated to +Y: 2 kHz louder at (0,4) than at (4,0)", ey1 > ex1 + 3,
                        $"{CheckContext.F(ey1)} vs {CheckContext.F(ex1)} dB");
                    ctx.Near("rotation by 90° swaps the two probe levels", ex0 - ey0, ey1 - ex1, 0.5, " dB");

                    ctx.Near("wall-mounted speaker does not set the ceiling height (default used)",
                        run.Input.Rooms[0].CeilingHeightM, 0, 1e-9, " m");

                    var coneSpec = run.Spec.Clone("_cone");
                    coneSpec.Speakers[0].Profile = ScenarioSpec.Cone(90, 60, -12);
                    coneSpec.Speakers[0].HeightM = 3.0;
                    var coneRotSpec = coneSpec.Clone("_rotated");
                    coneRotSpec.Speakers[0].FacingX = 0; coneRotSpec.Speakers[0].FacingY = 1;
                    var cone = ScenarioRun.Execute(coneSpec);
                    var coneRot = ScenarioRun.Execute(coneRotSpec);
                    double maxDiff = cone.Output.Results.Zip(coneRot.Output.Results, (a, b) => Math.Abs(a.SplDb - b.SplDb)).Max();
                    ctx.Assert("ceiling cone: rotating the aim changes nothing (always aims down)", maxDiff < 1e-9,
                        $"max SPL difference {CheckContext.F(maxDiff)} dB");
                    ctx.Near("ceiling cone sets the ceiling height to its mounting height",
                        cone.Input.Rooms[0].CeilingHeightM, 3.0, 1e-9, " m");
                }
            };
        }

        // -----------------------------------------------------------------
        // 5c. Line style → wall type mapping carries the surface material
        // -----------------------------------------------------------------
        static Scenario WallMaterials()
        {
            // RT60 is estimated per room from the materials (as with "Auto RT60 per room" in the
            // UI), so a material change reaches both the reflections and the reverberation.
            var env = new EnvironmentSettings();
            var spec = new ScenarioSpec
            {
                Name = "wall_materials",
                Description = "10×8 m room whose four lines are mapped to a wall type, Full quality. " +
                              "Concrete walls must reflect more than fabric curtains; lines mapped to " +
                              "'Open (No Wall)' must neither block, reflect nor enclose; carpet and acoustic " +
                              "tiles must weaken floor/ceiling reflections; the RT60 estimate must follow " +
                              "the wall, floor and ceiling materials.",
                Walls = ScenarioSpec.RectangleWalls(0, 0, 10, 8, 0, "concrete_200"),
                Quality = CalculationQuality.Full,
                Environment = env,
                AutoRt60PerRoom = true,
                Speakers = { new SpeakerSpec { X = 3, Y = 4, HeightM = 2.8, Profile = ScenarioSpec.Omni(90) } }
            };

            return new Scenario
            {
                Spec = spec,
                Checks = (run, ctx) =>
                {
                    ctx.Assert("wall type's surface material reaches the compute walls",
                        run.Input.Walls.All(w => w.AbsorptionByBand != null &&
                            w.AbsorptionByBand.SequenceEqual(OctaveBands.AbsorptionPresets[WallAbsorptionPreset.Concrete])),
                        "");
                    ctx.Assert("every catalog wall type has a surface material",
                        WallTypeCatalog.All.All(t => OctaveBands.AbsorptionPresets.ContainsKey(t.Surface)), "");

                    var curtainSpec = run.Spec.Clone("_curtain");
                    foreach (var w in curtainSpec.Walls) w.WallType = "curtain_fabric";
                    var curtain = ScenarioRun.Execute(curtainSpec);
                    double gain = run.Output.Results.Zip(curtain.Output.Results, (c, f) => c.SplDb - f.SplDb).Average();
                    ctx.InRange("concrete room louder than curtained room (stronger reflections)", gain, 1, 15, " dB");
                    ctx.Assert("curtained room has more early energy share (higher D50)",
                        curtain.Output.Results.Average(r => r.D50) > run.Output.Results.Average(r => r.D50),
                        $"D50 {CheckContext.F(run.Output.Results.Average(r => r.D50))} (concrete) vs " +
                        $"{CheckContext.F(curtain.Output.Results.Average(r => r.D50))} (curtain)");

                    // "Open (No Wall)" lines: same as no walls at all over the same boundary
                    var openSpec = run.Spec.Clone("_open");
                    foreach (var w in openSpec.Walls) w.WallType = "open";
                    openSpec.Environment = new EnvironmentSettings();
                    var open = ScenarioRun.Execute(openSpec);
                    var bareSpec = openSpec.Clone("_bare");
                    bareSpec.Boundary = ScenarioSpec.Rectangle(0, 0, 10, 8);
                    bareSpec.Walls.Clear();
                    var bare = ScenarioRun.Execute(bareSpec);
                    ctx.Near("'Open (No Wall)' lines don't enclose the room", open.Input.Rooms[0].EnclosureRatio, 0, 1e-9);
                    double maxDiff = open.Output.Results.Zip(bare.Output.Results, (a, b) => Math.Abs(a.SplDb - b.SplDb)).Max();
                    ctx.Assert("'Open (No Wall)' lines neither block nor reflect (same as no lines)", maxDiff < 0.01,
                        $"max SPL difference {CheckContext.F(maxDiff)} dB");

                    // RT60 estimate (Estimate RT60 button) follows the wall materials
                    double area = 80, height = 3, vol = area * height;
                    double surface = RoomAcoustics.EstimateSurfaceArea(area, height);
                    double[] drywall = OctaveBands.AbsorptionPresets[WallAbsorptionPreset.Drywall];
                    double[] Abs(WallAbsorptionPreset p) => OctaveBands.AbsorptionPresets[p];
                    double Rt500(string key, WallAbsorptionPreset floor, WallAbsorptionPreset ceiling) =>
                        RoomAcoustics.EstimateEyringRt60(vol, surface,
                            RoomAcoustics.AverageAbsorption(area, surface,
                                new[] { (36.0, WallTypeCatalog.FindByKey(key).AbsorptionByBand) },
                                Abs(floor), Abs(ceiling), drywall))[2];
                    var hardFloor = WallAbsorptionPreset.Concrete; var board = WallAbsorptionPreset.Drywall;
                    double rtConcrete = Rt500("concrete_200", hardFloor, board), rtCurtain = Rt500("curtain_fabric", hardFloor, board);
                    ctx.Assert("estimated RT60 longer with concrete walls than with curtains", rtConcrete > rtCurtain * 1.5,
                        $"500 Hz: {CheckContext.F(rtConcrete)} s (concrete) vs {CheckContext.F(rtCurtain)} s (curtain)");
                    double rtTiles = Rt500("concrete_200", hardFloor, WallAbsorptionPreset.AcousticTile);
                    double rtCarpet = Rt500("concrete_200", WallAbsorptionPreset.Carpet, board);
                    ctx.Assert("acoustic ceiling tiles shorten the estimated RT60", rtTiles < rtConcrete * 0.5,
                        $"500 Hz: {CheckContext.F(rtConcrete)} s → {CheckContext.F(rtTiles)} s");
                    ctx.Assert("carpet shortens the estimated RT60", rtCarpet < rtConcrete,
                        $"500 Hz: {CheckContext.F(rtConcrete)} s → {CheckContext.F(rtCarpet)} s");

                    // Floor finish reaches the floor reflections (the ceiling speaker is flush with
                    // the ceiling, so only the floor reflects). Carpet absorbs mostly high bands.
                    var carpetSpec = run.Spec.Clone("_carpet");
                    carpetSpec.Environment.FloorSurface = WallAbsorptionPreset.Carpet;
                    var carpet = ScenarioRun.Execute(carpetSpec);
                    double drop2k = run.Output.Results.Zip(carpet.Output.Results, (h, c) => h.SplDbByBand[4] - c.SplDbByBand[4]).Average();
                    double drop125 = run.Output.Results.Zip(carpet.Output.Results, (h, c) => h.SplDbByBand[0] - c.SplDbByBand[0]).Average();
                    int louder = run.Output.Results.Zip(carpet.Output.Results, (h, c) => c.SplDb > h.SplDb + 1e-9 ? 1 : 0).Sum();
                    // Carpet α: 0.02 at 125 Hz, 0.60 at 2 kHz (concrete ≈ 0.01–0.02)
                    ctx.Assert("carpet floor lowers SPL everywhere, at 2 kHz far more than at 125 Hz",
                        louder == 0 && drop2k > 0.2 && drop2k > drop125 + 0.2,
                        $"mean drop 2 kHz {CheckContext.F(drop2k)} dB, 125 Hz {CheckContext.F(drop125)} dB, {louder} receivers louder");

                    // Ceiling finish reaches the ceiling reflection of a speaker mounted below it
                    var wallSpk = run.Spec.Clone("_wallspeaker");
                    wallSpk.Speakers[0].Profile = ScenarioSpec.WallMount(90, 60, -12);
                    wallSpk.Speakers[0].HeightM = 2.0;
                    var tilesSpec = wallSpk.Clone("_tiles");
                    tilesSpec.Environment.CeilingSurface = WallAbsorptionPreset.AcousticTile;
                    var hard = ScenarioRun.Execute(wallSpk);
                    var tiles = ScenarioRun.Execute(tilesSpec);
                    double tileDrop = hard.Output.Results.Zip(tiles.Output.Results, (h, t) => h.SplDb - t.SplDb).Average();
                    int tileLouder = hard.Output.Results.Zip(tiles.Output.Results, (h, t) => t.SplDb > h.SplDb + 1e-9 ? 1 : 0).Sum();
                    ctx.Assert("acoustic ceiling tiles lower SPL everywhere (weaker ceiling reflection)",
                        tileLouder == 0 && tileDrop > 0.3, $"mean drop {CheckContext.F(tileDrop)} dB, {tileLouder} receivers louder");
                }
            };
        }

        // -----------------------------------------------------------------
        // 5d. Free-standing wall and low screens: diffraction, smooth shadows
        // -----------------------------------------------------------------
        static Scenario ScreenDiffraction()
        {
            var spec = new ScenarioSpec
            {
                Name = "screen_diffraction",
                Description = "Open 16×12 m area (no enclosing walls) with a free-standing 6 m STC-45 wall at " +
                              "x = 0 and an omni talker at (−4, 0), 1.2 m high, Draft, surfaces non-reflecting. " +
                              "The shadow behind the wall must follow thin-screen diffraction (more loss at high " +
                              "frequencies, no hard edges); a 1.5 m screen must shield a talker at ear height " +
                              "but hardly a ceiling speaker.",
                Boundary = ScenarioSpec.Rectangle(-8.3, -6.3, 8.3, 6.3),
                Walls = { new WallSpec { X1 = 0, Y1 = -3, X2 = 0, Y2 = 3, Stc = 45 } },
                AnechoicWalls = true,
                Quality = CalculationQuality.Draft,
                Speakers = { new SpeakerSpec { X = -4, Y = 0, HeightM = 1.2, Profile = ScenarioSpec.Omni(90) } }
            };

            return new Scenario
            {
                Spec = spec,
                ViewerModes = new[] { VisualizationMode.SPL, VisualizationMode.SPL_4k },
                RevitModes = new[] { VisualizationMode.SPL },
                Checks = (run, ctx) =>
                {
                    var air = Air(run.Spec);
                    var src = run.Input.Sources[0].Position;
                    double FreeBand(ReceiverResult r, int k)
                    {
                        double d = Dist(r.Position, src);
                        return 90 - 10 * Math.Log10(7) - 20 * Math.Log10(d) - air[k] * d;
                    }

                    // Behind the middle of the wall: insertion loss rises with frequency
                    var behind = run.Nearest(2, 0);
                    double il250 = FreeBand(behind, 1) - behind.SplDbByBand[1];
                    double il4k = FreeBand(behind, 5) - behind.SplDbByBand[5];
                    ctx.InRange("insertion loss behind the wall at 250 Hz (diffraction around the ends)", il250, 8, 20, " dB");
                    ctx.Assert("insertion loss larger at 4 kHz than at 250 Hz", il4k > il250 + 5,
                        $"250 Hz {CheckContext.F(il250)} dB, 4 kHz {CheckContext.F(il4k)} dB");
                    ctx.Assert("sound reaches behind the wall by diffraction, not only through it (IL < STC contour)",
                        il250 < 45 - 8 - 5, $"250 Hz IL {CheckContext.F(il250)} dB vs 32 dB transmission-only");

                    // Smooth map: no jump between neighbouring receivers beyond what spreading gives
                    var byPos = run.Output.Results.ToDictionary(r => (Math.Round(r.Position.X, 2), Math.Round(r.Position.Y, 2)));
                    double worst = 0; ReceiverResult worstR = null;
                    foreach (var r in run.Output.Results)
                    {
                        if (Dist(r.Position, src) < 2) continue;
                        foreach (var (dx, dy) in new[] { (0.5, 0.0), (0.0, 0.5) })
                        {
                            if (!byPos.TryGetValue((Math.Round(r.Position.X + dx, 2), Math.Round(r.Position.Y + dy, 2)), out var n)) continue;
                            if (Math.Abs(r.Position.X) < 0.3 || Math.Abs(n.Position.X) < 0.3) continue; // straddles the wall itself
                            // within a metre of a wall end the diffracted field legitimately changes fast
                            bool nearEdge = new[] { r, n }.Any(q => new[] { -3.0, 3.0 }.Any(ey =>
                                Math.Sqrt(q.Position.X * q.Position.X + Math.Pow(q.Position.Y - ey, 2)) < 1.0));
                            if (nearEdge) continue;
                            double jump = Math.Abs(r.SplDb - n.SplDb);
                            if (jump > worst) { worst = jump; worstR = r; }
                        }
                    }
                    ctx.Assert("no hard shadow edges: neighbouring receivers (> 1 m from the wall ends) differ by < 4 dB", worst < 4,
                        $"largest step {CheckContext.F(worst)} dB at {worstR?.Position}");

                    // Low screen: shields a talker at ear height, hardly a ceiling speaker
                    var screenSpec = run.Spec.Clone("_screen");
                    screenSpec.Walls = new List<WallSpec> { new WallSpec { X1 = 0, Y1 = -6, X2 = 0, Y2 = 6, Stc = 30 } };
                    var screenTalker = screenSpec.Clone("_talker");
                    var noScreen = screenSpec.Clone("_none"); noScreen.Walls.Clear();
                    double ilTalker = IlWithHeight(screenTalker, noScreen, 1.2, 1.5);
                    double ilCeiling = IlWithHeight(screenTalker, noScreen, 3.0, 1.5);
                    ctx.InRange("1.5 m screen shields a talker at 1.2 m (receiver 2 m behind)", ilTalker, 6, 25, " dB");
                    // The ceiling speaker's path clears the screen top by 0.3 m: inside the low-frequency
                    // Fresnel zone, so a little bright-zone loss remains (Maekawa), far less than for the talker.
                    ctx.Assert("1.5 m screen affects a ceiling speaker at 3 m far less than a talker",
                        ilCeiling >= 0 && ilCeiling < 3 && ilCeiling < ilTalker / 3,
                        $"ceiling {CheckContext.F(ilCeiling)} dB, talker {CheckContext.F(ilTalker)} dB");
                }
            };
        }

        /// <summary>Insertion loss at (2, 0) of screen walls of the given height, for a speaker at the given height.</summary>
        static double IlWithHeight(ScenarioSpec withScreen, ScenarioSpec without, double speakerHeight, double screenHeight)
        {
            var a = withScreen.Clone(""); var b = without.Clone("");
            a.Speakers[0].HeightM = speakerHeight; b.Speakers[0].HeightM = speakerHeight;
            foreach (var w in a.Walls) w.HeightM = screenHeight;
            var ra = ScenarioRun.Execute(a); var rb = ScenarioRun.Execute(b);
            return rb.Nearest(2, 0).SplDb - ra.Nearest(2, 0).SplDb;
        }

        // -----------------------------------------------------------------
        // 5e. Boundary split into rooms: own volume, reverberant field and RT60
        // -----------------------------------------------------------------
        static Scenario TwoRooms()
        {
            var walls = ScenarioSpec.RectangleWalls(0, 0, 16, 8, 50, "concrete_200");
            walls.Add(new WallSpec { X1 = 10, Y1 = 0, X2 = 10, Y2 = 8, WallType = "concrete_200" });
            var spec = new ScenarioSpec
            {
                Name = "two_rooms",
                Description = "16×8 m boundary split by a full-height concrete wall into an 80 m² and a 48 m² " +
                              "room; ceiling cone in the large room, Full quality, RT60 0.8 s. Each room must get " +
                              "its own volume and reverberant field; the small room only what passes through the partition " +
                              "(L1 − R + 10·log S/A2); 'Per room' RT60 must follow each room's own geometry; door gaps " +
                              "(1.2 m and 0.7 m) merge the rooms; the plan rotated 30° gives the same rooms and levels.",
                Walls = walls,
                Quality = CalculationQuality.Full,
                Environment = new EnvironmentSettings { RT60ByBand = IecReference.Fill(0.8) },
                Speakers = { new SpeakerSpec { X = 5, Y = 4, HeightM = 3.0, Profile = ScenarioSpec.Cone(90, 60, -12) } }
            };

            return new Scenario
            {
                Spec = spec,
                ViewerModes = new[] { VisualizationMode.SPL, VisualizationMode.STI },
                Checks = (run, ctx) =>
                {
                    var rooms = run.Input.Rooms;
                    var areas = rooms.Select(r => r.EffectiveAreaM2).OrderByDescending(a => a).ToList();
                    ctx.Assert("boundary split into the two walled rooms (80 m² and 48 m², no open remainder)",
                        rooms.Count == 2 && Math.Abs(areas[0] - 80) < 1 && Math.Abs(areas[1] - 48) < 1,
                        string.Join(", ", rooms.Select(r => $"{r.Name}: {CheckContext.F(r.EffectiveAreaM2)} m²")));
                    int big = rooms.FindIndex(r => r.EffectiveAreaM2 > 60);
                    int wrong = run.Input.Receivers.Count(r => (r.Position.X < 10) != (r.RoomIndex == big));
                    ctx.Assert("every receiver assigned to the room it stands in", wrong == 0, $"{wrong} misassigned");

                    // Reverberant level in the large room follows its own volume (Barron, V = 80·3 m³)
                    var env = run.Spec.Environment;
                    double c = 331.3 + 0.606 * env.TemperatureC;
                    double[] qk = Analytic.BandQ(new SimpleConeProvider(90, 60, -12), flush: true);  // speakers flush at 3.0 m
                    var src = run.Input.Sources[0].Position;
                    double Barron(ReceiverResult r, double vol) => Analytic.Db(Enumerable.Range(0, 7).Sum(k =>
                        Math.Pow(10, 9) / 7 * 16 * Math.PI / (qk[k] * 0.161 * vol / env.RT60ByBand[k])
                        * Math.Exp(-13.82 * Dist(r.Position, src) / (c * env.RT60ByBand[k]))));
                    var far = run.Nearest(1, 1);
                    ctx.Assert("far corner of the large room is not below its own Barron reverberant level",
                        far.SplDb >= Barron(far, 240) - 0.05,
                        $"SPL {CheckContext.F(far.SplDb)} dB, Barron (80 m²) {CheckContext.F(Barron(far, 240))} dB");

                    var mergedSpec = run.Spec.Clone("_doorgap");
                    mergedSpec.Walls[4] = new WallSpec { X1 = 10, Y1 = 0, X2 = 10, Y2 = 3, WallType = "concrete_200" };
                    mergedSpec.Walls.Add(new WallSpec { X1 = 10, Y1 = 4.2, X2 = 10, Y2 = 8, WallType = "concrete_200" });
                    var merged = ScenarioRun.Execute(mergedSpec);
                    ctx.Assert("a 1.2 m door gap merges the two rooms into one volume",
                        merged.Input.Rooms.Count == 1, $"{merged.Input.Rooms.Count} rooms");
                    double gain = far.SplDb - merged.Nearest(1, 1).SplDb;
                    ctx.InRange("smaller room volume → stronger reverberant field in the large room (≈ 10·log(128/80))",
                        gain, 0.8, 3.0, " dB");

                    // Small room: no reverberant field from a speaker behind a closed wall
                    var smallRoom = run.Output.Results.Where(r => r.Position.X > 10.5).ToList();
                    double gap = run.Output.Results.Where(r => r.Position.X < 9.5).Average(r => r.SplDb) - smallRoom.Average(r => r.SplDb);
                    ctx.Assert("small room is far quieter (only transmission through the concrete wall)", gap > 20,
                        $"{CheckContext.F(gap)} dB");
                    // Small room: the large room's reverberant sound comes through the partition (EN ISO 12354-1):
                    // L2 = L1 − R + 10·log(S/A2), L1 the large room's Barron level at the partition (5 m from the
                    // speaker), R the concrete wall's in-situ TL, S = 8 × 3 m², A2 = 0.161·V2/T. Independent of
                    // SPLCalculator; the direct ray through the wall only adds a little on top.
                    double[] tlConcrete = Analytic.WallTl(WallTypeCatalog.FindByKey("concrete_200").InsulationByBand);
                    double l2 = Analytic.Db(Enumerable.Range(0, 7).Sum(k =>
                        Math.Pow(10, 9) / 7 * 16 * Math.PI / (qk[k] * 0.161 * 240 / env.RT60ByBand[k])
                        * Math.Exp(-13.82 * 5.0 / (c * env.RT60ByBand[k]))
                        * Math.Pow(10, -tlConcrete[k] / 10) * 24 / (0.161 * 144 / env.RT60ByBand[k])));
                    double smallMean = Analytic.Db(smallRoom.Average(r => Math.Pow(10, r.SplDb / 10)));
                    ctx.InRange("small room gets the large room's reverberant sound through the partition (L1 − R + 10·log S/A2)",
                        smallMean - l2, -0.1, 3.0, " dB above the transmitted reverberant level");

                    var slowSpec = run.Spec.Clone("_rt60x3");
                    slowSpec.Environment.RT60ByBand = IecReference.Fill(2.4);
                    var slow = ScenarioRun.Execute(slowSpec);
                    double smallShift = slow.Output.Results.Zip(run.Output.Results, (a2, b2) => a2.SplDb - b2.SplDb)
                        .Where((d, i) => run.Output.Results[i].Position.X > 10.5).Average();
                    double bigShift = slow.Output.Results.Zip(run.Output.Results, (a2, b2) => a2.SplDb - b2.SplDb)
                        .Where((d, i) => run.Output.Results[i].Position.X < 9.5).Average();
                    // Tripling T raises the source room's reverberant level (≈ +4.8 dB less the Barron decay) and,
                    // through a partition into a room that also absorbs a third as much, the transmitted level twice as much
                    ctx.Assert("longer RT60 raises the source room's level, and the room behind the partition by more (both rooms reverberate)",
                        bigShift > 2 && smallShift > bigShift && smallShift < 10,
                        $"large room +{CheckContext.F(bigShift)} dB, small room +{CheckContext.F(smallShift)} dB");

                    // The same plan rotated 30° (walls in any direction must split into the same rooms), and a 0.7 m door
                    var rotSpec = run.Spec.Clone("_rot30");
                    double ra = 30 * Math.PI / 180;
                    (double X, double Y) R(double x, double y) => (Math.Cos(ra) * x - Math.Sin(ra) * y + 1000, Math.Sin(ra) * x + Math.Cos(ra) * y - 500);
                    foreach (var w in rotSpec.Walls) { (w.X1, w.Y1) = R(w.X1, w.Y1); (w.X2, w.Y2) = R(w.X2, w.Y2); }
                    foreach (var sp in rotSpec.Speakers) (sp.X, sp.Y) = R(sp.X, sp.Y);
                    var rot = ScenarioRun.Execute(rotSpec);
                    var rotAreas = rot.Input.Rooms.Select(r => r.EffectiveAreaM2).OrderByDescending(a => a).ToList();
                    ctx.Assert("rotated 30°: same two rooms (80 m² and 48 m²)",
                        rot.Input.Rooms.Count == 2 && Math.Abs(rotAreas[0] - 80) < 1 && Math.Abs(rotAreas[1] - 48) < 1,
                        string.Join(", ", rot.Input.Rooms.Select(r => $"{r.Name}: {CheckContext.F(r.EffectiveAreaM2)} m²")));
                    double rotSmall = Analytic.Db(rot.Output.Results.Where(r => rot.Input.Rooms[rot.Input.Receivers[r.ReceiverIndex].RoomIndex].EffectiveAreaM2 < 60)
                        .Average(r => Math.Pow(10, r.SplDb / 10)));
                    ctx.Near("rotated 30°: small room level unchanged", rotSmall, smallMean, 0.5, " dB");

                    var doorSpec = run.Spec.Clone("_door07");
                    doorSpec.Walls[4] = new WallSpec { X1 = 10, Y1 = 0, X2 = 10, Y2 = 3.65, WallType = "concrete_200" };
                    doorSpec.Walls.Add(new WallSpec { X1 = 10, Y1 = 4.35, X2 = 10, Y2 = 8, WallType = "concrete_200" });
                    var door = ScenarioRun.Execute(doorSpec);
                    ctx.Assert("a 0.7 m door gap also merges the rooms (door gaps are never closed)",
                        door.Input.Rooms.Count == 1, $"{door.Input.Rooms.Count} rooms");

                    // Per-room RT60 from each room's own geometry
                    var autoSpec = run.Spec.Clone("_auto_rt60");
                    autoSpec.AutoRt60PerRoom = true;
                    var auto = ScenarioRun.Execute(autoSpec);
                    ctx.Assert("'Per room' RT60 sets an RT60 on every room",
                        auto.Input.Rooms.All(r => r.RT60ByBand != null && r.RT60ByBand.Length == 7), "");
                    var bigRoom = auto.Input.Rooms.First(r => r.EffectiveAreaM2 > 60);
                    // Independent Eyring: 10×8×3 m, all four sides concrete, concrete floor, plasterboard ceiling
                    double alpha = (80 * 0.02 + 80 * 0.05 + 36 * 3 * 0.02) / (160 + 108);
                    double m = OctaveBands.ComputeAirAbsorption(env.TemperatureC, env.RelativeHumidityPct)[2] / 4.3429;
                    double expected500 = 0.161 * 240 / (-268 * Math.Log(1 - alpha) + 4 * m * 240);
                    ctx.Near("large room RT60 at 500 Hz = Eyring for its own 10×8×3 m geometry",
                        bigRoom.RT60ByBand[2], expected500, 0.02, " s");
                    var smallR = auto.Input.Rooms.First(r => r.EffectiveAreaM2 < 60);
                    ctx.Assert("smaller room gets a shorter RT60 (same materials, smaller volume)",
                        smallR.RT60ByBand[2] < bigRoom.RT60ByBand[2],
                        $"48 m²: {CheckContext.F(smallR.RT60ByBand[2])} s, 80 m²: {CheckContext.F(bigRoom.RT60ByBand[2])} s");
                    double splAuto = auto.Nearest(1, 1).SplDb;
                    ctx.Assert("longer auto RT60 (bare concrete) raises the large room's reverberant level",
                        bigRoom.RT60ByBand[2] > 0.8 && splAuto > far.SplDb,
                        $"{CheckContext.F(far.SplDb)} → {CheckContext.F(splAuto)} dB");
                }
            };
        }

        // -----------------------------------------------------------------
        // 5e1. Sound insulation per octave band
        // -----------------------------------------------------------------
        static Scenario WallInsulationPerBand()
        {
            // A light stud wall and a heavy wall can have the same rating: the first lets the low bands through
            double[] light = { 17, 27, 38, 46, 52, 48, 50 };
            var walls = ScenarioSpec.RectangleWalls(0, 0, 16, 8, 50, "concrete_200");
            walls.Add(new WallSpec { X1 = 10, Y1 = 0, X2 = 10, Y2 = 8, WallType = "metal_stud", Insulation = light });
            var spec = new ScenarioSpec
            {
                Name = "wall_insulation",
                Description = "The two_rooms layout with a partition whose R values per octave band were typed in " +
                              "(17/27/38/46/52/48/50 dB), Full quality. The level behind it must follow the values band by band, " +
                              "and two partitions with the same rating but another spectrum must differ in level.",
                Walls = walls,
                Quality = CalculationQuality.Full,
                Environment = new EnvironmentSettings { RT60ByBand = IecReference.Fill(0.8) },
                Speakers = { new SpeakerSpec { X = 5, Y = 4, HeightM = 3.0, Profile = ScenarioSpec.Cone(100, 60, -12) } }
            };

            return new Scenario
            {
                Spec = spec,
                ViewerModes = new[] { VisualizationMode.SPL_A, VisualizationMode.STI },
                Checks = (run, ctx) =>
                {
                    double[] Behind(ScenarioRun r) => Enumerable.Range(0, 7).Select(k => Analytic.Db(r.Output.Results
                        .Where(x => x.Position.X > 10.5).Average(x => Math.Pow(10, x.SplDbByBand[k] / 10)))).ToArray();
                    double DbaBehind(ScenarioRun r) => Analytic.Db(r.Output.Results.Where(x => x.Position.X > 10.5).Average(x => Math.Pow(10, x.SplDbA / 10)));
                    ScenarioRun With(string suffix, string type, double[] own)
                    {
                        var other = run.Spec.Clone(suffix);
                        other.Walls[4].WallType = type;
                        other.Walls[4].Insulation = own;
                        return ScenarioRun.Execute(other);
                    }

                    ComputeWall partition = run.Input.Walls[4];
                    ctx.Assert("the typed values reach the calculation", partition.InsulationByBand.SequenceEqual(light),
                        string.Join("/", partition.InsulationByBand));
                    ctx.Assert("their rating is Rw by ISO 717-1", partition.StcRating == WallInsulation.Rating(light), $"Rw {partition.StcRating}");
                    ctx.Assert("the other walls keep their type's values",
                        run.Input.Walls[0].InsulationByBand.SequenceEqual(WallTypeCatalog.FindByKey("concrete_200").InsulationByBand), "");

                    // Only one band better by 9 dB: only that band drops, by the 9 dB
                    var better = (double[])light.Clone();
                    better[1] += 9;
                    double[] a = Behind(run), b = Behind(With("_250", "metal_stud", better));
                    ctx.Near("9 dB more at 250 Hz lowers that band behind the partition by 9 dB", a[1] - b[1], 9, 0.3, " dB");
                    double others = Enumerable.Range(0, 7).Where(k => k != 1).Max(k => Math.Abs(a[k] - b[k]));
                    ctx.Assert("the other bands stay the same", others < 1e-9, $"max change {CheckContext.F(others)} dB");

                    // Reverberant sound through the partition per band, worked out here (EN ISO 12354-1), as in two_rooms
                    var env = run.Spec.Environment;
                    double c = 331.3 + 0.606 * env.TemperatureC;
                    double[] qk = Analytic.BandQ(new SimpleConeProvider(100, 60, -12), flush: true);
                    double[] tl = Analytic.WallTl(light);
                    double[] above = Enumerable.Range(0, 7).Select(k => a[k] - Analytic.Db(
                        Math.Pow(10, 10) / 7 * 16 * Math.PI / (qk[k] * 0.161 * 240 / env.RT60ByBand[k])
                        * Math.Exp(-13.82 * 5.0 / (c * env.RT60ByBand[k]))
                        * Math.Pow(10, -tl[k] / 10) * 24 / (0.161 * 144 / env.RT60ByBand[k]))).ToArray();
                    ctx.Assert("every band behind the partition is at L1 − R + 10·log(S/A2), plus at most 4 dB direct sound",
                        above.All(d => d > -0.1 && d < 4), string.Join(" / ", above.Select(CheckContext.F)) + " dB above it");

                    // Same rating, other spectrum: concrete moved to the light wall's rating
                    int rw = WallInsulation.Rating(light);
                    double[] concrete = WallTypeCatalog.FindByKey("concrete_150").InsulationByBand;
                    double[] heavy = concrete.Select(v => v + rw - WallInsulation.Rating(concrete)).ToArray();
                    ScenarioRun heavyRun = With("_heavy", "concrete_150", heavy);
                    double dA = DbaBehind(run) - DbaBehind(heavyRun);
                    double low = a[0] - Behind(heavyRun)[0];
                    ctx.Assert("a light and a heavy wall of the same rating: the light one lets more bass through",
                        WallInsulation.Rating(heavy) == rw && low > 3, $"Rw {rw}: 125 Hz +{CheckContext.F(low)} dB, dBA {CheckContext.F(dA)}");
                }
            };
        }

        // -----------------------------------------------------------------
        // 5e2. What the model says the ceilings are made of
        // -----------------------------------------------------------------
        static Scenario CeilingMaterials()
        {
            // Four like rooms; only what the model says about their ceilings differs
            const double w = 8, d = 7, h = 3;
            var types = new[]
            {
                (Room: "Classroom 1", Hit: new CeilingHit(h, true, "Compound Ceiling:A_kipsripplagi 1x13", "Karkass", "Kipsplaat") { LayersInOrder = true }),
                (Room: "Classroom 2", Hit: new CeilingHit(h, true, "L-2", "Karkass", "RAL 9010") { LayersInOrder = true, Notes = "Akustiline ripplagi 600x600, αw=0,95" }),
                (Room: "Classroom 3", Hit: new CeilingHit(h, false, "VL-05", "Parkett", "Õõnespaneel 265") { LayersInOrder = true }),
                (Room: "Classroom 4", Hit: new CeilingHit(h, true, "L-9", "RAL 9010") { LayersInOrder = true })
            };
            var expected = new WallAbsorptionPreset?[] { WallAbsorptionPreset.Drywall, WallAbsorptionPreset.MineralWoolTile, WallAbsorptionPreset.Concrete, null };

            var walls = ScenarioSpec.RectangleWalls(0, 0, 4 * w, d, 50, "concrete_200");
            for (int i = 1; i < 4; i++) walls.Add(new WallSpec { X1 = i * w, Y1 = 0, X2 = i * w, Y2 = d, WallType = "concrete_200" });
            var spec = new ScenarioSpec
            {
                Name = "ceiling_materials",
                Description = "Four like classrooms, 8×7×3 m with concrete walls and two ceiling speakers each. Only their ceilings in the model " +
                              "differ: plasterboard, class A tiles (said in the description), the bare hollow-core floor above, and a type whose " +
                              "name says nothing, which counts as the area's ceiling (wood). Reverberation and STI must follow each room's own.",
                Walls = walls,
                Quality = CalculationQuality.Full,
                AutoRt60PerRoom = true,
                Occupants = 40,
                Environment = new EnvironmentSettings { FloorSurface = WallAbsorptionPreset.Wood, CeilingSurface = WallAbsorptionPreset.Wood }
            };
            for (int i = 0; i < 4; i++)
            {
                var settings = new RoomSettings { AnchorX = (i + 0.5) * w, AnchorY = d / 2 };
                var room = new RoomPolygon { Vertices = { new Vec2(i * w, 0), new Vec2((i + 1) * w, 0), new Vec2((i + 1) * w, d), new Vec2(i * w, d) } };
                new ModelRoomInfo { RayCount = 1, Hits = { types[i].Hit }, RevitRoomName = types[i].Room, RevitRoomAreaM2 = w * d }.ApplyTo(settings, room);
                spec.RoomSettings.Add(settings);
                foreach (double y in new[] { 1.75, 5.25 })
                    spec.Speakers.Add(new SpeakerSpec { X = (i + 0.5) * w, Y = y, HeightM = h, Profile = ScenarioSpec.Cone(90) });
            }

            return new Scenario
            {
                Spec = spec,
                ViewerModes = new[] { VisualizationMode.STI, VisualizationMode.SPL_A },
                Checks = (run, ctx) =>
                {
                    int[] idx = types.Select(t => run.Input.Rooms.FindIndex(r => r.Name == t.Room)).ToArray();
                    if (!ctx.Assert("every room is found by its name in the model", idx.All(i => i >= 0), string.Join(", ", run.Input.Rooms.Select(r => r.Name)))) return;
                    RoomPolygon R(int i) => run.Input.Rooms[idx[i]];
                    for (int i = 0; i < 4; i++)
                        ctx.Assert($"{types[i].Room}: '{types[i].Hit.TypeName}' counts as {expected[i]?.ToString() ?? "the area's"}",
                            R(i).CeilingParts?.Single().Surface == expected[i], R(i).CeilingSurfaceSource.ToString());

                    // Eyring for each room worked out here
                    double[] Alpha(WallAbsorptionPreset p) => OctaveBands.AbsorptionPresets[p];
                    double v = w * d * h, surface = 2 * w * d + 2 * (w + d) * h, air = 4 * Air(run.Spec)[2] / 4.342944819 * v;
                    for (int i = 0; i < 4; i++)
                    {
                        double a = w * d * (Alpha(expected[i] ?? WallAbsorptionPreset.Wood)[2] + Alpha(WallAbsorptionPreset.Wood)[2])
                            + 2 * (w + d) * h * Alpha(WallAbsorptionPreset.Concrete)[2] + 10 * RoomAcoustics.PersonAbsorptionM2[2];
                        double t = 0.161 * v / (-surface * Math.Log(1 - a / surface) + air);
                        ctx.Near($"{types[i].Room}: RT60 at 500 Hz follows its ceiling (Eyring)", R(i).RT60ByBand[2], t, 0.05 * t, " s");
                    }

                    double Mean(ScenarioRun r, int i, Func<ReceiverResult, double> f) => r.Output.Results.Where(x => x.RoomIndex == idx[i]).Average(f);
                    double[] sti = Enumerable.Range(0, 4).Select(i => Mean(run, i, r => r.Sti)).ToArray();
                    ctx.Assert("speech is clearest under the tiles and worst under the bare concrete", sti[1] > sti.Where((_, i) => i != 1).Max() + 0.1 && sti[2] < sti.Where((_, i) => i != 2).Min(),
                        "STI " + string.Join(" / ", sti.Select(CheckContext.F)));

                    // The same rooms with one ceiling chosen for the whole area, as before the model was read
                    for (int i = 0; i < 4; i++)
                    {
                        ScenarioSpec all = run.Spec.Clone("_all" + i);
                        foreach (RoomSettings s in all.RoomSettings) s.ModelCeiling = null;
                        all.Environment.CeilingSurface = expected[i] ?? WallAbsorptionPreset.Wood;
                        ScenarioRun same = ScenarioRun.Execute(all);
                        double worstSti = 0, worstSpl = 0;
                        for (int k = 0; k < run.Output.Results.Count; k++)
                        {
                            ReceiverResult x = run.Output.Results[k], y = same.Output.Results[k];
                            if (x.RoomIndex != idx[i]) continue;
                            worstSti = Math.Max(worstSti, Math.Abs(x.Sti - y.Sti));
                            worstSpl = Math.Max(worstSpl, Math.Abs(x.SplDb - y.SplDb));
                        }
                        ctx.Assert($"{types[i].Room}: as if the whole area had its ceiling", worstSti < 0.005 && worstSpl < 0.05,
                            $"at most {worstSti:F4} STI, {worstSpl:F3} dB");
                    }

                    ScenarioSpec chosen = run.Spec.Clone("_chosen");
                    chosen.CeilingTypes.Add(new CeilingTypeChoice { Name = "L-9", Surface = WallAbsorptionPreset.WoodWool });
                    ScenarioRun choice = ScenarioRun.Execute(chosen);
                    ctx.Assert("choosing the material of the unknown type counts in its room", Mean(choice, 3, r => r.Sti) > sti[3] + 0.05 && Math.Abs(Mean(choice, 0, r => r.Sti) - sti[0]) < 0.001,
                        $"STI {CheckContext.F(sti[3])} → {CheckContext.F(Mean(choice, 3, r => r.Sti))}");
                }
            };
        }

        // -----------------------------------------------------------------
        // 5e2b. Ceiling height and background noise per room
        // -----------------------------------------------------------------
        static Scenario RoomHeightAndNoise()
        {
            var walls = ScenarioSpec.RectangleWalls(0, 0, 24, 12, 50, "concrete_200");
            walls.Add(new WallSpec { X1 = 16, Y1 = 0, X2 = 16, Y2 = 12, WallType = "concrete_200" });
            var hall = new RoomSettings { AnchorX = 8, AnchorY = 6, CeilingHeightM = 7.0, Name = "Hall" };
            var plant = new RoomSettings
            {
                AnchorX = 20, AnchorY = 6, BackgroundNoiseByBand = (double[])NoisePresets.Find("NC-60").Bands.Clone(), Name = "Plant room"
            };
            var spec = new ScenarioSpec
            {
                Name = "room_height_and_noise",
                Description = "A bare 16×12 m concrete hall, 7 m high (typed on the Room page), next to a 8×12 m room with NC-60 " +
                              "noise. Only wall speakers, so without the typed height 3 m would be assumed: the hall's volume, RT60 " +
                              "and level must follow the 7 m, and the noise may change STI in its own room only.",
                Walls = walls,
                Quality = CalculationQuality.Full,
                AutoRt60PerRoom = true,
                Environment = new EnvironmentSettings { FloorSurface = WallAbsorptionPreset.Concrete, CeilingSurface = WallAbsorptionPreset.Concrete },
                Speakers =
                {
                    new SpeakerSpec { X = 0.2, Y = 6, HeightM = 2.5, FacingX = 1, Profile = ScenarioSpec.WallMount(95) },
                    new SpeakerSpec { X = 23.8, Y = 6, HeightM = 2.5, FacingX = -1, Profile = ScenarioSpec.WallMount(95) }
                },
                RoomSettings = { hall, plant }
            };

            return new Scenario
            {
                Spec = spec,
                ViewerModes = new[] { VisualizationMode.SPL, VisualizationMode.STI },
                Checks = (run, ctx) =>
                {
                    var rooms = run.Input.Rooms;
                    int hallIdx = rooms.FindIndex(r => r.Name == "Hall"), plantIdx = rooms.FindIndex(r => r.Name == "Plant room");
                    ctx.Assert("both rooms take their name from their settings", hallIdx >= 0 && plantIdx >= 0,
                        string.Join(", ", rooms.Select(r => r.Name)));
                    ctx.Near("typed ceiling height used", rooms[hallIdx].CeilingHeightM, 7.0, 1e-9, " m");
                    ctx.Assert("a room without height or ceiling speakers says it is assumed",
                        rooms[plantIdx].CeilingSource == CeilingHeightSource.Assumed, rooms[plantIdx].CeilingSource.ToString());

                    // Eyring for the hall worked out here: V = 16·12·7, all surfaces concrete, 4mV air
                    double[] a = OctaveBands.AbsorptionPresets[WallAbsorptionPreset.Concrete];
                    double[] air = Air(run.Spec);
                    double v = 16 * 12 * 7, surface = 2 * 16 * 12 + 2 * (16 + 12) * 7;
                    double expected = 0.161 * v / (-surface * Math.Log(1 - a[2]) + 4 * air[2] / 4.342944819 * v);
                    ctx.Near("hall RT60 at 500 Hz follows its 7 m volume (Eyring)", rooms[hallIdx].RT60ByBand[2], expected, 0.05 * expected, " s");

                    ScenarioRun With(Action<ScenarioSpec> change, string suffix)
                    {
                        var other = run.Spec.Clone(suffix);
                        change(other);
                        return ScenarioRun.Execute(other);
                    }
                    double Mean(ScenarioRun r, int room, Func<ReceiverResult, double> f) => r.Output.Results.Where(x => x.RoomIndex == room).Average(f);

                    var assumed = With(sp => sp.RoomSettings[0].CeilingHeightM = null, "_assumed");
                    double dSti = Mean(run, hallIdx, r => r.Sti) - Mean(assumed, hallIdx, r => r.Sti);
                    double dSpl = Mean(run, hallIdx, r => r.SplDb) - Mean(assumed, hallIdx, r => r.SplDb);
                    ctx.Assert("the 7 m height lowers STI in the hall compared with the assumed 3 m", dSti < -0.02,
                        $"STI {CheckContext.F(dSti)}, SPL {CheckContext.F(dSpl)} dB, RT60 500 Hz {CheckContext.F(assumed.Input.Rooms[hallIdx].RT60ByBand[2])} → {CheckContext.F(rooms[hallIdx].RT60ByBand[2])} s");

                    var fromSlab = With(sp =>
                    {
                        sp.RoomSettings[0].CeilingHeightM = null;
                        sp.RoomSettings[0].ModelHeightM = 7.0;
                        sp.RoomSettings[0].ModelHeightSource = CeilingHeightSource.ModelSlab;
                    }, "_slab");
                    ctx.Assert("a height read from the model gives the same results as typing it",
                        fromSlab.Output.Results.Zip(run.Output.Results, (x, y) => x.SplDb == y.SplDb && x.Sti == y.Sti).All(b => b), "");

                    // Noise: the plant room as if the whole area had NC-60, the hall as if nobody had
                    var quiet = With(sp => sp.RoomSettings[1].BackgroundNoiseByBand = null, "_quiet");
                    var loud = With(sp =>
                    {
                        sp.RoomSettings[1].BackgroundNoiseByBand = null;
                        sp.Environment.BackgroundNoiseByBand = (double[])NoisePresets.Find("NC-60").Bands.Clone();
                    }, "_loud");
                    int wrong = 0;
                    for (int i = 0; i < run.Output.Results.Count; i++)
                    {
                        ReceiverResult r = run.Output.Results[i];
                        var same = r.RoomIndex == plantIdx ? loud : quiet;
                        if (r.Sti != same.Output.Results[i].Sti || r.SplDb != quiet.Output.Results[i].SplDb) wrong++;
                    }
                    ctx.Assert("a room's own noise changes STI in that room only, and no levels", wrong == 0, $"{wrong} points differ");
                    ctx.Assert("NC-60 lowers STI in the plant room",
                        Mean(run, plantIdx, r => r.Sti) < Mean(quiet, plantIdx, r => r.Sti) - 0.02,
                        $"{CheckContext.F(Mean(quiet, plantIdx, r => r.Sti))} → {CheckContext.F(Mean(run, plantIdx, r => r.Sti))}");
                }
            };
        }

        static Scenario CompareLayouts()
        {
            var walls = ScenarioSpec.RectangleWalls(0, 0, 20, 11, 45, "brick_100");
            walls.Add(new WallSpec { X1 = 0, Y1 = 8, X2 = 20, Y2 = 8, WallType = "brick_100" });
            walls.Add(new WallSpec { X1 = 12, Y1 = 0, X2 = 12, Y2 = 8, WallType = "brick_100" });
            SpeakerSpec Speaker(double x, double y) => new SpeakerSpec { X = x, Y = y, HeightM = 3.0, Profile = ScenarioSpec.Cone(90, 60, -12) };
            var before = new ScenarioSpec
            {
                Name = "before",
                Walls = walls,
                GridSpacingM = 0.5,
                Quality = CalculationQuality.Full,
                Environment = new EnvironmentSettings { RT60ByBand = IecReference.Fill(0.6) },
                // The large room's two speakers stand together at one end; the small room has two, the corridor one
                Speakers = { Speaker(1, 4), Speaker(2.5, 4), Speaker(14, 4), Speaker(10, 9.5), Speaker(18, 4) }
            };
            ScenarioSpec spec = before.Clone();
            spec.Name = "compare_layouts";
            spec.Description = "One floor with two speaker layouts, compared as on the Results page: the large room's two speakers " +
                               "are spread out, the small room loses one of its two, the corridor stays. The difference must be " +
                               "the plain difference of the two runs, positive where a speaker came closer, and the rooms " +
                               "must read better, worse and unchanged. Another grid step may only cost a small interpolation error.";
            spec.Speakers[0].X = 4;
            spec.Speakers[1].X = 9;
            spec.Speakers.RemoveAt(4);

            return new Scenario
            {
                Spec = spec,
                Before = before,
                ViewerModes = new[] { VisualizationMode.SPL, VisualizationMode.STI },
                Checks = (run, ctx) =>
                {
                    AreaComparison c = run.CompareWith(run.Before);
                    ctx.Assert("a copy of an area has the same grid: every point has its pair",
                        c.CommonPoints == run.Output.Results.Count && c.Notes.Count == 0, $"{c.CommonPoints} of {run.Output.Results.Count}; {string.Join(" ", c.Notes)}");

                    // The difference, worked out from the two result lists by position
                    var old = run.Before.Output.Results.ToDictionary(r => (Math.Round(r.Position.X, 4), Math.Round(r.Position.Y, 4)));
                    double worst = 0;
                    foreach (VisualizationMode m in RoomStatisticsCalculator.SummaryModes)
                    {
                        double[] d = c.Differences(m);
                        for (int i = 0; i < d.Length; i++)
                        {
                            ReceiverResult r = run.Output.Results[i];
                            double expected = HeatmapMath.GetValue(r, m) - HeatmapMath.GetValue(old[(Math.Round(r.Position.X, 4), Math.Round(r.Position.Y, 4))], m);
                            worst = Math.Max(worst, Math.Abs(d[i] - expected));
                        }
                    }
                    ctx.Near("the difference is this run minus the other at the same point, for every quantity", worst, 0, 1e-9);

                    double[] spl = c.Differences(VisualizationMode.SPL);
                    double At(double x, double y) => spl[Enumerable.Range(0, spl.Length).OrderBy(i =>
                        Math.Pow(run.Output.Results[i].Position.X - x, 2) + Math.Pow(run.Output.Results[i].Position.Y - y, 2)).First()];
                    ctx.Assert("higher where a speaker came to, lower where one left", At(9, 4) > 3 && At(1, 4) < -2 && At(18, 4) < -5,
                        $"{CheckContext.F(At(9, 4))} dB at the new place, {CheckContext.F(At(1, 4))} dB at the old one, {CheckContext.F(At(18, 4))} dB under the removed speaker");
                    ctx.Assert("the corridor barely changes", Math.Abs(At(10, 9.5)) < 0.1, $"{CheckContext.F(At(10, 9.5))} dB");

                    ctx.Assert("what was changed is named", c.Changes.SpeakerText == "2 speakers moved, 1 removed" && c.Changes.OtherInputs.Count == 0,
                        $"{c.Changes.SpeakerText}; {string.Join(", ", c.Changes.OtherInputs)}");
                    string Changes() => string.Join(", ", c.Rows.Select(r => $"{r.Name}: {r.ChangeText} ({r.Facts}; {string.Join("; ", r.Values.Select(v => v.Text + (v.ChangeText == "" ? "" : ", " + v.ChangeText)))})"));
                    ctx.Assert("the large room is better, the small one worse, the corridor the same",
                        c.Rows.Count == 3 && c.Rows[0].Change == ChangeKind.Worse && c.Rows[1].Change == ChangeKind.Better && c.Rows[2].Change == ChangeKind.Same
                        && c.Headline == "Better in 1 room, worse in 1, no real change in 1", $"{c.Headline}: {Changes()}");

                    AreaComparison back = run.Before.CompareWith(run);
                    double asym = c.Differences(VisualizationMode.STI).Zip(back.Differences(VisualizationMode.STI), (a, b) => Math.Abs(a + b)).Max();
                    ctx.Near("compared the other way round, every sign turns", asym, 0, 1e-9);

                    AreaComparison self = run.CompareWith(run);
                    ctx.Assert("a layout compared with itself shows no change", self.Differences(VisualizationMode.SPL).All(d => d == 0)
                        && self.Rows.All(r => r.Change == ChangeKind.Same), self.Headline);

                    // The same layout on another grid: what is left is the error of reading between points
                    var fineSpec = run.Spec.Clone("_other_grid");
                    fineSpec.GridSpacingM = 0.4;
                    AreaComparison grid = run.CompareWith(ScenarioRun.Execute(fineSpec));
                    double[] err = grid.Differences(VisualizationMode.SPL).Where(d => !double.IsNaN(d)).Select(Math.Abs).OrderBy(d => d).ToArray();
                    double[] errSti = grid.Differences(VisualizationMode.STI).Where(d => !double.IsNaN(d)).Select(Math.Abs).OrderBy(d => d).ToArray();
                    ctx.Assert("the same layout on a 0.4 m grid: every point is found and 95 % differ by less than 0.5 dB and 0.02 STI",
                        grid.CommonPoints >= run.Output.Results.Count * 0.98 && err[(int)(err.Length * 0.95)] < 0.5 && errSti[(int)(errSti.Length * 0.95)] < 0.02,
                        $"{grid.CommonPoints} of {run.Output.Results.Count} points; P95 {CheckContext.F(err[(int)(err.Length * 0.95)])} dB, max {CheckContext.F(err.Last())} dB; " +
                        $"STI P95 {CheckContext.F(errSti[(int)(errSti.Length * 0.95)])}, max {CheckContext.F(errSti.Last())}");
                    ctx.Assert("and no room reads better or worse for it", grid.Rows.All(r => r.Change == ChangeKind.Same),
                        string.Join(", ", grid.Rows.Select(r => $"{r.Name}: {r.ChangeText} ({string.Join("; ", r.Values.Select(v => v.Text))})")));
                }
            };
        }

        // -----------------------------------------------------------------
        // 5e2c. Calculating one picked room of the layout
        // -----------------------------------------------------------------
        static Scenario SelectedRoom()
        {
            Scenario whole = TwoRooms();
            var spec = whole.Spec.Clone();
            spec.Name = "selected_room";
            spec.Description = "The two_rooms plan with the small 48 m² room picked (a point inside it): only its " +
                               "listener points are calculated, and each must equal the whole-boundary run at the same " +
                               "point (the large room's reverberant sound through the partition included). Picking the " +
                               "large room, and a Revit room outline (finish faces), limit the points the same way.";
            spec.PickRoomX = 13;
            spec.PickRoomY = 4;

            return new Scenario
            {
                Spec = spec,
                ViewerModes = new[] { VisualizationMode.SPL },
                Checks = (run, ctx) =>
                {
                    var wholeSpec = run.Spec.Clone("_whole");
                    wholeSpec.PickRoomX = wholeSpec.PickRoomY = null;
                    var all = ScenarioRun.Execute(wholeSpec);

                    var pts = run.Input.Receivers;
                    int outside = pts.Count(r => r.Position.X < 10);
                    int expected = all.Input.Receivers.Count(r => r.Position.X > 10);
                    ctx.Assert("only the picked room's points are calculated",
                        outside == 0 && pts.Count == expected && pts.Count > 0,
                        $"{pts.Count} points ({outside} outside the room), whole run has {expected} in it of {all.Input.Receivers.Count}");
                    ctx.Assert("points renumbered from 0", pts.Select((r, i) => r.Index == i).All(b => b), "");
                    ctx.Assert("the layout's rooms all stay in the calculation",
                        run.Input.Rooms.Count == all.Input.Rooms.Count, $"{run.Input.Rooms.Count} vs {all.Input.Rooms.Count}");
                    ctx.Assert("the room the points stand in takes the picked room's name",
                        pts.All(r => run.Input.Rooms[r.RoomIndex].Name.StartsWith("Picked room")),
                        string.Join(", ", run.Input.Rooms.Select(r => r.Name)));

                    double worstSpl = 0, worstSti = 0;
                    foreach (ReceiverResult r in run.Output.Results)
                    {
                        ReceiverResult w = all.Nearest(r.Position.X, r.Position.Y);
                        worstSpl = Math.Max(worstSpl, Math.Abs(r.SplDb - w.SplDb));
                        worstSti = Math.Max(worstSti, Math.Abs(r.Sti - w.Sti));
                    }
                    ctx.Near("levels equal the whole-boundary run at the same points (largest SPL difference)", worstSpl, 0, 0.01, " dB");
                    ctx.Near("STI equals the whole-boundary run at the same points (largest difference)", worstSti, 0, 0.001, "");

                    var bigSpec = run.Spec.Clone("_large");
                    bigSpec.PickRoomX = 5;
                    var big = ScenarioRun.Execute(bigSpec);
                    ctx.Assert("picking the large room calculates only its points",
                        big.Input.Receivers.All(r => r.Position.X < 10) &&
                        big.Input.Receivers.Count == all.Input.Receivers.Count(r => r.Position.X < 10),
                        $"{big.Input.Receivers.Count} points");

                    var revitSpec = run.Spec.Clone("_revit_room");
                    revitSpec.PickedRoomOutline = ScenarioSpec.Rectangle(10.1, 0.1, 15.9, 7.9);
                    var revit = ScenarioRun.Execute(revitSpec);
                    ctx.Assert("a Revit room outline (finish faces) limits the points to inside its walls",
                        revit.Input.Receivers.Count > 0 && revit.Input.Receivers.All(r =>
                            r.Position.X > 10.1 && r.Position.X < 15.9 && r.Position.Y > 0.1 && r.Position.Y < 7.9),
                        $"{revit.Input.Receivers.Count} points");

                    var pre = RunPreflight.Check(new PreflightInput
                    {
                        Boundary = new List<RoomPolygon> { new RoomPolygon { Vertices = ScenarioSpec.Rectangle(0, 0, 16, 8) } },
                        WallLineStyleCount = 1,
                        CalculationRoom = run.Spec.PickedRoom(run.Spec.WallSegments()),
                        Speakers = new List<SpeakerInstance> { new SpeakerInstance { Position = new Vec3(5, 4, 3) } },
                        IncludedSpeakers = new List<SpeakerInstance> { new SpeakerInstance { Position = new Vec3(5, 4, 3) } }
                    });
                    ctx.Assert("the Run checklist says one room is calculated", pre.Any(i => i.IsOk && i.Title == "Only one room"),
                        string.Join("; ", pre.Select(i => i.Title)));
                }
            };
        }

        // -----------------------------------------------------------------
        // 5e3. A building whose outer wall lines don't close
        // -----------------------------------------------------------------
        static Scenario OpenOutline()
        {
            WallSpec Wall(double x1, double y1, double x2, double y2) =>
                new WallSpec { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, WallType = "concrete_200" };
            var spec = new ScenarioSpec
            {
                Name = "open_outline",
                Description = "L-shaped 192 m² building whose outer wall lines don't close, as walls detected from an " +
                              "IFC link: two wall layers ending 0.4 m apart side by side, a 3 m glass front that wasn't " +
                              "detected and a 1.5 m wing wall. The boundary must still follow the building: no listener " +
                              "points in the notch outside it, and the bridged gaps add no walls.",
                Walls =
                {
                    Wall(0, 0, 4, 0), Wall(7, 0, 16, 0), Wall(16, 0, 16, 8), Wall(16, 8, 8, 8), Wall(8, 8, 8, 16),
                    Wall(8, 16, 4, 16), Wall(4, 15.6, 0, 15.6), Wall(0, 16, 0, 0), Wall(16, 4, 17.5, 4)
                },
                Speakers =
                {
                    new SpeakerSpec { X = 4, Y = 4, HeightM = 3.0, Profile = ScenarioSpec.Cone(90, 60, -12) },
                    new SpeakerSpec { X = 12, Y = 4, HeightM = 3.0, Profile = ScenarioSpec.Cone(90, 60, -12) },
                    new SpeakerSpec { X = 4, Y = 12, HeightM = 3.0, Profile = ScenarioSpec.Cone(90, 60, -12) }
                }
            };

            return new Scenario
            {
                Spec = spec,
                Checks = (run, ctx) =>
                {
                    ctx.Near("the boundary is the building, not the convex hull (224 m²)",
                        run.Input.Rooms.Sum(r => r.EffectiveAreaM2), 192, 3, " m²");
                    var pts = run.Input.Receivers;
                    int outside = pts.Count(r => r.Position.X > 8 && r.Position.Y > 8);
                    ctx.Assert("no listener points in the notch outside the building", outside == 0 && pts.Count > 0,
                        $"{outside} of {pts.Count} points outside");
                    ctx.Assert("points right behind the undetected glass front",
                        pts.Any(r => r.Position.X > 4 && r.Position.X < 7 && r.Position.Y < 1), "");
                    ctx.Assert("bridged gaps add no walls", run.Input.Walls.Count == run.Spec.Walls.Count,
                        $"{run.Input.Walls.Count} walls, {run.Spec.Walls.Count} drawn");
                }
            };
        }

        // -----------------------------------------------------------------
        // 5e4. A building with a wide opening in its detected outer walls
        // -----------------------------------------------------------------
        static Scenario WideOpening()
        {
            WallSpec Wall(double x1, double y1, double x2, double y2, string type = "concrete_200") =>
                new WallSpec { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, WallType = type };
            SpeakerSpec Speaker(double x, double y) =>
                new SpeakerSpec { X = x, Y = y, HeightM = 3.0, Profile = ScenarioSpec.Cone(90, 60, -12) };
            var spec = new ScenarioSpec
            {
                Name = "wide_opening",
                Description = "U-shaped 600 m² building around a courtyard, with two glass fronts missing from the detected " +
                              "walls: 10 m in the bottom wall, with a 4 m deep lobby behind it, and 8 m in the courtyard's " +
                              "left wall. The boundary must keep the courtyard outside and the lobby inside.",
                Walls =
                {
                    Wall(0, 0, 10, 0), Wall(20, 0, 30, 0), Wall(30, 0, 30, 24), Wall(30, 24, 20, 24), Wall(20, 24, 20, 12),
                    Wall(20, 12, 10, 12), Wall(10, 12, 10, 15), Wall(10, 23, 10, 24), Wall(10, 24, 0, 24), Wall(0, 24, 0, 0),
                    Wall(0, 4, 30, 4, "stud_single")
                },
                Speakers = { Speaker(15, 2), Speaker(5, 8), Speaker(15, 8), Speaker(25, 8), Speaker(5, 18), Speaker(25, 18) }
            };

            return new Scenario
            {
                Spec = spec,
                Checks = (run, ctx) =>
                {
                    ctx.Near("the boundary is the building, not the convex hull (720 m²)",
                        run.Input.Rooms.Sum(r => r.EffectiveAreaM2), 600, 3, " m²");
                    var pts = run.Input.Receivers;
                    int courtyard = pts.Count(r => r.Position.X > 10 && r.Position.X < 20 && r.Position.Y > 12);
                    ctx.Assert("no listener points in the courtyard", courtyard == 0 && pts.Count > 0, $"{courtyard} of {pts.Count} points");
                    ctx.Assert("points in the lobby behind the missing front",
                        pts.Any(r => r.Position.X > 11 && r.Position.X < 19 && r.Position.Y < 1), "");
                    ctx.Assert("points behind the missing courtyard front",
                        pts.Any(r => r.Position.X > 9 && r.Position.X < 10 && r.Position.Y > 16 && r.Position.Y < 22), "");
                    ctx.Assert("bridged openings add no walls", run.Input.Walls.Count == run.Spec.Walls.Count,
                        $"{run.Input.Walls.Count} walls, {run.Spec.Walls.Count} drawn");
                }
            };
        }

        // -----------------------------------------------------------------
        // 5f. Measured directivity: datasheet coverage angles and a polar table CSV
        // -----------------------------------------------------------------
        static Scenario DirectivityData()
        {
            double[] coverage = { 180, 180, 140, 100, 90, 70, 60 };
            var profile = ScenarioSpec.Cone(90, 60, -12);
            profile.CoverageAngleByBandDeg = coverage;
            var spec = new ScenarioSpec
            {
                Name = "directivity_data",
                Description = "Ceiling speaker at 3 m in an open 16×16 m area, Draft, with datasheet coverage " +
                              "angles 180/180/140/100/90/70/60° (125 Hz–8 kHz): each band must be −6 dB at its " +
                              "half-angle and omni where 180°. A polar-table CSV must drive the pattern, and an " +
                              "unreadable file must fall back to the cone model.",
                Boundary = ScenarioSpec.Rectangle(-8, -8, 8, 8),
                Quality = CalculationQuality.Draft,
                Speakers = { new SpeakerSpec { X = 0, Y = 0, HeightM = 3.0, Profile = profile } }
            };

            return new Scenario
            {
                Spec = spec,
                ViewerModes = new[] { VisualizationMode.SPL_1k, VisualizationMode.SPL_8k },
                Checks = (run, ctx) =>
                {
                    var air = Air(run.Spec);
                    var src = run.Input.Sources[0].Position;
                    double bandRef = 90 - 10 * Math.Log10(7);
                    double Excess(ScenarioRun rr, ReceiverResult r, int k)
                    {
                        double d = Dist(r.Position, src);
                        return r.SplDbByBand[k] - (bandRef - 20 * Math.Log10(d) - air[k] * d);
                    }
                    double Angle(ReceiverResult r) { var v = r.Position - src; return Math.Acos(-v.Z / v.Length) * 180 / Math.PI; }

                    var fails = new List<string>();
                    for (int k = 2; k < 7; k++)
                    {
                        var near = run.Output.Results.Where(r => Math.Abs(Angle(r) - coverage[k] / 2) < 1.5).ToList();
                        if (near.Count == 0) continue;
                        double e = near.Average(r => Excess(run, r, k));
                        if (Math.Abs(e + 6.02) > 0.7) fails.Add($"{OctaveBands.Labels[k]} Hz: {CheckContext.F(e)} dB at {coverage[k] / 2}°");
                    }
                    ctx.Assert("each band is −6 dB at half its datasheet coverage angle", fails.Count == 0, string.Join("; ", fails));
                    double lfMax = run.Output.Results.Max(r => Math.Max(Math.Abs(Excess(run, r, 0)), Math.Abs(Excess(run, r, 1))));
                    ctx.Assert("125/250 Hz with 180° coverage radiate omnidirectionally", lfMax < 0.05, $"max deviation {CheckContext.F(lfMax)} dB");

                    string tmp = Path.Combine(Path.GetTempPath(), $"polar_{Guid.NewGuid():N}.csv");
                    try
                    {
                        // Narrow horn: −6 dB at 20° for 1 kHz and up
                        File.WriteAllText(tmp,
                            "angle,125,250,500,1k,2k,4k,8k\n" +
                            "0,0,0,0,0,0,0,0\n" +
                            "20,-1,-2,-4,-6,-6,-6,-6\n" +
                            "40,-3,-6,-10,-14,-16,-18,-20\n" +
                            "90,-8,-12,-18,-22,-24,-26,-28\n" +
                            "180,-10,-15,-22,-26,-28,-30,-30\n");
                        var hornSpec = run.Spec.Clone("_polar");
                        hornSpec.Speakers[0].Profile.DirectivityFilePath = tmp;
                        var horn = ScenarioRun.Execute(hornSpec);
                        var table = PolarTable.Load(tmp);
                        var worst = horn.Output.Results
                            .Select(r => (R: r, Err: Excess(horn, r, 3) - table.AttenuationAt(3, Angle(r))))
                            .OrderByDescending(x => Math.Abs(x.Err)).First();
                        ctx.Assert("polar table: every receiver's 1 kHz level follows the file at its angle (±0.1 dB)",
                            Math.Abs(worst.Err) < 0.1,
                            $"worst {CheckContext.F(worst.Err)} dB at {CheckContext.F(Angle(worst.R))}°");
                        double on = horn.Nearest(0, 0).SplDbByBand[3], off = horn.Nearest(6, 0).SplDbByBand[3];
                        double onCov = run.Nearest(0, 0).SplDbByBand[3], offCov = run.Nearest(6, 0).SplDbByBand[3];
                        ctx.Assert("the horn's 1 kHz coverage is much narrower than the 100° datasheet cone",
                            on - off > (onCov - offCov) + 5, $"on/off-axis drop {CheckContext.F(on - off)} dB vs {CheckContext.F(onCov - offCov)} dB");

                        var badSpec = run.Spec.Clone("_badfile");
                        badSpec.Speakers[0].Profile.DirectivityFilePath = tmp + ".missing";
                        var bad = ScenarioRun.Execute(badSpec);
                        double diff = bad.Output.Results.Zip(run.Output.Results, (a, b) => Math.Abs(a.SplDb - b.SplDb)).Max();
                        ctx.Assert("unreadable directivity file falls back to the coverage / cone model", diff < 1e-9,
                            $"max difference {CheckContext.F(diff)} dB");
                    }
                    finally { File.Delete(tmp); }
                }
            };
        }

        // -----------------------------------------------------------------
        // 5g. A speaker of the library: the data sheet's numbers must come out of the calculation
        // -----------------------------------------------------------------
        static Scenario LibrarySpeaker()
        {
            SpeakerLibraryEntry Product(string model) => SpeakerCatalogue.All.Single(e => e.Model == model);
            SpeakerProfileMapping At(string model, double watts, string key) =>
                SpeakerLibrary.Apply(Product(model), new SpeakerProfileMapping { TypeKey = key, TapPowerW = watts });
            const double height = 4.0, ear = 1.2;
            var spec = new ScenarioSpec
            {
                Name = "library_speaker",
                Description = "Library speaker Bosch LBC3086/41 tapped at 3 W in the ceiling at 4 m of an open 16×16 m area, Draft: straight " +
                              "below it every octave band must have the data sheet's level (1 W in the octave, 1 m) for a seventh of 3 W, " +
                              "and −6 dB at half the sheet's opening angle.",
                Boundary = ScenarioSpec.Rectangle(-8, -8, 8, 8),
                ReceiverHeightM = ear,
                Quality = CalculationQuality.Draft,
                Speakers = { new SpeakerSpec { X = 0.25, Y = 0.25, HeightM = height, Profile = At("LBC3086/41", 3, "Ceiling speaker : 6 W") } }
            };

            return new Scenario
            {
                Spec = spec,
                ViewerModes = new[] { VisualizationMode.SPL, VisualizationMode.SPL_4k },
                Checks = (run, ctx) =>
                {
                    var air = Air(run.Spec);
                    // The sheet's level brought to the receiver: 3 W of pink noise put 3/7 W into each octave
                    double OnAxis(ScenarioRun rr, ReceiverResult r, double sheetDb, double watts, int k)
                    {
                        double d = Dist(r.Position, rr.Input.Sources[0].Position);
                        return sheetDb + 10 * Math.Log10(watts / 7) - 20 * Math.Log10(d) - air[k] * d;
                    }
                    double Angle(ScenarioRun rr, ReceiverResult r) { var v = r.Position - rr.Input.Sources[0].Position; return Math.Acos(-v.Z / v.Length) * 180 / Math.PI; }

                    SpeakerSheet sheet = Product("LBC3086/41").Sheet;
                    ReceiverResult below = run.Output.Results.OrderBy(r => Angle(run, r)).First();
                    ctx.Assert("a receiver straight below the speaker", Angle(run, below) < 3, $"{CheckContext.F(Angle(run, below))}° off the axis");
                    double worst = Enumerable.Range(0, 7).Max(k => Math.Abs(below.SplDbByBand[k] - OnAxis(run, below, sheet.OctaveSplDb[k].Value, 3, k)));
                    ctx.Assert("on the axis every octave has the data sheet's level (±0.15 dB)", worst <= 0.15, $"worst {CheckContext.F(worst)} dB");

                    var fails = new List<string>();
                    for (int k = 4; k < 7; k++)
                    {
                        double half = sheet.HorizontalDeg[k].Value / 2;
                        var near = run.Output.Results.Where(r => Math.Abs(Angle(run, r) - half) < 1.5).ToList();
                        if (near.Count == 0) { fails.Add($"{OctaveBands.Labels[k]} Hz: no receiver at {half}°"); continue; }
                        double e = near.Average(r => r.SplDbByBand[k] - OnAxis(run, r, sheet.OctaveSplDb[k].Value, 3, k));
                        if (Math.Abs(e + 6.02) > 0.8) fails.Add($"{OctaveBands.Labels[k]} Hz: {CheckContext.F(e)} dB at {half}°");
                    }
                    ctx.Assert("2, 4 and 8 kHz are −6 dB at half the sheet's opening angle", fails.Count == 0, string.Join("; ", fails));

                    // A cabinet whose sheet gives no 125 Hz level
                    var cabinetSpec = run.Spec.Clone("_cabinet");
                    SpeakerSheet gap = Product("LBC3018/01").Sheet.Clone();
                    gap.OctaveSplDb[0] = null;
                    cabinetSpec.Speakers[0].Profile = SpeakerLibrary.Apply(Product("LBC3018/01").With(gap), new SpeakerProfileMapping { TypeKey = "Cabinet : 6 W", TapPowerW = 6 });
                    var cabinet = ScenarioRun.Execute(cabinetSpec);
                    ReceiverResult c = cabinet.Output.Results.OrderBy(r => Angle(cabinet, r)).First();
                    double?[] levels = gap.OctaveSplDb;
                    worst = Enumerable.Range(1, 6).Max(k => Math.Abs(c.SplDbByBand[k] - OnAxis(cabinet, c, levels[k].Value, 6, k)));
                    ctx.Assert("a sheet without a 125 Hz level: the other octaves keep theirs (±0.15 dB)", worst <= 0.15, $"worst {CheckContext.F(worst)} dB");
                    ctx.Assert("… and 125 Hz is silent", c.SplDbByBand[0] < c.SplDbByBand[3] - 38, $"125 Hz {CheckContext.F(c.SplDbByBand[0])} dB, 1 kHz {CheckContext.F(c.SplDbByBand[3])} dB");
                    ctx.Assert("a cabinet for ceiling and wall is aimed straight down unless the type hangs on a wall",
                        cabinet.Input.Sources[0].FacingDirection.Z < -0.999, $"facing {cabinet.Input.Sources[0].FacingDirection}");
                }
            };
        }

        // -----------------------------------------------------------------
        // 5h. Column speakers: wide across, narrow up and down
        // -----------------------------------------------------------------
        static Scenario ColumnSpeaker()
        {
            const double ear = 1.2, watts = 15;
            SpeakerSheet sheet = SpeakerCatalogue.All.Single(e => e.Model == "LBC3210/00").Sheet;
            SpeakerProfileMapping Column(double tilt)
            {
                SpeakerProfileMapping m = SpeakerLibrary.Apply(SpeakerCatalogue.All.Single(e => e.Model == "LBC3210/00"),
                    new SpeakerProfileMapping { TypeKey = "Column speaker : 60 W", TapPowerW = watts });
                m.TiltDownDeg = tilt;
                return m;
            }
            // One column at ear height in the open: every listener is level with it, so tilting it by an angle puts those in
            // front that far above its axis
            ScenarioSpec Open(double tilt) => new ScenarioSpec
            {
                Name = "column_speaker_open",
                Boundary = ScenarioSpec.Rectangle(-10, -10, 10, 10),
                ReceiverHeightM = ear,
                Quality = CalculationQuality.Draft,
                Speakers = { new SpeakerSpec { X = 0, Y = 0, HeightM = ear, FacingX = 1, FacingY = 0, Profile = Column(tilt) } }
            };
            var spec = new ScenarioSpec
            {
                Name = "column_speaker",
                Description = "Two library columns Bosch LBC3210/00 tapped at 15 W on the front wall of a reverberant 26×16×6 m hall (RT60 2.5 s), " +
                              "2.4 m high and tilted 3° down, Full. At 4 kHz they are 90° wide and 18° high.",
                Walls = ScenarioSpec.RectangleWalls(0, 0, 26, 16, 50),
                ReceiverHeightM = ear,
                Quality = CalculationQuality.Full,
                Environment = new EnvironmentSettings { RT60ByBand = new[] { 3.0, 2.8, 2.6, 2.5, 2.3, 2.0, 1.4 } },
                RoomSettings = { new RoomSettings { AnchorX = 13, AnchorY = 8, CeilingHeightM = 6.0, Name = "Hall" } },
                Speakers =
                {
                    new SpeakerSpec { X = 0.2, Y = 4.25, HeightM = 2.4, FacingX = 1, FacingY = 0, Profile = Column(3) },
                    new SpeakerSpec { X = 0.2, Y = 11.75, HeightM = 2.4, FacingX = 1, FacingY = 0, Profile = Column(3) }
                }
            };

            return new Scenario
            {
                Spec = spec,
                ViewerModes = new[] { VisualizationMode.STI, VisualizationMode.SPL, VisualizationMode.SPL_4k },
                Checks = (run, ctx) =>
                {
                    ScenarioRun level = ScenarioRun.Execute(Open(0));
                    var air = Air(level.Spec);
                    Vec3 at = level.Input.Sources[0].Position;
                    double Excess(ScenarioRun rr, ReceiverResult r, int k)
                    {
                        double d = Dist(r.Position, at);
                        return r.SplDbByBand[k] - (sheet.OctaveSplDb[k].Value + 10 * Math.Log10(watts / 7) - 20 * Math.Log10(d) - air[k] * d);
                    }
                    double Aside(ReceiverResult r) => Math.Abs(Math.Atan2(r.Position.Y - at.Y, r.Position.X - at.X)) * 180 / Math.PI;
                    var away = level.Output.Results.Where(r => Dist(r.Position, at) > 2).ToList();

                    double worst = away.Where(r => Aside(r) < 1.5).Max(r => Enumerable.Range(0, 7).Max(k => Math.Abs(Excess(level, r, k))));
                    ctx.Assert("in front of the column every octave has the data sheet's level (±0.1 dB)", worst <= 0.1, $"worst {CheckContext.F(worst)} dB");

                    var fails = new List<string>();
                    for (int k = 3; k < 7; k++)
                    {
                        double half = sheet.HorizontalDeg[k].Value / 2;
                        double e = away.Where(r => Math.Abs(Aside(r) - half) < 1.5).Average(r => Excess(level, r, k));
                        if (Math.Abs(e + 6.02) > 0.3) fails.Add($"{OctaveBands.Labels[k]} Hz: {CheckContext.F(e)} dB at {half}°");
                    }
                    ctx.Assert("1–8 kHz are −6 dB at half the sheet's horizontal angle to the side", fails.Count == 0, string.Join("; ", fails));
                    double around = away.Max(r => Math.Abs(Excess(level, r, 1)));
                    ctx.Assert("250 Hz, 360° on the sheet, is as loud behind the column as before it (±0.1 dB)", around <= 0.1, $"worst {CheckContext.F(around)} dB");

                    fails.Clear();
                    for (int k = 1; k < 7; k++)
                    {
                        double half = sheet.VerticalDeg[k].Value / 2;
                        ScenarioRun tilted = ScenarioRun.Execute(Open(half));
                        double e = tilted.Output.Results.Where(r => Dist(r.Position, at) > 2 && Aside(r) < 1.5).Average(r => Excess(tilted, r, k));
                        if (Math.Abs(e + 6.02) > 0.2) fails.Add($"{OctaveBands.Labels[k]} Hz: {CheckContext.F(e)} dB at {half}°");
                    }
                    ctx.Assert("250 Hz–8 kHz are −6 dB at half the sheet's vertical angle above the axis", fails.Count == 0, string.Join("; ", fails));

                    // The same hall with what a column was calculated as before: a cone of the mean of its two angles
                    var coneSpec = run.Spec.Clone("_cone");
                    foreach (SpeakerSpec s in coneSpec.Speakers)
                    {
                        s.Profile.CoverageAngleByBandDeg = s.Profile.MeanCoverageDeg();
                        s.Profile.VerticalAngleByBandDeg = null;
                        s.Profile.OffAxisAttenuationDb = SpeakerProfileMapping.DefaultOffAxisDb;
                    }
                    ScenarioRun cone = ScenarioRun.Execute(coneSpec);

                    // By the front wall between the columns, far out of both beams, only the reverberation is heard. Its level follows from
                    // the power a column radiates, and that from the Q factors in Bosch's sheet V10 (1–8 kHz), which the plugin does not know
                    double[] q = { 6.3, 10.8, 22.6, 32.3 };
                    const double volume = 26 * 16 * 6;
                    double Late(ScenarioRun rr, int k)
                    {
                        double absorption = 0.161 * volume / rr.Spec.Environment.RT60ByBand[k];
                        double expected = sheet.OctaveSplDb[k].Value + 10 * Math.Log10(watts / 7) + 10 * Math.Log10(2 * 16 * Math.PI / (q[k - 3] * absorption));
                        return rr.Output.Results.Where(r => r.Position.X < 1.5 && Math.Abs(r.Position.Y - 8) < 1).Average(r => r.SplDbByBand[k]) - expected;
                    }
                    ctx.Assert("the reverberation has the level that the maker's Q factors give, 1–8 kHz (±2 dB)", Enumerable.Range(3, 4).All(k => Math.Abs(Late(run, k)) <= 2),
                        string.Join(", ", Enumerable.Range(3, 4).Select(k => $"{OctaveBands.Labels[k]} Hz {CheckContext.F(Late(run, k))} dB")));
                    ctx.Assert("a cone of the mean angle would put over 3 dB too much of 4 and 8 kHz into the hall", Late(cone, 5) > 3 && Late(cone, 6) > 3,
                        $"{CheckContext.F(Late(cone, 5))} dB, {CheckContext.F(Late(cone, 6))} dB");
                    double Back(ScenarioRun rr) => rr.Output.Results.Where(r => r.Position.X > 20).Average(r => r.Sti);
                    ctx.Assert("so speech is clearer at the back, where the columns aim", Back(run) > Back(cone) + 0.01, $"STI {Back(run):0.000}, with the cone {Back(cone):0.000}");

                    // A column's coverage takes two lines in the report's table of speaker types
                    ReportChecks.HeadingsKeepTheirContent(run, ctx);
                }
            };
        }

        // -----------------------------------------------------------------
        // 6. Closed reverberant room: reflections, STI trends, C80/D50
        // -----------------------------------------------------------------
        // Room-shape-aware reverberation (shoebox image-source lattice) vs the diffuse model
        // -----------------------------------------------------------------
        static Scenario RoomShape()
        {
            // Flat open-plan room: 30 × 24 m, 3 m ceiling, carpet and acoustic tiles, drywall perimeter.
            // Omni flush in the ceiling near one end; RT60 estimated from the materials.
            var spec = new ScenarioSpec
            {
                Name = "room_shape",
                Description = "Flat 30×24×3 m office (carpet, acoustic tiles, drywall perimeter), omni flush in " +
                              "the ceiling at (4, 12), Full quality, RT60 from the materials. The room-shape " +
                              "(shoebox lattice) reverberation is compared with the diffuse (Barron) model: same " +
                              "floor/ceiling physics without perimeter walls, agreement in a proportionate room, " +
                              "steady fall along a flat room and a corridor, and no change for an L-shaped room.",
                Walls = ScenarioSpec.RectangleWalls(0, 0, 30, 24, 50),
                Quality = CalculationQuality.Full,
                GridSpacingM = 1.0,
                Environment = new EnvironmentSettings
                {
                    FloorSurface = WallAbsorptionPreset.Carpet,
                    CeilingSurface = WallAbsorptionPreset.AcousticTile
                },
                AutoRt60PerRoom = true,
                Speakers = { new SpeakerSpec { X = 4, Y = 12, HeightM = 3.0, Profile = ScenarioSpec.Omni(90) } }
            };

            ScenarioRun Diffuse(ScenarioSpec s)
            {
                var d = s.Clone("_diffuse");
                d.Environment.UseRoomShapeModel = false;
                return ScenarioRun.Execute(d);
            }
            double MeanNear(ScenarioRun r, double x, double y, double radius) => EnergyMean(
                r.Output.Results.Where(p => Math.Abs(p.Position.X - x) <= radius && Math.Abs(p.Position.Y - y) <= radius)
                    .Select(p => p.SplDb));
            // Receivers along a line y = const, x > xMin, in order of distance from the speaker
            int Rises(ScenarioRun r, double y, double xMin, double xMax, double tolDb)
            {
                var row = r.Output.Results.Where(p => Math.Abs(p.Position.Y - y) < 0.26 && p.Position.X > xMin && p.Position.X < xMax)
                    .OrderBy(p => p.Position.X).ToList();
                int n = 0;
                for (int i = 1; i < row.Count; i++)
                    if (row[i].SplDb > row[i - 1].SplDb + tolDb) n++;
                return n;
            }

            return new Scenario
            {
                Spec = spec,
                ViewerModes = new[] { VisualizationMode.SPL, VisualizationMode.STI },
                RevitModes = new[] { VisualizationMode.SPL },
                Checks = (run, ctx) =>
                {
                    var diffuse = Diffuse(run.Spec);
                    string Profile(ScenarioRun a, ScenarioRun b, double y, IEnumerable<double> xs) => string.Join(", ",
                        xs.Select(x => $"x={x}: {CheckContext.F(a.Nearest(x, y).SplDb)}/{CheckContext.F(b.Nearest(x, y).SplDb)}"));
                    ctx.Assert("flat room: level along the axis falls steadily away from the speaker (no rise > 0.3 dB)",
                        Rises(run, 12, 6, 30, 0.3) == 0,
                        "SPL room shape / diffuse: " + Profile(run, diffuse, 12, new[] { 6.0, 10, 14, 18, 22, 26, 29 }));

                    // Without perimeter walls both models are left with the same floor and ceiling
                    var openSpec = run.Spec.Clone("_open");
                    foreach (var w in openSpec.Walls) w.WallType = "open";
                    openSpec.Boundary = ScenarioSpec.Rectangle(0, 0, 30, 24);
                    var open = ScenarioRun.Execute(openSpec);
                    var openDiffuse = Diffuse(openSpec);
                    double openMax = open.Output.Results.Zip(openDiffuse.Output.Results, (a, b) => Math.Abs(a.SplDb - b.SplDb)).Max();
                    ctx.Assert("no perimeter walls: room shape ≈ explicit floor/ceiling reflections (within 1.5 dB)",
                        openMax < 1.5, $"max SPL difference {CheckContext.F(openMax)} dB " +
                        "(the lattice also has the higher-order floor–ceiling bounces)");

                    // Proportionate room: the two models agree
                    var boxSpec = run.Spec.Clone("_box");
                    boxSpec.Walls = ScenarioSpec.RectangleWalls(0, 0, 10, 8, 50);
                    boxSpec.Environment = new EnvironmentSettings();
                    boxSpec.AutoRt60PerRoom = false;
                    boxSpec.GridSpacingM = 0.5;
                    boxSpec.Speakers[0].X = 3; boxSpec.Speakers[0].Y = 4;
                    var box = ScenarioRun.Execute(boxSpec);
                    var boxDiffuse = Diffuse(boxSpec);
                    double splDiff = box.Output.Results.Zip(boxDiffuse.Output.Results, (a, b) => a.SplDb - b.SplDb).Average();
                    double stiDiff = box.Output.Results.Zip(boxDiffuse.Output.Results, (a, b) => a.Sti - b.Sti).Average();
                    ctx.InRange("proportionate 10×8×3 m room: mean SPL agrees with the diffuse model", splDiff, -1.5, 1.5, " dB");
                    // The lattice has discrete late reflections and a diffuse part that builds up;
                    // the diffuse model a smooth tail from the direct sound on — STI may differ a little.
                    ctx.InRange("proportionate 10×8×3 m room: mean STI agrees with the diffuse model", stiDiff, -0.1, 0.1);

                    // Corridor: level keeps falling along it (a Sabine field would be uniform)
                    var corrSpec = boxSpec.Clone("_corridor");
                    corrSpec.Walls = ScenarioSpec.RectangleWalls(0, 0, 40, 2.5, 50);
                    corrSpec.Speakers[0].X = 3; corrSpec.Speakers[0].Y = 1.25;
                    var corr = ScenarioRun.Execute(corrSpec);
                    var corrDiffuse = Diffuse(corrSpec);
                    double corrDrop = MeanNear(corr, 7, 1.25, 1.0) - MeanNear(corr, 37, 1.25, 1.0);
                    ctx.Assert("corridor: level falls steadily along the corridor, ≥ 5 dB from 4 m to 34 m",
                        Rises(corr, 1.25, 5, 40, 0.3) == 0 && corrDrop >= 5,
                        $"drop {CheckContext.F(corrDrop)} dB; SPL room shape / diffuse: " +
                        Profile(corr, corrDiffuse, 1.25, new[] { 5.0, 10, 20, 30, 39 }));

                    // L-shaped room: not a box, so the diffuse model is used unchanged
                    var lSpec = boxSpec.Clone("_lshape");
                    var lPts = new[] { new Vec2(0, 0), new Vec2(16, 0), new Vec2(16, 6), new Vec2(8, 6), new Vec2(8, 14), new Vec2(0, 14) };
                    lSpec.Walls = lPts.Select((p, i) => new WallSpec
                    {
                        X1 = p.X, Y1 = p.Y, X2 = lPts[(i + 1) % lPts.Length].X, Y2 = lPts[(i + 1) % lPts.Length].Y, Stc = 50
                    }).ToList();
                    lSpec.Speakers[0].X = 4; lSpec.Speakers[0].Y = 4;
                    var lRun = ScenarioRun.Execute(lSpec);
                    var lDiffuse = Diffuse(lSpec);
                    double lMax = lRun.Output.Results.Zip(lDiffuse.Output.Results, (a, b) => Math.Abs(a.SplDb - b.SplDb)).Max();
                    ctx.Assert("L-shaped room: identical to the diffuse model (not treated as a box)", lMax < 0.01,
                        $"max SPL difference {CheckContext.F(lMax)} dB");
                }
            };
        }

        static double EnergyMean(IEnumerable<double> db)
        {
            var list = db.ToList();
            return list.Count == 0 ? double.NaN : 10 * Math.Log10(list.Average(v => Math.Pow(10, v / 10)));
        }

        // -----------------------------------------------------------------
        static Scenario ReverberantRoom()
        {
            var spec = new ScenarioSpec
            {
                Name = "reverberant_room",
                Description = "12×8 m room of STC-50 walls, two ceiling cones at 3 m, Full quality " +
                              "(1st/2nd-order wall reflections + floor/ceiling + Sabine reverb). Checks " +
                              "energy conservation vs Draft, STI trends with RT60/noise, and C80/D50.",
                Walls = ScenarioSpec.RectangleWalls(0, 0, 12, 8, 50),
                Quality = CalculationQuality.Full,
                Speakers =
                {
                    new SpeakerSpec { X = 3, Y = 4, HeightM = 3.0, Profile = ScenarioSpec.Cone(90, 60, -12) },
                    new SpeakerSpec { X = 9, Y = 4, HeightM = 3.0, Profile = ScenarioSpec.Cone(90, 60, -12) },
                }
            };

            return new Scenario
            {
                Spec = spec,
                ViewerModes = new[] { VisualizationMode.SPL, VisualizationMode.STI, VisualizationMode.C80 },
                RevitModes = new[] { VisualizationMode.SPL, VisualizationMode.STI },
                Checks = (run, ctx) =>
                {
                    ctx.Near("closed room → enclosure ratio 1", run.Input.Rooms[0].EnclosureRatio, 1, 0.02);
                    ctx.Near("ceiling height taken from speaker elevation", run.Input.Rooms[0].CeilingHeightM, 3.0, 1e-9, " m");

                    var draftSpec = run.Spec.Clone("_draft"); draftSpec.Quality = CalculationQuality.Draft;
                    var draft = ScenarioRun.Execute(draftSpec);
                    int lower = run.Output.Results.Zip(draft.Output.Results, (f, d) => f.SplDb < d.SplDb - 0.01 ? 1 : 0).Sum();
                    ctx.Assert("Full ≥ Draft SPL everywhere (more reflections never remove energy)", lower == 0,
                        $"{lower} receivers quieter in Full");

                    var slowSpec = run.Spec.Clone("_rt60x3");
                    slowSpec.Environment.RT60ByBand = slowSpec.Environment.RT60ByBand.Select(t => t * 3).ToArray();
                    var slow = ScenarioRun.Execute(slowSpec);
                    double sti0 = run.Output.Results.Average(r => r.Sti), sti1 = slow.Output.Results.Average(r => r.Sti);
                    ctx.Assert("tripling RT60 lowers mean STI", sti1 < sti0 - 0.05,
                        $"{CheckContext.F(sti0)} → {CheckContext.F(sti1)}");
                    double spl0 = run.Output.Results.Average(r => r.SplDb), spl1 = slow.Output.Results.Average(r => r.SplDb);
                    ctx.Assert("tripling RT60 raises mean SPL (stronger reverberant field)", spl1 > spl0 + 1,
                        $"{CheckContext.F(spl0)} → {CheckContext.F(spl1)} dB");

                    var noisySpec = run.Spec.Clone("_noise+30");
                    noisySpec.Environment.BackgroundNoiseByBand = noisySpec.Environment.BackgroundNoiseByBand.Select(n => n + 30).ToArray();
                    var noisy = ScenarioRun.Execute(noisySpec);
                    double sti2 = noisy.Output.Results.Average(r => r.Sti);
                    ctx.Assert("+30 dB background noise lowers mean STI", sti2 < sti0 - 0.05,
                        $"{CheckContext.F(sti0)} → {CheckContext.F(sti2)}");

                    // Bounds for the mean STI (IEC 60268-16, reverberation counted once):
                    //  lower: all speech energy as a pure diffuse tail (no direct sound at all);
                    //  upper: the plugin's early energy arriving as one instantaneous burst and its
                    //         late energy as a tail starting at t = 0 (ignores reflection delays).
                    // The lower bound gets 0.03 of slack: the room-shape model's reverberation
                    // builds up over the first reflections instead of starting at t = 0, and that
                    // delay can take the MTF slightly below a tail that starts with the direct sound.
                    var env0 = run.Spec.Environment;
                    double pureDiffuse = IecReference.Sti(IecReference.Fill(80), env0.BackgroundNoiseByBand, env0.RT60ByBand);
                    var (_, bandData) = new SPLCalculator().Calculate(run.Input, System.Threading.CancellationToken.None, null);
                    double[] noiseLin = env0.BackgroundNoiseByBand.Select(n => Math.Pow(10, n / 10)).ToArray();
                    double upper = bandData.Average(b => IecReference.StiFromEnergies(
                        b.EarlyLinearByBand, b.LateLinearByBand, noiseLin, env0.RT60ByBand));
                    ctx.InRange("mean STI between pure-diffuse-field and burst+tail IEC bounds", sti0, pureDiffuse - 0.03, upper);

                    // C80 by definition uses an 80 ms early/late split; D50 uses 50 ms.
                    // If C80 == 10·log10(D50/(1−D50)) everywhere, C80 is really C50.
                    var both = run.Output.Results.Where(r => r.D50 > 0.001 && r.D50 < 0.999).ToList();
                    int identical = both.Count(r => Math.Abs(r.C80Db - 10 * Math.Log10(r.D50 / (1 - r.D50))) < 0.05);
                    ctx.Assert("C80 uses an 80 ms early/late split (not the 50 ms D50 split)",
                        both.Count > 0 && identical < both.Count,
                        $"C80 equals 10·log10(D50/(1−D50)) at {identical}/{both.Count} receivers");
                    int c80BelowC50 = both.Count(r => r.C80Db < 10 * Math.Log10(r.D50 / (1 - r.D50)) - 0.05);
                    ctx.Assert("C80 ≥ C50 at every receiver (a longer early window holds more energy)",
                        c80BelowC50 == 0, $"{c80BelowC50} receivers");

                    // Diffuse field (Barron's revised theory): the reflected energy at distance r is
                    // the Sabine level Lw·16π/(Q·A) decayed by e^(−13.82·r/(c·T)). SPL can't be lower.
                    var env = run.Spec.Environment;
                    double c = 331.3 + 0.606 * env.TemperatureC;
                    double vol = run.Input.Rooms[0].Area * 3.0;
                    double[] qk = Analytic.BandQ(new SimpleConeProvider(90, 60, -12), flush: true);  // speakers flush at 3.0 m
                    double worstDeficit = double.MinValue; ReceiverResult worstR = null; double worstRev = 0;
                    foreach (var r in run.Output.Results)
                    {
                        double rev = 0;
                        foreach (var src in run.Input.Sources)
                        {
                            double dist = Dist(r.Position, src.Position);
                            for (int k = 0; k < 7; k++)
                            {
                                double sabineA = 0.161 * vol / env.RT60ByBand[k];
                                rev += Math.Pow(10, 9) / 7 * 16 * Math.PI / (qk[k] * sabineA)
                                     * Math.Exp(-13.82 * dist / (c * env.RT60ByBand[k]));
                            }
                        }
                        double deficit = Analytic.Db(rev) - r.SplDb;
                        if (deficit > worstDeficit) { worstDeficit = deficit; worstR = r; worstRev = Analytic.Db(rev); }
                    }
                    ctx.Assert("SPL never below the Barron reverberant level", worstDeficit <= 0.05,
                        $"worst receiver {worstR?.Position}: SPL {CheckContext.F(worstR?.SplDb ?? 0)} dB vs reverberant " +
                        $"level {CheckContext.F(worstRev)} dB");
                }
            };
        }

        // -----------------------------------------------------------------
        // 6b. The measured-vs-predicted comparison tool itself
        // -----------------------------------------------------------------
        static Scenario MeasurementComparison()
        {
            var spec = new ScenarioSpec
            {
                Name = "measurement_comparison",
                Description = "Checks the --measured comparison: synthetic measurements taken from the " +
                              "prediction must give zero error; a +2 dB / −0.1 STI offset must be reported " +
                              "as that bias and flagged against the tolerance; CSV input parses.",
                Walls = ScenarioSpec.RectangleWalls(0, 0, 8, 6, 50),
                Quality = CalculationQuality.Draft,
                Speakers = { new SpeakerSpec { X = 4, Y = 3, HeightM = 2.8, Profile = ScenarioSpec.Cone(90, 60, -12) } }
            };

            return new Scenario
            {
                Spec = spec,
                ViewerModes = new VisualizationMode[0],
                RevitModes = new VisualizationMode[0],
                Checks = (run, ctx) =>
                {
                    string tmp = Path.Combine(Path.GetTempPath(), "soundcalcs_harness_" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(tmp);
                    try
                    {
                        var picks = new[] { run.Nearest(1, 1), run.Nearest(4, 3), run.Nearest(7, 5), run.Nearest(2, 4.5) };

                        // Exact: measurements equal the prediction
                        var exact = picks.Select((r, i) => new MeasuredPoint
                        {
                            Name = $"P{i}", X = r.Position.X, Y = r.Position.Y,
                            Spl = r.SplDb, Sti = r.Sti, Bands = r.SplDbByBand.Select(v => (double?)v).ToArray()
                        }).ToList();
                        var c1 = new CheckContext();
                        Measurements.Compare(run, exact, new MeasurementTolerances(), c1, tmp);
                        ctx.Assert("measurements equal to the prediction pass every comparison",
                            c1.Results.Count >= 9 && c1.Results.All(r => r.Passed),
                            string.Join("; ", c1.Results.Where(r => !r.Passed).Select(r => r.Name + ": " + r.Detail)));

                        // Offset: measured 2 dB louder and 0.1 STI better than predicted
                        var offset = exact.Select(m => new MeasuredPoint
                        {
                            Name = m.Name, X = m.X + 0.1, Y = m.Y - 0.1, Spl = m.Spl + 2, Sti = m.Sti + 0.1
                        }).ToList();
                        var c2 = new CheckContext();
                        Measurements.Compare(run, offset, new MeasurementTolerances { SplDb = 3, Sti = 0.05 }, c2, tmp);
                        var spl = c2.Results.First(r => r.Name.StartsWith("SPL:"));
                        var sti = c2.Results.First(r => r.Name.StartsWith("STI:"));
                        ctx.Assert("a +2 dB offset is reported as bias −2 dB and passes a ±3 dB tolerance",
                            spl.Passed && spl.Detail.Contains("bias -2 dB"), spl.Detail);
                        ctx.Assert("a +0.1 STI offset fails a ±0.05 tolerance", !sti.Passed && sti.Detail.Contains("bias -0.1"), sti.Detail);

                        // CSV round trip (semicolon-free, blank cells allowed)
                        string csvPath = Path.Combine(tmp, "m.csv");
                        File.WriteAllText(csvPath, "name,x,y,spl,sti,spl1k\n" +
                            string.Join("\n", exact.Select(m => FormattableString.Invariant(
                                $"{m.Name},{m.X},{m.Y},{m.Spl},,{m.Bands[3]}"))));
                        var loaded = Measurements.Load(csvPath);
                        ctx.Assert("measurement CSV parses (names, coordinates, blank cells, band columns)",
                            loaded.Count == exact.Count && loaded[0].Name == "P0" && loaded.All(l => l.Sti == null) &&
                            Math.Abs(loaded[2].Spl.Value - exact[2].Spl.Value) < 1e-9 &&
                            Math.Abs(loaded[1].Bands[3].Value - exact[1].Bands[3].Value) < 1e-9, "");

                        // Coordinates in the wrong units are flagged
                        var c3 = new CheckContext();
                        Measurements.Compare(run, exact.Select(m => new MeasuredPoint { Name = m.Name, X = m.X * 3.28, Y = m.Y * 3.28, Spl = m.Spl }).ToList(),
                            new MeasurementTolerances(), c3, tmp);
                        ctx.Assert("points off the grid (e.g. feet instead of metres) are flagged",
                            !c3.Results.First(r => r.Name.Contains("receiver grid")).Passed, "");
                    }
                    finally
                    {
                        Directory.Delete(tmp, true);
                    }
                }
            };
        }

        // -----------------------------------------------------------------
        // 7. STI calculator against closed-form and IEC 60268-16 reference values
        // -----------------------------------------------------------------
        static Scenario StiReference()
        {
            return new Scenario
            {
                HasScene = false,
                Spec = new ScenarioSpec
                {
                    Name = "sti_reference",
                    Description = "STICalculator fed synthetic early/late energies with flat spectra: " +
                                  "exact TI end points, and comparison with an independent IEC 60268-16:2020 " +
                                  "(indirect method, male) implementation for pure noise and pure reverberation."
                },
                Checks = (run, ctx) =>
                {
                    // 70 dB speech level: above the reception threshold, little masking.
                    const double level = 70;
                    double Plugin(double snr, double t60)
                    {
                        // Noise-only cases: speech arrives at once (early). Reverb cases: all speech
                        // energy is a diffuse tail (late) with the given decay time.
                        var bd = new ReceiverBandData();
                        for (int k = 0; k < 7; k++)
                        {
                            double e = Math.Pow(10, level / 10);
                            if (t60 > 0) bd.LateLinearByBand[k] = e; else bd.EarlyLinearByBand[k] = e;
                        }
                        var res = new List<ReceiverResult> { new ReceiverResult() };
                        STICalculator.Calculate(res, new List<ReceiverBandData> { bd },
                            IecReference.Fill(double.IsPositiveInfinity(snr) ? -200 : level - snr),
                            IecReference.Fill(t60));
                        return res[0].Sti;
                    }
                    double Reference(double snr, double t60) => IecReference.Sti(
                        IecReference.Fill(level), IecReference.Fill(double.IsPositiveInfinity(snr) ? -200 : level - snr),
                        IecReference.Fill(t60));

                    ctx.Near("SNR +15 dB, no reverb → STI ≈ 1.0", Plugin(15, 0), 1.0, 0.02);
                    ctx.Near("SNR 0 dB, no reverb → STI 0.5", Plugin(0, 0), 0.5, 0.01);
                    ctx.Near("SNR −15 dB, no reverb → STI 0.0", Plugin(-15, 0), 0.0, 0.01);

                    foreach (double snr in new[] { -6.0, 0, 6, 12 })
                        ctx.Near($"noise only, SNR {snr:+0;-0} dB vs IEC reference",
                            Plugin(snr, 0), Reference(snr, 0), 0.01);

                    foreach (double t in new[] { 0.5, 1.0, 2.0, 4.0 })
                        ctx.Near($"reverb only, T60 {t:0.0} s vs IEC reference",
                            Plugin(double.PositiveInfinity, t), Reference(double.PositiveInfinity, t), 0.01);

                    ctx.Near("T60 1.0 s + SNR 6 dB vs IEC reference", Plugin(6, 1.0), Reference(6, 1.0), 0.01);

                    // Quiet speech falls below the hearing threshold and must lose intelligibility
                    var quiet = new ReceiverBandData();
                    for (int k = 0; k < 7; k++) quiet.EarlyLinearByBand[k] = Math.Pow(10, 20.0 / 10);
                    var qr = new List<ReceiverResult> { new ReceiverResult() };
                    STICalculator.Calculate(qr, new List<ReceiverBandData> { quiet }, IecReference.Fill(-200), IecReference.Fill(0));
                    ctx.InRange("20 dB speech in silence is limited by the reception threshold", qr[0].Sti, 0.3, 0.9);
                }
            };
        }
    }
}
