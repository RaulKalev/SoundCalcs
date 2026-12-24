using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.UI.ViewModels;
using SoundCalcs.Visualization;

namespace SoundCalcs.Report
{
    /// <summary>How something changed from the other layout to this one.</summary>
    public enum ChangeKind
    {
        Worse,
        /// <summary>Some criteria better, others worse.</summary>
        Mixed,
        Better,
        /// <summary>Less than a noticeable change.</summary>
        Same,
        NotAssessed
    }

    /// <summary>One criterion of a room in both layouts: "STI 0.42 → 0.55".</summary>
    public class RoomComparisonValue
    {
        public string Text { get; set; } = "";
        public ChangeKind Change { get; set; } = ChangeKind.Same;

        /// <summary>"better", "worse" or empty.</summary>
        public string ChangeText { get; set; } = "";
        public bool Better => Change == ChangeKind.Better;
        public bool Worse => Change == ChangeKind.Worse;
        public string Tip { get; set; } = "";
    }

    /// <summary>One room of the comparison on the Results page.</summary>
    public class RoomComparisonRow
    {
        public string Name { get; set; } = "";

        /// <summary>"48 m² · 4 → 6 speakers · Fail → Pass".</summary>
        public string Facts { get; set; } = "";
        public ChangeKind Change { get; set; } = ChangeKind.NotAssessed;
        public string ChangeText { get; set; } = "";
        public bool Better => Change == ChangeKind.Better;
        public bool Worse => Change == ChangeKind.Worse;
        public bool Mixed => Change == ChangeKind.Mixed;

        /// <summary>There is no speaker in it in either layout.</summary>
        public bool IsSilent { get; set; }
        public List<RoomComparisonValue> Values { get; set; } = new List<RoomComparisonValue>();
    }

    /// <summary>
    /// One area's results next to another area's, point by point and room by room: whether moving the speakers helped.
    /// Everything reads "from the other layout to this one", so a positive difference means this area has more. The rooms
    /// are this area's, judged on the same points in both (<see cref="ReportCriteria"/>). In English, like the window.
    /// Revit-free.
    /// </summary>
    public class AreaComparison
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>This area's name and the other's.</summary>
        public string Name { get; private set; } = "";
        public string OtherName { get; private set; } = "";
        public AcousticJobOutput Output { get; private set; }
        public AcousticJobInput OtherInput { get; private set; }
        public AcousticJobOutput OtherOutput { get; private set; }

        /// <summary>The other layout's result at each of this one's points, in their order; null where it has none.</summary>
        public ReceiverResult[] OtherAt { get; private set; } = new ReceiverResult[0];
        public int CommonPoints { get; private set; }

        /// <summary>False when the two areas lie somewhere else entirely: then only the plans can be looked at.</summary>
        public bool HasCommonPoints => CommonPoints > 0;

        /// <summary>What was changed between the two.</summary>
        public JobDifference Changes { get; private set; }

        /// <summary>"Better in 2 rooms, worse in 1, no real change in 3".</summary>
        public string Headline { get; private set; } = "";

        /// <summary>"5 of 6 rooms meet the requirements, 3 of 6 in “Floor 1”"; empty when no room was assessed.</summary>
        public string PassLine { get; private set; } = "";

        /// <summary>What to keep in mind: other inputs that differ, points that are missing.</summary>
        public List<string> Notes { get; } = new List<string>();

        /// <summary>This area's rooms, worse ones first.</summary>
        public List<RoomComparisonRow> Rows { get; private set; } = new List<RoomComparisonRow>();

        /// <summary>The rooms that got worse or better; the page lists these.</summary>
        public List<RoomComparisonRow> ChangedRows => Rows.Where(r => r.Worse || r.Mixed || r.Better).ToList();

        /// <summary>The other rooms, by name: "No real change: Room 2, Room 5. Without speakers: Room 7."</summary>
        public string UnchangedLine
        {
            get
            {
                string Line(string what, Func<RoomComparisonRow, bool> which)
                {
                    var names = Rows.Where(which).Select(r => r.Name).ToList();
                    return names.Count == 0 ? "" : $"{what}: {string.Join(", ", names)}.";
                }
                return string.Join(" ", new[]
                {
                    Line("No real change", r => r.Change == ChangeKind.Same), Line("Without speakers", r => r.Change == ChangeKind.NotAssessed && r.IsSilent),
                    Line("Not assessed", r => r.Change == ChangeKind.NotAssessed && !r.IsSilent)
                }.Where(x => x.Length > 0));
            }
        }

        /// <summary>Compares a calculation with another area's. Null when either has no results or no inputs.</summary>
        public static AreaComparison Build(string name, AcousticJobInput input, AcousticJobOutput output,
            string otherName, AcousticJobInput otherInput, AcousticJobOutput otherOutput, ReportCriteria criteria)
        {
            if (input == null || otherInput == null || !HasPoints(output) || !HasPoints(otherOutput)) return null;
            var c = new AreaComparison
            {
                Name = name ?? "", OtherName = otherName ?? "", Output = output, OtherInput = otherInput, OtherOutput = otherOutput,
                Changes = JobDifference.Between(otherInput, input)
            };
            List<RoomPolygon> rooms = RoomsOf(input, output), otherRooms = RoomsOf(otherInput, otherOutput);
            bool sameGrid = c.Sample(output, otherRooms, otherInput.Settings?.GridSpacingM ?? 0);
            c.AddNotes(input, sameGrid);
            c.CompareRooms(input, rooms, otherRooms, criteria ?? new ReportCriteria());
            return c;
        }

        static bool HasPoints(AcousticJobOutput o) => o?.Results != null && o.Results.Count > 0;

        static List<RoomPolygon> RoomsOf(AcousticJobInput input, AcousticJobOutput output) =>
            output.Rooms != null && output.Rooms.Count > 0 ? output.Rooms : input.Rooms ?? new List<RoomPolygon>();

        bool Sample(AcousticJobOutput output, List<RoomPolygon> otherRooms, double spacing)
        {
            var sampler = new ResultSampler(OtherOutput, otherRooms, spacing);
            bool sameGrid = true;
            OtherAt = new ReceiverResult[output.Results.Count];
            for (int i = 0; i < OtherAt.Length; i++)
            {
                OtherAt[i] = sampler.At(output.Results[i].Position, out bool exact);
                if (OtherAt[i] == null) continue;
                CommonPoints++;
                sameGrid &= exact;
            }
            return sameGrid;
        }

        // ── The difference map ───────────────────────────────────────────────

        /// <summary>A result's value; NaN when it was not calculated (no result, no octave bands in an older file).</summary>
        public static double ValueOf(ReceiverResult r, VisualizationMode mode)
        {
            int band = HeatmapMath.GetOctaveBandIndex(mode);
            if (r == null || (band >= 0 && (r.SplDbByBand == null || r.SplDbByBand.Length <= band))) return double.NaN;
            double v = HeatmapMath.GetValue(r, mode);
            return double.IsInfinity(v) ? double.NaN : v;
        }

        /// <summary>This layout minus the other at each of this one's points; NaN where there is nothing to compare.</summary>
        public double[] Differences(VisualizationMode mode)
        {
            var d = new double[OtherAt.Length];
            for (int i = 0; i < d.Length; i++) d[i] = ValueOf(Output.Results[i], mode) - ValueOf(OtherAt[i], mode);
            return d;
        }

        /// <summary>
        /// The difference map in two lines: "+1.4 dB on average, from −6.0 dB to +9.1 dB" and "At least 1 dB higher at 62 % of
        /// the points, lower at 20 %".
        /// </summary>
        public (string Average, string Shares) DifferenceSummary(VisualizationMode mode)
        {
            double[] all = Differences(mode).Where(d => !double.IsNaN(d)).ToArray();
            ModeStatistics s = RoomStatisticsCalculator.ForValues(mode, all);
            if (s.Count == 0) return ("Nothing to compare for this quantity", "");
            double step = mode == VisualizationMode.STI ? CriteriaEvaluator.StiStep : CriteriaEvaluator.LevelStepDb;
            double higher = all.Count(d => d >= step - 1e-9) / (double)all.Length, lower = all.Count(d => d <= -step + 1e-9) / (double)all.Length;
            string Signed(double v) => HeatmapMath.SignedLabel(v, mode);
            string by = mode == VisualizationMode.STI ? step.ToString("0.00", Inv) : step.ToString("0", Inv) + " dB";
            return ($"{Signed(s.Mean)} on average, from {Signed(s.Min)} to {Signed(s.Max)}",
                higher + lower == 0 ? $"Less than {by} at every point"
                : $"At least {by} higher at {Percent(higher)} of the points, lower at {Percent(lower)}");
        }

        /// <summary>A share in whole percent, but never 0 % when there is some and never 100 % when some is missing.</summary>
        static string Percent(double share) =>
            share > 0 && share < 0.01 ? "under 1 %" : share < 1 && share > 0.99 ? "99 %" : (share * 100).ToString("0", Inv) + " %";

        // ── Rooms ────────────────────────────────────────────────────────────

        void CompareRooms(AcousticJobInput input, List<RoomPolygon> rooms, List<RoomPolygon> otherRooms, ReportCriteria criteria)
        {
            // Both layouts on the same points and in the same rooms, so a room is only better for a better layout
            var now = new AcousticJobOutput { Rooms = rooms };
            var before = new AcousticJobOutput { Rooms = rooms.Select(r => r.Clone()).ToList() };
            var otherRoomsHere = new Dictionary<int, List<int>>();
            for (int i = 0; i < OtherAt.Length; i++)
            {
                if (OtherAt[i] == null) continue;
                int room = RoomStatisticsCalculator.RoomOf(Output.Results[i], rooms);
                now.Results.Add(InRoom(Output.Results[i], room));
                before.Results.Add(InRoom(OtherAt[i], room));
                if (!otherRoomsHere.TryGetValue(room, out List<int> list)) otherRoomsHere[room] = list = new List<int>();
                list.Add(OtherAt[i].RoomIndex);
            }
            // The other layout's own background noise, of the room most of the points lie in there
            foreach (var kv in otherRoomsHere.Where(x => x.Key >= 0))
            {
                int there = kv.Value.GroupBy(x => x).OrderByDescending(g => g.Count()).First().Key;
                before.Rooms[kv.Key].BackgroundNoiseByBand = there >= 0 && there < otherRooms.Count ? otherRooms[there].BackgroundNoiseByBand : null;
            }

            // Rooms without speakers are left out here, not by the evaluator: a room that lost its speakers has to show
            ReportCriteria all = criteria.Clone();
            all.SkipRoomsWithoutSpeakers = false;
            var t = new ReportText(ReportLanguage.English);
            List<RoomAssessment> nowRooms = CriteriaEvaluator.AssessRooms(input, now, all, t);
            List<RoomAssessment> beforeRooms = CriteriaEvaluator.AssessRooms(OtherInput, before, all, t);

            int passed = 0, passedBefore = 0, judged = 0;
            var rows = new List<RoomComparisonRow>();
            foreach (RoomAssessment a in nowRooms)
            {
                RoomAssessment b = beforeRooms.First(x => x.Room.RoomIndex == a.Room.RoomIndex);
                bool skip = criteria.SkipRoomsWithoutSpeakers && a.Room.SpeakerCount == 0 && b.Room.SpeakerCount == 0;
                RoomComparisonRow row = Row(b, a, skip || a.Outcome == RoomOutcome.NotAssessed || b.Outcome == RoomOutcome.NotAssessed);
                rows.Add(row);
                if (row.Change == ChangeKind.NotAssessed) continue;
                judged++;
                if (a.Outcome == RoomOutcome.Pass) passed++;
                if (b.Outcome == RoomOutcome.Pass) passedBefore++;
            }
            // Rooms the other layout has no point in
            for (int i = 0; i < rooms.Count; i++)
                if (!otherRoomsHere.ContainsKey(i) && Output.Results.Any(r => RoomStatisticsCalculator.RoomOf(r, rooms) == i))
                    rows.Add(new RoomComparisonRow
                    {
                        Name = PlanFigureBuilder.RoomDisplayName(rooms[i].Name), Facts = $"not in {Quoted(OtherName)}", ChangeText = "Not compared"
                    });

            Rows = rows.OrderBy(r => r.Change == ChangeKind.Worse ? 0 : r.Change == ChangeKind.Mixed ? 1 : r.Change == ChangeKind.Better ? 2
                : r.Change == ChangeKind.Same ? 3 : 4).ToList();
            Headline = HeadlineText(Rows);
            if (judged == 1)
                PassLine = passed == passedBefore ? (passed == 1 ? "It meets the requirements in both layouts" : "It meets the requirements in neither layout")
                    : passed == 1 ? $"It meets the requirements now, not in {Quoted(OtherName)}" : $"It no longer meets the requirements, it does in {Quoted(OtherName)}";
            else if (judged > 1)
                PassLine = $"{passed} of {judged} rooms {(passed == 1 ? "meets" : "meet")} the requirements, {passedBefore} in {Quoted(OtherName)}";
        }

        static ReceiverResult InRoom(ReceiverResult r, int room) => new ReceiverResult
        {
            ReceiverIndex = r.ReceiverIndex, Position = r.Position, RoomIndex = room,
            SplDb = r.SplDb, SplDbA = r.SplDbA, SplDbByBand = r.SplDbByBand, Sti = r.Sti, C80Db = r.C80Db, D50 = r.D50
        };

        static RoomComparisonRow Row(RoomAssessment before, RoomAssessment now, bool notAssessed)
        {
            int n = now.Room.SpeakerCount, b = before.Room.SpeakerCount;
            string speakers = n == b ? (n == 0 ? "no speakers" : n == 1 ? "1 speaker" : n.ToString(Inv) + " speakers")
                : b.ToString(Inv) + " → " + n.ToString(Inv) + (n == 1 ? " speaker" : " speakers");
            var facts = new List<string>();
            if (now.Room.AreaM2 > 0) facts.Add(now.Room.AreaM2.ToString("0", Inv) + " m²");
            facts.Add(speakers);
            var row = new RoomComparisonRow { Name = PlanFigureBuilder.RoomDisplayName(now.Room.Name), IsSilent = n == 0 && b == 0,
                ChangeText = n == 0 && b == 0 ? "No speakers" : "Not assessed" };
            if (!notAssessed)
            {
                facts.Add(before.Outcome == now.Outcome ? now.Outcome + " in both" : before.Outcome + " → " + now.Outcome);
                foreach (CriterionResult x in now.Results)
                {
                    CriterionResult y = before.Results.FirstOrDefault(r => r.Name == x.Name);
                    if (y != null) row.Values.Add(Value(y, x));
                }
                bool better = row.Values.Any(v => v.Better), worse = row.Values.Any(v => v.Worse);
                // Meeting the criteria or not outweighs the single values
                row.Change = before.Outcome != now.Outcome ? (now.Outcome == RoomOutcome.Pass ? ChangeKind.Better : ChangeKind.Worse)
                    : better && worse ? ChangeKind.Mixed : better ? ChangeKind.Better : worse ? ChangeKind.Worse : ChangeKind.Same;
                row.ChangeText = row.Change == ChangeKind.Same ? "No real change" : row.Change.ToString();
            }
            row.Facts = string.Join(" · ", facts);
            return row;
        }

        static RoomComparisonValue Value(CriterionResult before, CriterionResult now)
        {
            ChangeKind change = ChangeOf(before, now);
            string from = before.Value.Split(' ')[0], to = now.Value.Split(' ')[0];
            return new RoomComparisonValue
            {
                Text = now.ShortName + " " + (from == to ? now.Value + " in both" : from + " → " + now.Value) + (now.Passed ? "" : ", needs " + now.Target),
                Change = change,
                ChangeText = change == ChangeKind.Better ? "better" : change == ChangeKind.Worse ? "worse" : "",
                Tip = $"{now.Name}: {before.Value} → {now.Value}, target {now.Target}"
            };
        }

        /// <summary>
        /// Better or worse when the target is met or missed because of it, or when the value changed noticeably. A level
        /// that is high enough in both is neither.
        /// </summary>
        public static ChangeKind ChangeOf(CriterionResult before, CriterionResult now)
        {
            if (before.Passed != now.Passed) return now.Passed ? ChangeKind.Better : ChangeKind.Worse;
            if (now.TargetIsEnough && now.Passed) return ChangeKind.Same;
            double gain = now.LowerIsBetter ? before.Number - now.Number : now.Number - before.Number;
            return gain >= now.NoticeableStep - 1e-9 ? ChangeKind.Better : gain <= -now.NoticeableStep + 1e-9 ? ChangeKind.Worse : ChangeKind.Same;
        }

        static string HeadlineText(List<RoomComparisonRow> rows)
        {
            int Count(ChangeKind k) => rows.Count(r => r.Change == k);
            int better = Count(ChangeKind.Better), worse = Count(ChangeKind.Worse), mixed = Count(ChangeKind.Mixed), same = Count(ChangeKind.Same);
            int judged = better + worse + mixed + same;
            if (judged == 0) return "No room was assessed";
            if (judged == 1)
                return better == 1 ? "The room is better" : worse == 1 ? "The room is worse" : mixed == 1 ? "The room is better in some values, worse in others"
                    : "No real change in the room";
            if (better == judged) return $"Better in all {judged} rooms";
            if (worse == judged) return $"Worse in all {judged} rooms";
            if (same == judged) return $"No real change in the {judged} rooms";
            var parts = new List<string>();
            void Part(int n, string what)
            {
                if (n > 0) parts.Add(parts.Count == 0 ? $"{char.ToUpperInvariant(what[0])}{what.Substring(1)} in {n} {(n == 1 ? "room" : "rooms")}" : $"{what} in {n}");
            }
            Part(better, "better");
            Part(worse, "worse");
            Part(mixed, "mixed");
            Part(same, "no real change");
            return string.Join(", ", parts);
        }

        // ── Notes ────────────────────────────────────────────────────────────

        void AddNotes(AcousticJobInput input, bool sameGrid)
        {
            string other = Quoted(OtherName);
            if (!HasCommonPoints)
            {
                Notes.Add("The two areas have no point in common, so there is no difference to show. Compare an area with its own copy.");
                return;
            }
            if (Changes.OtherInputs.Count > 0)
                Notes.Add($"Not only the speakers differ: {string.Join(", ", Changes.OtherInputs)}.");
            if (Output.Quality != OtherOutput.Quality)
                Notes.Add((OtherOutput.Quality == CalculationQuality.Draft ? $"{other} is only a quick preview and this area is calculated in full." : $"This area is only a quick preview and {other} is calculated in full.")
                    + " Part of the difference comes from that.");
            if (CommonPoints < Output.Results.Count)
                Notes.Add($"{CommonPoints} of {Output.Results.Count} points are also in {other}. The rest is left out.");
            if (!sameGrid)
                Notes.Add($"The grid points are not the same, so {other} is read between its points.");
        }

        static string Quoted(string name) => "“" + name + "”";
    }
}
