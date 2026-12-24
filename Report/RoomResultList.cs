using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SoundCalcs.Domain;

namespace SoundCalcs.Report
{
    /// <summary>One criterion of a room on the Results page: "STI 0.42, needs ≥ 0.50".</summary>
    public class RoomResultValue
    {
        /// <summary>The value; a failed criterion also says what it needs.</summary>
        public string Text { get; set; } = "";
        public bool Failed { get; set; }

        /// <summary>The criterion in full, as the tooltip.</summary>
        public string Tip { get; set; } = "";
    }

    /// <summary>One room on the Results page.</summary>
    public class RoomResultRow
    {
        public string Name { get; set; } = "";

        /// <summary>"48 m² · 4 speakers"; "no speakers" is also why a room is not assessed.</summary>
        public string Facts { get; set; } = "";
        public RoomOutcome Outcome { get; set; } = RoomOutcome.NotAssessed;
        public string OutcomeText { get; set; } = "";
        public bool Passed => Outcome == RoomOutcome.Pass;
        public bool Failed => Outcome == RoomOutcome.Fail;

        public List<RoomResultValue> Values { get; set; } = new List<RoomResultValue>();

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

        /// <summary>"3 of 12 rooms do not meet the criteria".</summary>
        public string Headline { get; private set; } = "";

        /// <summary>The criteria that are switched on, in one line.</summary>
        public string CriteriaLine { get; private set; } = "";

        public List<RoomResultRow> Rows { get; private set; } = new List<RoomResultRow>();

        /// <summary>The rooms as they were judged, for the plan.</summary>
        public List<RoomAssessment> Assessments { get; private set; } = new List<RoomAssessment>();

        /// <summary>Said once above the rooms when some of the speakers are suggested ones; else empty.</summary>
        public string SuggestionLine { get; private set; } = "";

        /// <summary>Null without results, or when the job's inputs are gone (speakers and noise would be unknown).</summary>
        /// <param name="suggested">The area's <see cref="AnalysisArea.SuggestedRooms"/>.</param>
        public static RoomResultList Build(AcousticJobInput input, AcousticJobOutput output, ReportCriteria criteria,
            IEnumerable<SuggestedRoom> suggested = null)
        {
            if (input == null || output?.Results == null || output.Results.Count == 0) return null;
            var t = new ReportText(ReportLanguage.English);
            ReportCriteria c = criteria ?? new ReportCriteria();
            List<RoomAssessment> rooms = CriteriaEvaluator.AssessRooms(input, output, c, t);
            var rowOf = rooms.ToDictionary(r => r, r => Row(r, t));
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
                }
            int passed = rooms.Count(r => r.Outcome == RoomOutcome.Pass), failed = rooms.Count(r => r.Outcome == RoomOutcome.Fail);
            return new RoomResultList
            {
                Headline = HeadlineText(passed, failed, rooms.Count - passed - failed),
                CriteriaLine = CriteriaText(c, t),
                Assessments = rooms,
                Rows = rooms.OrderBy(r => r.Outcome == RoomOutcome.Fail ? 0 : r.Outcome == RoomOutcome.Pass ? 1 : 2)
                    .Select(r => rowOf[r]).ToList(),
                SuggestionLine = suggestedCount == 0 ? "" : suggestedCount == 1 ? "1 speaker is suggested and is not in the Revit model."
                    : suggestedCount.ToString(Inv) + " speakers are suggested and are not in the Revit model."
            };
        }

        static string HeadlineText(int passed, int failed, int notAssessed)
        {
            int judged = passed + failed;
            if (judged == 0) return "No room was assessed";
            string text = judged == 1 ? (failed == 1 ? "The room does not meet the criteria" : "The room meets the criteria")
                : failed == 0 ? $"All {judged} rooms meet the criteria"
                : failed == judged ? $"None of the {judged} rooms meets the criteria"
                : $"{failed} of {judged} rooms {(failed == 1 ? "does" : "do")} not meet the criteria";
            return notAssessed > 0 ? $"{text}, {notAssessed} not assessed" : text;
        }

        static string CriteriaText(ReportCriteria c, ReportText t)
        {
            List<CriterionTarget> targets = CriteriaEvaluator.Targets(c, t);
            if (targets.Count == 0) return "No criterion is switched on.";
            string text = string.Join(", ", targets.Select((x, i) =>
                (i == 0 ? x.ShortName : char.ToLowerInvariant(x.ShortName[0]) + x.ShortName.Substring(1)) + " " + x.Target));
            return text + (c.PointCoverage < 1.0 ? string.Format(Inv, ". The worst {0:0.#} % of the points are left out.", (1 - c.PointCoverage) * 100) : "");
        }

        static RoomResultRow Row(RoomAssessment a, ReportText t)
        {
            RoomStatistics r = a.Room;
            string speakers = r.SpeakerCount == 0 ? "no speakers" : r.SpeakerCount == 1 ? "1 speaker" : r.SpeakerCount.ToString(Inv) + " speakers";
            return new RoomResultRow
            {
                Name = PlanFigureBuilder.RoomDisplayName(r.Name),
                Facts = r.AreaM2 > 0 ? r.AreaM2.ToString("0", Inv) + " m² · " + speakers : speakers,
                Outcome = a.Outcome,
                OutcomeText = CriteriaEvaluator.OutcomeText(a.Outcome, t),
                Values = a.Results.Select(x => new RoomResultValue
                {
                    Text = x.ShortName + " " + x.Value + (x.Passed ? "" : ", needs " + x.Target),
                    Failed = !x.Passed,
                    Tip = $"{x.Name}: {x.Value}, target {x.Target}"
                }).ToList()
            };
        }
    }
}
