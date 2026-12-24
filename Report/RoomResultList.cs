using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SoundCalcs.Compute;
using SoundCalcs.Domain;

namespace SoundCalcs.Report
{
    /// <summary>One room on the Results page.</summary>
    public class RoomResultRow
    {
        public string Name { get; set; } = "";

        /// <summary>"48 m² · 4 speakers"; "no speakers" is also why a room is not judged.</summary>
        public string Facts { get; set; } = "";
        public RoomOutcome Outcome { get; set; } = RoomOutcome.NotAssessed;
        public bool Passed => Outcome == RoomOutcome.Pass;
        public bool Failed => Outcome == RoomOutcome.Fail;

        /// <summary>What is wrong, a sentence for each requirement that is not met: "Too quiet: 61.2 dBA, 65 dBA needed."</summary>
        public List<string> Problems { get; set; } = new List<string>();

        /// <summary>The values that are fine: "STI 0.69 · even within 0.5 dB · 88.5 dBA".</summary>
        public string Values { get; set; } = "";

        /// <summary>
        /// Said when the room's reverberation alone keeps its speech clarity below the requirement: "The room echoes for 3.1 s:
        /// softer surfaces help, more speakers do not." Else empty.
        /// </summary>
        public string Advice { get; set; } = "";

        /// <summary>Every requirement in full with its value, as the tooltip; null when none was checked.</summary>
        public string Tip { get; set; }

        /// <summary>"Suggested: 3 × 2 speakers, 3.2 × 3.0 m apart"; empty when the room's speakers are not a suggestion.</summary>
        public string Suggestion { get; set; } = "";

        /// <summary>What keeps the suggestion from the targets, or what else would do.</summary>
        public string SuggestionNote { get; set; } = "";
    }

    /// <summary>
    /// The Results page's list of rooms, judged like the report (<see cref="CriteriaEvaluator"/>), so both always agree.
    /// Rooms that fail come first. In English, like the rest of the window. Revit-free.
    /// </summary>
    public class RoomResultList
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>The answer: "3 of 12 rooms need work".</summary>
        public string Headline { get; private set; } = "";

        /// <summary>Pass when every judged room is fine, Fail when one is not, NotAssessed when none was judged.</summary>
        public RoomOutcome Outcome { get; private set; } = RoomOutcome.NotAssessed;
        public bool Passed => Outcome == RoomOutcome.Pass;
        public bool Failed => Outcome == RoomOutcome.Fail;

        /// <summary>The requirements that are switched on, in one line.</summary>
        public string CriteriaLine { get; private set; } = "";

        /// <summary>The rooms that were judged, and those a suggested layout has something to say about.</summary>
        public List<RoomResultRow> Rows { get; private set; } = new List<RoomResultRow>();

        /// <summary>The others: mostly rooms without speakers, which would only push the answer out of sight.</summary>
        public List<RoomResultRow> NotJudged { get; private set; } = new List<RoomResultRow>();

        /// <summary>"11 rooms without speakers"; empty when every room is in <see cref="Rows"/>.</summary>
        public string NotJudgedText { get; private set; } = "";

        /// <summary>The rooms as they were judged, for the plan.</summary>
        public List<RoomAssessment> Assessments { get; private set; } = new List<RoomAssessment>();

        /// <summary>Said once above the rooms when some of the speakers are suggested ones; else empty.</summary>
        public string SuggestionLine { get; private set; } = "";

        /// <summary>Said once above the rooms when some of them echo too long for clear speech, and where that is set; else empty.</summary>
        public string EchoLine { get; private set; } = "";

        /// <summary>Null without results, or when the job's inputs are gone (speakers and noise would be unknown).</summary>
        /// <param name="suggested">The area's <see cref="AnalysisArea.SuggestedRooms"/>.</param>
        public static RoomResultList Build(AcousticJobInput input, AcousticJobOutput output, ReportCriteria criteria,
            IEnumerable<SuggestedRoom> suggested = null)
        {
            if (input == null || output?.Results == null || output.Results.Count == 0) return null;
            var t = new ReportText(ReportLanguage.English);
            ReportCriteria c = criteria ?? new ReportCriteria();
            List<RoomAssessment> rooms = CriteriaEvaluator.AssessRooms(input, output, c, t);
            var rowOf = rooms.ToDictionary(r => r, r => Row(r, c));
            int suggestedCount = input.Sources.Count(s => s.ElementId < 0);
            if (suggestedCount > 0)
                foreach (SuggestedRoom s in suggested ?? Enumerable.Empty<SuggestedRoom>())
                {
                    int i = (output.Rooms ?? input.Rooms).FindIndex(r => r.ContainsPoint(new Vec2(s.AnchorX, s.AnchorY)));
                    RoomAssessment room = rooms.FirstOrDefault(r => r.Room.RoomIndex == i);
                    // Speakers added or taken away since: the room is no longer what was suggested
                    if (i < 0 || room == null || room.Room.SpeakerCount != s.SpeakerCount) continue;
                    rowOf[room].Suggestion = s.Layout.Length > 0 ? "Suggested: " + s.Layout : "No layout found";
                    rowOf[room].SuggestionNote = s.Note;
                    if (s.Note.StartsWith("Reverberation", StringComparison.Ordinal)) rowOf[room].Advice = "";   // it says the same
                }
            int passed = rooms.Count(r => r.Outcome == RoomOutcome.Pass), failed = rooms.Count(r => r.Outcome == RoomOutcome.Fail);
            List<RoomResultRow> rows = rooms.OrderBy(r => r.Outcome == RoomOutcome.Fail ? 0 : r.Outcome == RoomOutcome.Pass ? 1 : 2)
                .Select(r => rowOf[r]).ToList();
            List<RoomResultRow> notJudged = rows.Where(r => r.Outcome == RoomOutcome.NotAssessed && r.Suggestion.Length == 0).ToList();
            bool allSilent = rooms.Where(r => notJudged.Contains(rowOf[r])).All(r => r.Room.SpeakerCount == 0);
            List<RoomAssessment> echoing = rooms.Where(r => Echoes(r)).ToList();
            return new RoomResultList
            {
                EchoLine = EchoText(echoing.Count, echoing.Any(r => r.Room.Rt60Estimated)),
                Headline = HeadlineText(passed, failed),
                Outcome = failed > 0 ? RoomOutcome.Fail : passed > 0 ? RoomOutcome.Pass : RoomOutcome.NotAssessed,
                CriteriaLine = CriteriaText(c, t),
                Assessments = rooms,
                Rows = rows.Except(notJudged).ToList(),
                NotJudged = notJudged,
                NotJudgedText = notJudged.Count == 0 ? "" : $"{notJudged.Count} room{(notJudged.Count == 1 ? "" : "s")} {(allSilent ? "without speakers" : "not assessed")}",
                SuggestionLine = suggestedCount == 0 ? "" : suggestedCount == 1 ? "1 speaker is suggested and is not in the Revit model."
                    : suggestedCount.ToString(Inv) + " speakers are suggested and are not in the Revit model."
            };
        }

        /// <summary>The room fails on speech clarity, and its reverberation alone would make it fail.</summary>
        static bool Echoes(RoomAssessment a) =>
            a.Room.EnclosureRatio > 0.01 && a.Room.Rt60ByBand != null &&
            a.Results.Any(r => !r.Passed && (r.Kind == CriterionKind.StiMin || r.Kind == CriterionKind.StiMean) && STICalculator.OfReverberation(a.Room.Rt60ByBand) < r.Limit);

        static string EchoText(int rooms, bool estimated) =>
            rooms == 0 ? "" : (rooms == 1 ? "1 room echoes" : rooms.ToString(Inv) + " rooms echo") + " too long for clear speech. " +
                (estimated ? "That comes from what the floor and the ceiling are made of: check it on the Room page." : "Check the reverberation time on the Room page.");

        static string HeadlineText(int passed, int failed)
        {
            int judged = passed + failed;
            return judged == 0 ? "No room was judged"
                : judged == 1 ? (failed == 1 ? "The room needs work" : "The room is fine")
                : failed == 0 ? (judged == 2 ? "Both" : "All " + judged) + " rooms are fine"
                : failed == judged ? (judged == 2 ? "Both" : "All " + judged) + " rooms need work"
                : $"{failed} of {judged} rooms need{(failed == 1 ? "s" : "")} work";
        }

        static string CriteriaText(ReportCriteria c, ReportText t)
        {
            List<string> parts = CriteriaEvaluator.Targets(c, t).Select(x =>
            {
                switch (x.Kind)
                {
                    case CriterionKind.StiMin: return "speech clarity (STI) from " + Number(CriterionKind.StiMin, x.Limit);
                    case CriterionKind.StiMean: return "average STI from " + Number(CriterionKind.StiMean, x.Limit);
                    case CriterionKind.SplSpread: return "even within " + Limit(x.Limit) + " dB";
                    case CriterionKind.SplMinA: return "level from " + Limit(x.Limit) + " dBA";
                    default: return Limit(x.Limit) + " dB above noise";
                }
            }).ToList();
            if (parts.Count == 0) return "No requirement is switched on.";
            string text = string.Join(", ", parts);
            return char.ToUpperInvariant(text[0]) + text.Substring(1) +
                   (c.PointCoverage < 1.0 ? string.Format(Inv, ". The worst {0:0.#} % of the points are left out.", (1 - c.PointCoverage) * 100) : "");
        }

        static string Limit(double v) => v.ToString("0.#", Inv);

        static string Number(CriterionKind kind, double v) => v.ToString(kind == CriterionKind.StiMin || kind == CriterionKind.StiMean ? "0.00" : "0.0", Inv);

        /// <summary>A value that misses its limit must not read as if it met it: 0.499 beside 0.50 is "0.499".</summary>
        static string Missed(CriterionResult r)
        {
            string text = Number(r.Kind, r.Number);
            for (string f = r.Kind == CriterionKind.StiMin || r.Kind == CriterionKind.StiMean ? "0.000" : "0.00"; f.Length < 9; f += "0")
            {
                if (double.Parse(text, Inv) != Math.Round(r.Limit, 6)) break;
                text = r.Number.ToString(f, Inv);
            }
            return text;
        }

        static string Problem(CriterionResult r, ReportCriteria c)
        {
            string value = Missed(r);
            switch (r.Kind)
            {
                case CriterionKind.StiMin: return $"Speech is not clear enough: STI {value}, {Number(r.Kind, r.Limit)} needed.";
                case CriterionKind.StiMean: return $"Speech is not clear enough on average: STI {value}, {Number(r.Kind, r.Limit)} needed.";
                case CriterionKind.SplSpread:
                    return $"Too uneven: {value} dB between {(c.PointCoverage < 1.0 ? "loud and quiet spots" : "the loudest and the quietest spot")}, {Limit(r.Limit)} dB allowed.";
                case CriterionKind.SplMinA: return $"Too quiet: {value} dBA, {Limit(r.Limit)} dBA needed.";
                default: return $"Too close to the background noise: {value} dB above it, {Limit(r.Limit)} dB needed.";
            }
        }

        static string Fine(CriterionResult r)
        {
            string value = Number(r.Kind, r.Number);
            switch (r.Kind)
            {
                case CriterionKind.StiMin: return "STI " + value;
                case CriterionKind.StiMean: return "average STI " + value;
                case CriterionKind.SplSpread: return "even within " + value + " dB";
                case CriterionKind.SplMinA: return value + " dBA";
                default: return value + " dB above noise";
            }
        }

        static RoomResultRow Row(RoomAssessment a, ReportCriteria c)
        {
            RoomStatistics r = a.Room;
            string speakers = r.SpeakerCount == 0 ? "no speakers" : r.SpeakerCount == 1 ? "1 speaker" : r.SpeakerCount.ToString(Inv) + " speakers";
            return new RoomResultRow
            {
                Name = PlanFigureBuilder.RoomDisplayName(r.Name),
                Facts = r.AreaM2 > 0 ? r.AreaM2.ToString("0", Inv) + " m² · " + speakers : speakers,
                Outcome = a.Outcome,
                Problems = a.Results.Where(x => !x.Passed).Select(x => Problem(x, c)).ToList(),
                Values = string.Join(" · ", a.Results.Where(x => x.Passed).Select(Fine)),
                Advice = Echoes(a) ? $"The room echoes for {r.Rt60ByBand[2].ToString("0.0", Inv)} s: softer surfaces help, more speakers do not." : "",
                Tip = a.Results.Count == 0 ? null : string.Join("\n", a.Results.Select(x => $"{x.Name}: {x.Value}, target {x.Target}"))
            };
        }
    }
}
