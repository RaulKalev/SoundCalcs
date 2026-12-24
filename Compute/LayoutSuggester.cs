using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using SoundCalcs.Domain;
using SoundCalcs.Report;
using SoundCalcs.UI.ViewModels;
using SoundCalcs.Visualization;

namespace SoundCalcs.Compute
{
    /// <summary>What a speaker layout is asked for.</summary>
    public class LayoutRequest
    {
        /// <summary>The area to lay out; it is not changed.</summary>
        public AnalysisArea Area { get; set; }

        /// <summary>A point in each room that gets a new layout. The other rooms keep their speakers.</summary>
        public List<Vec2> RoomPoints { get; set; } = new List<Vec2>();

        /// <summary>The speaker type to place, with its acoustic data; its instances are not used.</summary>
        public SpeakerTypeGroup Speaker { get; set; }

        /// <summary>The targets: every criterion that is switched on has to be met.</summary>
        public ReportCriteria Criteria { get; set; } = new ReportCriteria();

        /// <summary>
        /// Height of the speakers above the floor. Null = at the ceiling; on walls <see cref="LayoutSuggester.WallMountHeightM"/>.
        /// </summary>
        public double? MountingHeightM { get; set; }

        /// <summary>Name of the area made for the layout.</summary>
        public string Name { get; set; } = "";
    }

    /// <summary>A new area with the suggested speakers, and its calculation.</summary>
    public class LayoutSuggestion
    {
        public AnalysisArea Area { get; set; }
        public AcousticJobInput Input { get; set; }
        public AcousticJobOutput Output { get; set; }
    }

    /// <summary>
    /// Finds how many speakers each room needs and where, so that the room meets the criteria: tries the room's possible
    /// layouts (<see cref="SpeakerLayouts"/>) from the fewest speakers up, each with the real calculation, and takes the
    /// first that passes. Then the whole area is calculated with all of them, and rooms that fail because of their
    /// neighbours' sound are searched again.
    /// </summary>
    public static class LayoutSuggester
    {
        /// <summary>A wall speaker's height above the floor, unless a height is given or the ceiling is lower.</summary>
        public const double WallMountHeightM = 2.5;

        /// <summary>Most speakers suggested for one room.</summary>
        public const int MaxSpeakers = 200;

        /// <summary>Louder than this is not advised: beyond it the product is the wrong one.</summary>
        const double MaxGainDb = 20;

        /// <summary>
        /// Share of the listener points that has to meet the targets for a layout to be offered when none reaches the
        /// share the criteria ask for: in a large room of many corners a few points always stay behind.
        /// </summary>
        const double MostPoints = 0.95;

        /// <summary>A layout is tried on this many of a room's listener points first; the ones that pass, on all.</summary>
        const int TrialPoints = 250;

        const double ShareOfSearch = 0.7;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly ReportText Text = new ReportText(ReportLanguage.English);

        public static LayoutSuggestion Suggest(LayoutRequest request, CancellationToken token, IProgress<double> progress)
        {
            AnalysisArea area = request.Area.CloneAsNew(request.Name);
            area.SuggestedRooms = new List<SuggestedRoom>();
            AcousticJobInput before = JobInputBuilder.BuildForArea(area, CalculationQuality.Full);
            List<int> chosen = Enumerable.Range(0, before.Rooms.Count)
                .Where(i => request.RoomPoints.Any(p => JobRoomAt(before.Rooms, p) == i)).ToList();
            if (chosen.Count == 0) throw new InvalidOperationException("None of the chosen rooms is inside the boundary.");

            // A run limited to one room has no listener points in the others
            if (area.SelectedRoom != null && request.RoomPoints.Any(p => !area.SelectedRoom.Polygon.ContainsPoint(p))) area.SelectedRoom = null;

            SpeakerTypeGroup group = GroupFor(area, request.Speaker);
            ClearRooms(area, chosen.Select(i => before.Rooms[i]).ToList());
            AcousticJobInput empty = JobInputBuilder.BuildForArea(area, CalculationQuality.Full);

            // Lines drawn as openings are not in a speaker's way
            List<WallSegment2D> walls = area.WallGroups.Where(g => !JobInputBuilder.IsOpening(g.WallType)).SelectMany(g => g.Segments).ToList();
            var found = new Dictionary<int, Found>();
            for (int n = 0; n < chosen.Count; n++)
            {
                int i = chosen[n];
                RoomPolygon room = empty.Rooms[i];
                bool onWalls = group.Mapping.ProfileSource == ProfileSourceType.WallMounted;
                List<SpeakerLayout> layouts = SpeakerLayouts.ForRoom(room, walls, onWalls,
                    HeightFor(room, onWalls, request.MountingHeightM), MaxSpeakers);
                double start = ShareOfSearch * n / chosen.Count;
                found[i] = new Search(empty, i, group.Mapping, layouts, new List<ComputeSource>(), request.Criteria, token,
                    f => progress?.Report(start + f * ShareOfSearch / chosen.Count)).Run();
            }

            // All rooms together: sound through doors and thin walls can spoil a room that passes on its own
            for (int round = 0; ; round++)
            {
                token.ThrowIfCancellationRequested();
                Place(area, group, empty.Rooms, found);
                AcousticJobInput input = JobInputBuilder.BuildForArea(area, CalculationQuality.Full);
                double from = ShareOfSearch + (1 - ShareOfSearch) * (1 - Math.Pow(0.5, round));
                AcousticJobOutput output = JobRunner.Compute(input, token, progress == null ? null
                    : new Relay(f => progress.Report(from + f * (1 - from) / 2)));

                List<RoomAssessment> rooms = CriteriaEvaluator.AssessRooms(input, output, request.Criteria, Text);
                bool Passes(int i) => rooms.Any(r => r.Room.RoomIndex == i && r.Outcome == RoomOutcome.Pass);
                bool changed = false;
                if (round < 2)
                    foreach (int i in chosen.Where(i => found[i].Met && !Passes(i)))
                    {
                        RoomPolygon room = input.Rooms[i];
                        var others = input.Sources.Where(s => !room.ContainsSpeakerPosition(s.Position)).ToList();
                        Found again = new Search(empty, i, group.Mapping, found[i].Layouts.Where(l => l.Count > found[i].Layout.Count).ToList(),
                            others, request.Criteria, token, null).Run();
                        if (!again.Met) continue;
                        again.Layouts = found[i].Layouts;
                        found[i] = again;
                        changed = true;
                    }
                if (changed) continue;

                area.SuggestedRooms = chosen.Select(i => Describe(input.Rooms[i], found[i], Passes(i))).ToList();
                progress?.Report(1);
                return new LayoutSuggestion { Area = area, Input = input, Output = output };
            }
        }

        // ---- The area ----

        /// <summary>The first room around the point: rooms come before the open area that surrounds them.</summary>
        static int JobRoomAt(List<RoomPolygon> rooms, Vec2 p) => rooms.FindIndex(r => r.ContainsPoint(p));

        static SpeakerTypeGroup GroupFor(AnalysisArea area, SpeakerTypeGroup speaker)
        {
            SpeakerTypeGroup g = area.SpeakerGroups.FirstOrDefault(x => x.TypeKey == speaker.TypeKey);
            if (g != null) return g;
            g = speaker.Clone();
            g.Instances = new List<SpeakerInstance>();
            area.SpeakerGroups.Add(g);
            return g;
        }

        /// <summary>
        /// Takes the speakers out of the rooms. A ceiling height that was known from them is written down, or it would
        /// go with them.
        /// </summary>
        static void ClearRooms(AnalysisArea area, List<RoomPolygon> rooms)
        {
            foreach (RoomPolygon room in rooms)
            {
                if (room.CeilingSource == CeilingHeightSource.Speakers)
                {
                    RoomSettings own = RoomSettings.For(room, area.RoomSettings);
                    if (own == null)
                    {
                        Vec2 p = room.InteriorPoints(1).FirstOrDefault();
                        area.RoomSettings.Add(own = new RoomSettings { AnchorX = p.X, AnchorY = p.Y });
                    }
                    own.CeilingHeightM = Math.Round(room.CeilingHeightM, 2);
                }
                foreach (SpeakerTypeGroup g in area.SpeakerGroups)
                    g.Instances.RemoveAll(i => JobInputBuilder.IsIncluded(i, area.SpeakerLineFilter)
                        && room.ContainsSpeakerPosition(i.Position) && JobInputBuilder.IsOnFloorOf(i, room));
            }
        }

        static double HeightFor(RoomPolygon room, bool onWalls, double? wanted)
        {
            double ceiling = room.CeilingHeightM > 0.5 ? room.CeilingHeightM : SPLCalculator.DefaultCeilingHeightM;
            if (wanted > 0) return Math.Min(wanted.Value, ceiling);
            return onWalls ? Math.Min(WallMountHeightM, ceiling - 0.3) : ceiling;
        }

        /// <summary>Puts the found speakers in the area, in place of an earlier round's.</summary>
        static void Place(AnalysisArea area, SpeakerTypeGroup group, List<RoomPolygon> rooms, Dictionary<int, Found> found)
        {
            foreach (SpeakerTypeGroup g in area.SpeakerGroups)
                g.Instances.RemoveAll(i => i.IsSuggested && found.Keys.Any(r => rooms[r].ContainsSpeakerPosition(i.Position)));

            var all = area.SpeakerGroups.SelectMany(g => g.Instances).ToList();
            int id = Math.Min(-1001, all.Select(i => i.ElementId - 1).DefaultIfEmpty(0).Min());
            foreach (KeyValuePair<int, Found> f in found.OrderBy(f => f.Key))
            {
                if (f.Value.Layout == null) continue;
                double floor = rooms[f.Key].FloorElevationM;
                string level = all.FirstOrDefault(i => !string.IsNullOrEmpty(i.LevelName) && Math.Abs(i.LevelElevationM - floor) < 0.01)?.LevelName ?? "";
                for (int k = 0; k < f.Value.Layout.Count; k++)
                {
                    Vec3 at = f.Value.Layout.Positions[k];
                    group.Instances.Add(new SpeakerInstance
                    {
                        ElementId = id--,
                        TypeKey = group.TypeKey,
                        Position = at,
                        FacingDirection = f.Value.Layout.Facings[k],
                        LevelName = level,
                        LevelElevationM = floor,
                        ElevationFromLevelM = at.Z - floor,
                        AbLine = area.SpeakerLineFilter == SpeakerLineFilterType.ALine ? "A"
                            : area.SpeakerLineFilter == SpeakerLineFilterType.BLine ? "B" : ""
                    });
                }
            }
            // A type whose only speakers were in these rooms would stay as an empty line in the list
            area.SpeakerGroups.RemoveAll(g => g != group && g.Instances.Count == 0);
        }

        static SuggestedRoom Describe(RoomPolygon room, Found found, bool passes)
        {
            Vec2 p = room.InteriorPoints(1).FirstOrDefault();
            return new SuggestedRoom
            {
                AnchorX = p.X, AnchorY = p.Y,
                SpeakerCount = found.Layout?.Count ?? 0,
                Layout = found.Layout?.Describe() ?? "",
                Met = passes,
                Note = found.Met && !passes ? "Meets the targets on its own, not with the sound from the rooms around it." : found.Note
            };
        }

        // ---- One room ----

        /// <summary>The outcome of a room's search.</summary>
        class Found
        {
            public SpeakerLayout Layout;
            public bool Met;
            public string Note = "";
            public List<SpeakerLayout> Layouts;
        }

        class Relay : IProgress<double>
        {
            readonly Action<double> _to;
            public Relay(Action<double> to) { _to = to; }
            public void Report(double value) => _to(value);
        }

        class Search
        {
            readonly AcousticJobInput _job;
            readonly int _room;
            readonly SpeakerProfileMapping _speaker;
            readonly List<SpeakerLayout> _layouts;
            readonly List<ComputeSource> _others;
            readonly ReportCriteria _criteria;
            readonly CancellationToken _token;
            readonly Action<double> _progress;
            readonly List<ReceiverPoint> _all;

            /// <summary>Points spread evenly over the room, and the ones known to stay behind.</summary>
            readonly List<ReceiverPoint> _sample;
            readonly List<ReceiverPoint> _behind = new List<ReceiverPoint>();

            /// <param name="others">Speakers of the other rooms, to count their sound in; empty = this room alone.</param>
            public Search(AcousticJobInput job, int room, SpeakerProfileMapping speaker, List<SpeakerLayout> layouts,
                List<ComputeSource> others, ReportCriteria criteria, CancellationToken token, Action<double> progress)
            {
                _job = job; _room = room; _speaker = speaker; _layouts = layouts; _others = others; _criteria = criteria;
                _token = token; _progress = progress;
                _all = job.Receivers.Where(r => r.RoomIndex == room).ToList();
                // A fixed shuffle: every n-th point of the grid could line up with the speakers' rows
                var random = new Random(1);
                _sample = _all.Count <= TrialPoints ? _all
                    : _all.Select(r => (r, Key: random.Next())).OrderBy(x => x.Key).Take(TrialPoints).Select(x => x.r).ToList();
            }

            public Found Run()
            {
                if (_all.Count == 0) return Nothing("No listener points: the room is smaller than the grid spacing.");
                if (_layouts.Count == 0) return Nothing("No place found for a speaker of this type.");

                Trial pass = null;
                (Trial Trial, double GainDb)? louder = null;   // the fewest speakers that would do if they played louder
                Trial most = null;       // the fewest speakers with which most points meet the targets
                var tried = new List<Trial>();
                double enough = 0;       // fewer speakers than this cannot reach the level
                int hopeless = 0;        // layouts in a row that reverberation keeps from the STI target
                double bestSti = 0;

                Trial Try(int i)
                {
                    Trial t = Calculate(_layouts[i], _sample.Concat(_behind).ToList());
                    tried.Add(t);
                    if (t.At(0).Passed)
                    {
                        Trial full = _sample == _all ? t : Calculate(_layouts[i], _all);
                        if (full.At(0).Passed) return full;
                        // The points left out were worse: from now on the worst of them are tried too
                        AddBehind(full.WorstPoints(40));
                        tried[tried.Count - 1] = full;
                    }
                    return null;
                }

                if (_sample != _all)
                {
                    // The points that stay behind are much the same in every layout (niches, corners): a quick look at
                    // one of them finds these, so that few layouts pass the trial only to fail on all points
                    SpeakerLayout usual = _layouts.OrderBy(l => Math.Abs(l.Count - _job.Rooms[_room].EffectiveAreaM2 / 25)).First();
                    AddBehind(Calculate(usual, _all, CalculationQuality.Draft).WorstPoints(120));
                }

                List<int> steps = Steps();
                int before = -1;
                for (int s = 0; s < steps.Count && pass == null; s++)
                {
                    int i = steps[s];
                    if (_layouts[i].Count < enough && s < steps.Count - 1) continue;
                    _progress?.Invoke(0.9 * s / steps.Count);
                    pass = Try(i);
                    if (pass != null) break;
                    before = i;

                    Trial t = tried[tried.Count - 1];
                    Judgement now = t.At(0);
                    if (most == null && t.At(0, MostPoints).Passed) most = t;
                    if (most != null && _layouts[i].Count >= 2 * most.Layout.Count) break;   // the last points are not worth more
                    if (now.SpreadOverDb > 0) continue;
                    if (louder == null && GainNeeded(t) is double gain) louder = (t, gain);
                    // The level grows by at most the added power, give or take how evenly it is spread
                    if (now.ToSpareDb < 0) enough = Math.Max(enough, 0.5 * _layouts[i].Count * Math.Pow(10, -now.ToSpareDb / 10));
                    double sti = t.StiWithoutNoise();
                    hopeless = now.StiShort > 0 && louder == null && sti <= bestSti + 0.01 ? hopeless + 1 : 0;
                    bestSti = Math.Max(bestSti, sti);
                    if (hopeless >= 3 || enough > MaxSpeakers) break;
                }

                // Between the last step that failed and the one that passed there may be a layout with fewer speakers
                if (pass != null)
                    for (int i = before + 1; i < _layouts.IndexOf(pass.Layout); i++)
                    {
                        if (_layouts[i].Count < enough) continue;
                        Trial better = Try(i);
                        if (better != null) { pass = better; break; }
                    }

                if (pass != null) return new Found { Layout = pass.Layout, Layouts = _layouts, Met = true, Note = PassNote(pass, louder, most) };
                if (louder != null)
                {
                    Trial full = Calculate(louder.Value.Trial.Layout, _all);
                    double gain = GainNeeded(full) ?? louder.Value.GainDb;
                    return new Found { Layout = full.Layout, Layouts = _layouts, Note = $"Needs {Louder(gain)}." };
                }
                if (most != null)
                {
                    Trial full = FewestForMost(most, steps);
                    double share = new[] { 0.99, 0.98, 0.97, 0.96 }.Where(c => full.At(0, c).Passed).DefaultIfEmpty(MostPoints).First();
                    return new Found
                    {
                        Layout = full.Layout, Layouts = _layouts,
                        Note = full.At(0, share).Passed
                            ? $"{Percent(share)} of the listener points meet the targets; the last ones are in corners and niches, where more speakers do not help."
                            : "Most of the listener points meet the targets, but not the ones in corners and niches."
                    };
                }
                return NothingPasses(tried);
            }

            /// <summary>The steps pass layouts over: one of those before <paramref name="most"/> may do as well for most points.</summary>
            Trial FewestForMost(Trial most, List<int> steps)
            {
                int last = _layouts.IndexOf(most.Layout);
                for (int i = steps.Where(s => s < last).DefaultIfEmpty(-1).Max() + 1; i < last; i++)
                {
                    if (!Calculate(_layouts[i], _sample).At(0, MostPoints).Passed) continue;
                    Trial full = Calculate(_layouts[i], _all);
                    if (full.At(0, MostPoints).Passed) return full;
                }
                return Calculate(most.Layout, _all);
            }

            static string Percent(double share) => (share * 100).ToString("0", Inv) + " %";

            void AddBehind(IEnumerable<ReceiverPoint> points) => _behind.AddRange(points.Except(_sample).Except(_behind).ToList());

            Found Nothing(string why) => new Found { Layouts = _layouts, Note = why };

            /// <summary>The layouts to try, by index: all of a few, else ones that grow by about a third.</summary>
            List<int> Steps()
            {
                var steps = new List<int>();
                for (int i = 0; i < _layouts.Count; i++)
                    if (_layouts.Count <= 8 || steps.Count == 0 || i == _layouts.Count - 1
                        || _layouts[i].Count >= 1.35 * _layouts[steps[steps.Count - 1]].Count) steps.Add(i);
                return steps;
            }

            Trial Calculate(SpeakerLayout layout, List<ReceiverPoint> points, CalculationQuality quality = CalculationQuality.Full)
            {
                _token.ThrowIfCancellationRequested();
                var sources = layout.Positions.Select((p, i) => new ComputeSource
                {
                    Position = p,
                    FacingDirection = JobInputBuilder.ResolveFacing(_speaker.ProfileSource, layout.Facings[i], _speaker.TiltDownDeg),
                    Profile = _speaker
                }).Concat(_others).ToList();
                var input = new AcousticJobInput
                {
                    Settings = _job.Settings, Rooms = _job.Rooms, Walls = _job.Walls, Environment = _job.Environment, Quality = quality,
                    Sources = sources,
                    Receivers = points.Select((p, i) => new ReceiverPoint { Index = i, Position = p.Position, RoomIndex = p.RoomIndex }).ToList()
                };
                return new Trial(input, layout, points, points == _all ? points.Count : _sample.Count, _criteria, _room, _token);
            }

            /// <summary>How much louder the speakers have to play for the layout to pass, dB; null when no louder speaker helps.</summary>
            static double? GainNeeded(Trial t)
            {
                for (double g = Math.Max(1, Math.Ceiling(-t.At(0).ToSpareDb)); g <= MaxGainDb; g++)
                    if (t.At(g).Passed) return g;
                return null;
            }

            /// <summary>"3 dB more: 93 dB at 1 m (a tap of 3 W)".</summary>
            string Louder(double gainDb)
            {
                string text = $"{gainDb.ToString("0", Inv)} dB more: {(_speaker.OnAxisSplDb + gainDb).ToString("0.#", Inv)} dB at 1 m";
                return _speaker.LevelIsCalculated
                    ? text + $", a tap of {Watts(_speaker.TapPowerW.Value * Math.Pow(10, gainDb / 10))} W" : text;
            }

            static string Speakers(int n) => n == 1 ? "1 speaker" : n.ToString(Inv) + " speakers";

            static string Watts(double w) => w.ToString(w < 10 ? "0.0" : "0", Inv);

            string PassNote(Trial pass, (Trial Trial, double GainDb)? louder, Trial most)
            {
                if (most != null && most.Layout.Count <= 0.75 * pass.Layout.Count)
                    return $"{Speakers(most.Layout.Count)} would do for {Percent(MostPoints)} of the listener points.";
                if (louder != null && louder.Value.GainDb <= 10 && louder.Value.Trial.Layout.Count <= 0.75 * pass.Layout.Count)
                    return $"{Speakers(louder.Value.Trial.Layout.Count)} would do with {Louder(louder.Value.GainDb)}.";
                // Transformer taps halve the power: the lowest one that still passes
                if (!_speaker.LevelIsCalculated) return "";
                int halvings = 0;
                while (halvings < 4 && pass.At(-10 * Math.Log10(Math.Pow(2, halvings + 1))).Passed) halvings++;
                return halvings == 0 ? "" : $"A tap of {(_speaker.TapPowerW.Value / Math.Pow(2, halvings)).ToString("0.##", Inv)} W is enough.";
            }

            /// <summary>No layout passes at any level: the one that comes closest, and what is in the way.</summary>
            Found NothingPasses(List<Trial> tried)
            {
                double Score(Trial t)
                {
                    Judgement j = t.At(0);
                    return Math.Max(0, -j.ToSpareDb) / 3 + Math.Max(0, j.SpreadOverDb) / 2 + Math.Max(0, j.StiShort) / 0.05;
                }
                double lowest = tried.Min(Score);
                Trial best = tried.OrderBy(t => t.Layout.Count).First(t => Score(t) <= lowest + 0.25);
                Judgement now = best.At(0);
                string note;
                if (now.StiShort > 0 && best.StiWithoutNoise() < best.StiTarget)
                    note = $"Reverberation keeps the STI at {best.StiWithoutNoise().ToString("0.00", Inv)} at most: the room needs more sound absorption, not more speakers.";
                else if (now.SpreadOverDb > 0)
                    note = $"The level varies by {(_criteria.SplSpreadMaxDb + now.SpreadOverDb).ToString("0.0", Inv)} dB even with the best layout found.";
                else
                    note = $"Needs a speaker more than {MaxGainDb.ToString("0", Inv)} dB louder.";
                return new Found { Layout = best.Layout, Layouts = _layouts, Note = note };
            }
        }

        /// <summary>How a layout does against the criteria. The verdict is the report's; the distances only guide the search.</summary>
        class Judgement
        {
            public bool Passed;

            /// <summary>Level above the lowest allowed (dBA and above the noise), dB; negative = too quiet.</summary>
            public double ToSpareDb = 1000;

            /// <summary>Level variation beyond the allowed, dB; positive = too much.</summary>
            public double SpreadOverDb = -1000;

            /// <summary>STI missing to the target; positive = too low.</summary>
            public double StiShort = -1;
        }

        /// <summary>
        /// One calculated layout. The speakers' level only shifts every level and changes the STI through the noise, so
        /// what other levels would bring follows without calculating the sound again.
        /// </summary>
        class Trial
        {
            readonly AcousticJobInput _input;
            readonly List<ReceiverPoint> _points;
            readonly int _sampleCount;
            readonly ReportCriteria _criteria;
            readonly int _room;
            readonly List<ReceiverResult> _results;
            readonly List<ReceiverBandData> _bands;
            readonly Dictionary<(double, double), Judgement> _judged = new Dictionary<(double, double), Judgement>();
            double _stiWithoutNoise = -1;

            public SpeakerLayout Layout { get; }

            /// <param name="sampleCount">How many of the points, from the first, are spread evenly: shares of the points are counted among these.</param>
            public Trial(AcousticJobInput input, SpeakerLayout layout, List<ReceiverPoint> points, int sampleCount, ReportCriteria criteria, int room, CancellationToken token)
            {
                _input = input; Layout = layout; _points = points; _sampleCount = sampleCount; _criteria = criteria; _room = room;
                (_results, _bands) = new SPLCalculator().Calculate(input, token, null);
            }

            /// <summary>
            /// The verdict with every speaker <paramref name="gainDb"/> louder, when at most the share
            /// <paramref name="ofPoints"/> of the points has to meet the point criteria (less if the criteria ask for less).
            /// </summary>
            public Judgement At(double gainDb, double ofPoints = 1)
            {
                double coverage = Math.Max(0.5, Math.Min(ofPoints, _criteria.PointCoverage));
                if (_judged.TryGetValue((gainDb, coverage), out Judgement j)) return j;
                ReportCriteria criteria = _criteria.Clone();
                criteria.PointCoverage = coverage;
                AcousticJobOutput output = Output(gainDb, coverage < 1 ? _sampleCount : _points.Count);
                RoomStatistics room = RoomStatisticsCalculator.Compute(_input, output).First(r => r.RoomIndex == _room);
                j = new Judgement { Passed = CriteriaEvaluator.Assess(room, output, criteria, Text).Outcome == RoomOutcome.Pass };

                double q = 1 - coverage;
                double[] Sorted(VisualizationMode m) => output.Results.Select(r => HeatmapMath.GetValue(r, m)).OrderBy(v => v).ToArray();
                double Point(double[] v, double p) => RoomStatisticsCalculator.Percentile(v, p);
                double level = Point(Sorted(VisualizationMode.SPL_A), q);
                double[] spl = Sorted(VisualizationMode.SPL), sti = Sorted(VisualizationMode.STI);
                if (_criteria.CheckSplMinA) j.ToSpareDb = level - _criteria.SplMinDbA;
                if (_criteria.CheckSignalToNoise && !double.IsNaN(room.BackgroundDbA))
                    j.ToSpareDb = Math.Min(j.ToSpareDb, level - room.BackgroundDbA - _criteria.SignalToNoiseMinDb);
                if (_criteria.CheckSplSpread) j.SpreadOverDb = Point(spl, 1 - q / 2) - Point(spl, q / 2) - _criteria.SplSpreadMaxDb;
                if (_criteria.CheckStiMin) j.StiShort = _criteria.StiMin - Point(sti, q);
                if (_criteria.CheckStiMean) j.StiShort = Math.Max(j.StiShort, _criteria.StiMeanMin - sti.Average());
                return _judged[(gainDb, coverage)] = j;
            }

            public double StiTarget => _criteria.CheckStiMin ? _criteria.StiMin : _criteria.CheckStiMean ? _criteria.StiMeanMin : 0;

            /// <summary>The STI the criterion looks at if the room were silent: what reverberation alone leaves.</summary>
            public double StiWithoutNoise()
            {
                if (_stiWithoutNoise >= 0) return _stiWithoutNoise;
                double[] silence = Enumerable.Repeat(-100.0, OctaveBands.Count).ToArray();
                double q = 1 - Math.Max(0.5, Math.Min(1, _criteria.PointCoverage));
                double[] sti = _bands.Take(q > 0 ? _sampleCount : _points.Count).Select(b => STICalculator.ComputeSti(b, silence, _input.Environment.RT60ByBand)).OrderBy(v => v).ToArray();
                return _stiWithoutNoise = _criteria.CheckStiMin ? RoomStatisticsCalculator.Percentile(sti, q) : sti.Average();
            }

            /// <summary>The points with the lowest STI, the lowest levels (dBA, dB) and the highest: a quarter of <paramref name="count"/> each.</summary>
            public IEnumerable<ReceiverPoint> WorstPoints(int count)
            {
                List<ReceiverResult> r = Output(0, _points.Count).Results;
                IEnumerable<int> Lowest(Func<ReceiverResult, double> value) =>
                    Enumerable.Range(0, r.Count).OrderBy(i => value(r[i])).Take(count / 4);
                return Lowest(x => x.Sti).Concat(Lowest(x => x.SplDbA)).Concat(Lowest(x => x.SplDb)).Concat(Lowest(x => -x.SplDb))
                    .Distinct().Select(i => _points[i]);
            }

            AcousticJobOutput Output(double gainDb, int count)
            {
                double factor = Math.Pow(10, gainDb / 10);
                double[] Scale(double[] v) => v?.Select(x => x * factor).ToArray();
                var bands = _bands.Take(count).Select(b => gainDb == 0 ? b : new ReceiverBandData
                {
                    ReceiverIndex = b.ReceiverIndex,
                    EarlyLinearByBand = Scale(b.EarlyLinearByBand),
                    LateLinearByBand = Scale(b.LateLinearByBand),
                    ModulationRe = b.ModulationRe?.Select(Scale).ToArray(),
                    ModulationIm = b.ModulationIm?.Select(Scale).ToArray()
                }).ToList();
                var results = _results.Take(count).Select(r => new ReceiverResult
                {
                    ReceiverIndex = r.ReceiverIndex, Position = r.Position, RoomIndex = r.RoomIndex,
                    SplDb = r.SplDb + gainDb, SplDbA = r.SplDbA + gainDb, SplDbByBand = r.SplDbByBand?.Select(v => v + gainDb).ToArray()
                }).ToList();
                STICalculator.Calculate(results, bands, _input.Environment.BackgroundNoiseByBand, _input.Environment.RT60ByBand, _input.Rooms);
                return new AcousticJobOutput { Results = results, Rooms = _input.Rooms, Quality = _input.Quality };
            }
        }
    }
}
