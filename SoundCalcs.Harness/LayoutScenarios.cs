using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SoundCalcs.Compute;
using SoundCalcs.Domain;
using SoundCalcs.Report;
using SoundCalcs.UI.ViewModels;

namespace SoundCalcs.Harness
{
    /// <summary>"Suggest a speaker layout" on a small floor, checked against the calculation itself.</summary>
    public static class LayoutScenarios
    {
        public static Scenario SuggestedLayout()
        {
            const string wall = "stud_insul_2gwb";
            var walls = ScenarioSpec.RectangleWalls(0, 0, 22, 12, 50, wall);
            void Add(double x1, double y1, double x2, double y2) => walls.Add(new WallSpec { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, WallType = wall });
            Add(14, 0, 14, 12);    // hall | offices
            Add(14, 5, 22, 5);     // meeting room | office
            Add(10, 8, 14, 8);     // the store cut out of the hall's corner
            Add(10, 8, 10, 12);

            var spec = new ScenarioSpec
            {
                Name = "suggested_layout",
                Description = "A floor with an L-shaped hall (152 m²), a meeting room (40 m²), an office (56 m²) and a store. One speaker " +
                              "each in the hall and the office. A layout of 86 dB ceiling speakers is suggested for the hall and the meeting " +
                              "room: it must meet the criteria with the fewest speakers and leave the office alone.",
                Walls = walls,
                Quality = CalculationQuality.Full,
                AutoRt60PerRoom = true,
                Environment = new EnvironmentSettings { CeilingSurface = WallAbsorptionPreset.AcousticTile },
                Speakers =
                {
                    new SpeakerSpec { X = 3, Y = 3, HeightM = 3.2, Profile = ScenarioSpec.Omni(80) },
                    new SpeakerSpec { X = 18, Y = 8.5, HeightM = 2.8, Profile = ScenarioSpec.Omni(80) }
                }
            };
            Vec2 hall = new Vec2(5, 5), meeting = new Vec2(18, 2.5);
            AnalysisArea before = spec.ToArea();
            LayoutRequest Request(double level, Action<LayoutRequest> change = null)
            {
                var r = new LayoutRequest
                {
                    Area = before, Name = "Suggested", RoomPoints = { hall, meeting },
                    Speaker = new SpeakerTypeGroup
                    {
                        TypeKey = "Harness speaker : Ceiling", FamilyName = "Harness speaker", TypeName = "Ceiling",
                        Mapping = new SpeakerProfileMapping
                        {
                            TypeKey = "Harness speaker : Ceiling", ProfileSource = ProfileSourceType.SimpleConical, OnAxisSplDb = level, ConeHalfAngleDeg = 60
                        }
                    },
                    Criteria = new ReportCriteria { SplMinDbA = 78 }
                };
                change?.Invoke(r);
                return r;
            }
            LayoutSuggestion Suggest(LayoutRequest r) => LayoutSuggester.Suggest(r, CancellationToken.None, null);
            LayoutRequest asked = Request(86);

            return new Scenario
            {
                Spec = spec,
                ViewerModes = new[] { VisualizationMode.SPL, VisualizationMode.SPL_A, VisualizationMode.STI },
                Execute = () =>
                {
                    LayoutSuggestion s = Suggest(asked);
                    return new ScenarioRun { Spec = spec, Input = s.Input, Output = s.Output, Area = s.Area };
                },
                Checks = (run, ctx) =>
                {
                    var text = new ReportText(ReportLanguage.English);
                    int HallOf(AcousticJobInput job) => job.Rooms.FindIndex(r => r.ContainsPoint(hall));
                    int MeetingOf(AcousticJobInput job) => job.Rooms.FindIndex(r => r.ContainsPoint(meeting));
                    RoomAssessment Judge(AcousticJobInput job, AcousticJobOutput output, int room, ReportCriteria c) =>
                        CriteriaEvaluator.AssessRooms(job, output, c, text).Single(r => r.Room.RoomIndex == room);
                    string Values(RoomAssessment a) => string.Join(", ", a.Results.Select(r => r.ShortName + " " + r.Value));

                    int h = HallOf(run.Input), m = MeetingOf(run.Input);
                    foreach (int i in new[] { h, m })
                    {
                        RoomAssessment a = Judge(run.Input, run.Output, i, asked.Criteria);
                        ctx.Assert($"{(i == h ? "hall" : "meeting room")}: the suggested layout meets every criterion", a.Outcome == RoomOutcome.Pass,
                            $"{a.Room.SpeakerCount} speakers, {Values(a)}");
                    }

                    // The area it made is an ordinary one: calculated by the plugin's own path it gives these results
                    AcousticJobInput again = JobInputBuilder.BuildForArea(run.Area, CalculationQuality.Full);
                    AcousticJobOutput output = JobRunner.Compute(again, CancellationToken.None, null);
                    ctx.Assert("running the new area again gives the results shown", output.Results.Count == run.Output.Results.Count &&
                        output.Results.Zip(run.Output.Results, (x, y) => x.SplDb == y.SplDb && x.Sti == y.Sti).All(b => b), "");

                    // Fewest: no layout of the hall with fewer speakers passes, each calculated in full
                    int count = run.Input.Sources.Count(s => run.Input.Rooms[h].ContainsSpeakerPosition(s.Position));
                    var others = run.Input.Sources.Where(s => !run.Input.Rooms[h].ContainsSpeakerPosition(s.Position)).ToList();
                    SpeakerProfileMapping profile = asked.Speaker.Mapping;
                    var passing = new List<int>();
                    var fewer = SpeakerLayouts.ForRoom(run.Input.Rooms[h], run.Area.WallGroups.SelectMany(g => g.Segments), false, 3.2).Where(l => l.Count < count).ToList();
                    foreach (SpeakerLayout l in fewer)
                    {
                        AcousticJobInput job = JobInputBuilder.BuildForArea(run.Area, CalculationQuality.Full);
                        job.Sources = others.Concat(l.Positions.Select(p => new ComputeSource { Position = p, FacingDirection = new Vec3(0, 0, -1), Profile = profile })).ToList();
                        if (Judge(job, JobRunner.Compute(job, CancellationToken.None, null), h, asked.Criteria).Outcome == RoomOutcome.Pass) passing.Add(l.Count);
                    }
                    ctx.Assert($"none of the hall's {fewer.Count} layouts with fewer than {count} speakers passes", fewer.Count > 0 && passing.Count == 0,
                        "passing with " + string.Join(", ", passing));

                    // Where the speakers are
                    var suggested = run.Area.SpeakerGroups.SelectMany(g => g.Instances).Where(i => i.IsSuggested).ToList();
                    double closest = suggested.Min(i => Math.Min(
                        Edge(run.Input.Rooms[h], i.Position), Edge(run.Input.Rooms[m], i.Position)));
                    ctx.Assert("every suggested speaker is inside its room, at least 0.5 m from the walls",
                        suggested.All(i => new[] { h, m }.Any(r => run.Input.Rooms[r].ContainsSpeakerPosition(i.Position))) && closest >= 0.499,
                        $"closest {CheckContext.F(closest)} m");
                    ctx.Assert("hall speakers are at its ceiling (3.2 m, known from the speaker they replace), the meeting room's at 3 m",
                        suggested.All(i => Math.Abs(i.Position.Z - (run.Input.Rooms[h].ContainsSpeakerPosition(i.Position) ? 3.2 : 3.0)) < 1e-9)
                        && Math.Abs(run.Input.Rooms[h].CeilingHeightM - 3.2) < 1e-9, $"{run.Input.Rooms[h].CeilingHeightM} m");
                    ctx.Assert("the office keeps its speaker, the hall's old one is gone",
                        run.Input.Sources.Count(s => s.ElementId > 0) == 1 && run.Input.Sources.Any(s => s.ElementId == 1001), "");
                    ctx.Assert("the area it was asked for is unchanged", AreaFingerprint.Compute(before) == AreaFingerprint.Compute(spec.ToArea()), "");

                    // A speaker too weak for the level: the advice, followed, must meet the criteria
                    LayoutRequest weak = Request(70, r => { r.RoomPoints = new List<Vec2> { meeting }; r.Criteria.SplMinDbA = 85; });
                    LayoutSuggestion tooQuiet = Suggest(weak);
                    SuggestedRoom advice = tooQuiet.Area.SuggestedRooms.Single();
                    var said = System.Text.RegularExpressions.Regex.Match(advice.Note, @"^Needs (\d+) dB more: ([\d.]+) dB at 1 m");
                    ctx.Assert("a speaker too weak: says how much louder it has to be", !advice.Met && said.Success, advice.Note);
                    if (said.Success)
                    {
                        double needed = double.Parse(said.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                        RoomOutcome With(double level)
                        {
                            AnalysisArea louder = tooQuiet.Area.DeepCopy();
                            louder.SpeakerGroups.Single(g => g.TypeKey == weak.Speaker.TypeKey).Mapping.OnAxisSplDb = level;
                            AcousticJobInput job = JobInputBuilder.BuildForArea(louder, CalculationQuality.Full);
                            return Judge(job, JobRunner.Compute(job, CancellationToken.None, null), MeetingOf(job), weak.Criteria).Outcome;
                        }
                        ctx.Assert("… and at that level the same layout passes, 1 dB lower it does not",
                            With(needed) == RoomOutcome.Pass && With(needed - 1) == RoomOutcome.Fail, $"{needed} dB at 1 m");
                    }

                    // Reverberation: more or louder speakers cannot help, and it says so
                    LayoutSuggestion echo = Suggest(Request(86, r =>
                    {
                        r.Area = before.DeepCopy();
                        r.Area.Settings.AutoRt60PerRoom = false;
                        r.Area.Settings.RT60ByBand = Enumerable.Repeat(4.0, OctaveBands.Count).ToArray();
                        r.RoomPoints = new List<Vec2> { meeting };
                    }));
                    ctx.Assert("4 s of reverberation: says the room needs absorption, not speakers",
                        !echo.Area.SuggestedRooms.Single().Met && echo.Area.SuggestedRooms.Single().Note.StartsWith("Reverberation keeps the STI"),
                        echo.Area.SuggestedRooms.Single().Note);

                    // The step-by-step job of the other scenarios and the plugin's own must be the same
                    var differ = new List<string>();
                    foreach (Scenario other in BuiltInScenarios.All().Where(s => s.HasScene && !s.Spec.AnechoicWalls && s.Spec.Walls.All(w => w.WallType != null)))
                    {
                        AcousticJobInput a = other.Spec.BuildInput(), b = JobInputBuilder.BuildForArea(other.Spec.ToArea(), other.Spec.Quality);
                        if (Job(a) != Job(b)) differ.Add(other.Spec.Name);
                    }
                    ctx.Assert("an area's job is the one the other scenarios check", differ.Count == 0, string.Join(", ", differ));
                }
            };
        }

        /// <summary>What a job calculates, for comparing; speakers and walls in any order.</summary>
        static string Job(AcousticJobInput job)
        {
            string J(object o) => Newtonsoft.Json.JsonConvert.SerializeObject(o);
            return string.Join("\n", job.Sources.Select(s => J(new { s.Position, s.FacingDirection, s.ElementId, s.TypeName, s.Profile.OnAxisSplDb })).OrderBy(x => x, StringComparer.Ordinal))
                + J(job.Receivers) + J(job.Rooms) + string.Join("\n", job.Walls.Select(w => J(w)).OrderBy(x => x, StringComparer.Ordinal))
                + J(new { job.Environment.RT60ByBand, job.Environment.BackgroundNoiseByBand, job.Environment.RelativeHumidityPct, job.Environment.FloorSurface, job.Environment.CeilingSurface });
        }

        static double Edge(RoomPolygon room, Vec3 at) => room.Rings().SelectMany(ring => ring.Select((a, i) =>
        {
            Vec2 b = ring[(i + 1) % ring.Count], ab = b - a, p = new Vec2(at.X, at.Y);
            double t = Math.Max(0, Math.Min(1, Vec2.Dot(p - a, ab) / ab.LengthSquared));
            return Vec2.Distance(p, a + ab * t);
        })).Min();
    }
}
