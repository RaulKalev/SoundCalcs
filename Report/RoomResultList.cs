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

        /// <summary>Null without results, or when the job's inputs are gone (speakers and noise would be unknown).</summary>
        public static RoomResultList Build(AcousticJobInput input, AcousticJobOutput output, ReportCriteria criteria)
        {
            if (input == null || output?.Results == null || output.Results.Count == 0) return null;
            var t = new ReportText(ReportLanguage.English);
            ReportCriteria c = criteria ?? new ReportCriteria();
            List<RoomAssessment> rooms = CriteriaEvaluator.AssessRooms(input, output, c, t);
            int passed = rooms.Count(r => r.Outcome == RoomOutcome.Pass), failed = rooms.Count(r => r.Outcome == RoomOutcome.Fail);
            return new RoomResultList
            {
                Headline = HeadlineText(passed, failed, rooms.Count - passed - failed),
                CriteriaLine = CriteriaText(c, t),
                Assessments = rooms,
                Rows = rooms.OrderBy(r => r.Outcome == RoomOutcome.Fail ? 0 : r.Outcome == RoomOutcome.Pass ? 1 : 2)
                    .Select(r => Row(r, t)).ToList()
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
