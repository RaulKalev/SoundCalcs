using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.UI.ViewModels;

namespace SoundCalcs.Report
{
    /// <summary>
    /// The report's table with a row for each room that does not need pages of its own: small rooms, and rooms that are
    /// not judged because they have no speakers. On a floor of offices and toilets those are most of the pages.
    /// </summary>
    public static class SmallRoomTable
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>A room whose floor area is known and at most <see cref="ReportOptions.SmallRoomMaxM2"/>.</summary>
        static bool IsSmall(RoomStatistics r, ReportOptions o) => r.AreaM2 > 0 && r.AreaM2 <= o.SmallRoomMaxM2 + 1e-9;

        /// <summary>
        /// Which of an area's rooms go in the table, by index. None when there is only one room: whoever calculates a
        /// single room wants to see it.
        /// </summary>
        public static HashSet<int> RoomsIn(IList<RoomStatistics> rooms, ReportOptions o, ReportCriteria c)
        {
            var list = new HashSet<int>();
            if (!o.SmallRoomsInTable || rooms.Count < 2) return list;
            for (int i = 0; i < rooms.Count; i++)
                if (IsSmall(rooms[i], o) || (c.SkipRoomsWithoutSpeakers && rooms[i].SpeakerCount == 0)) list.Add(i);
            return list;
        }

        /// <summary>What the rooms in the table have in common.</summary>
        public static string Title(AreaAnalysis a, ReportOptions o, ReportText t)
        {
            List<RoomStatistics> rooms = a.TableRooms.Select(i => a.Rooms[i]).ToList();
            return rooms.All(r => IsSmall(r, o)) ? t.SmallRooms : rooms.Any(r => IsSmall(r, o)) ? t.SmallRoomsAndNoSpeakers : t.RoomsWithoutSpeakers;
        }

        /// <summary>What to know before reading the table.</summary>
        public static string Intro(AreaAnalysis a, ReportOptions o, ReportText t)
        {
            var parts = new List<string>();
            if (a.TableRooms.Any(i => IsSmall(a.Rooms[i], o))) parts.Add(string.Format(Inv, t.SmallRoomsIntro, o.SmallRoomMaxM2));
            if (a.TableRooms.Any(i => a.Assessments[i].Outcome == RoomOutcome.Fail)) parts.Add(t.SmallRoomsRed);
            if (a.TableRooms.Any(i => a.Assessments[i].Outcome == RoomOutcome.NotAssessed && a.Rooms[i].SpeakerCount == 0)) parts.Add(t.SmallRoomsGrey);
            return string.Join(" ", parts);
        }

        public static TableBlock Build(AreaAnalysis a, ReportOptions o, ReportCriteria c, ReportText t)
        {
            List<CriterionTarget> targets = CriteriaEvaluator.Targets(c, t);
            // The average STI is a column of its own unless it is one of the requirements
            bool level = o.InTables(VisualizationMode.SPL_A);
            bool sti = o.InTables(VisualizationMode.STI) && targets.All(x => x.Kind != CriterionKind.StiMean);

            string mean = t.Mean.ToLowerInvariant();
            var table = new TableBlock { TextScale = 0.82f };
            void Column(string header, float weight, CellAlign align = CellAlign.Right) => table.Columns.Add(new TableColumn(header, weight, align));
            Column(t.Room, 2.45f, CellAlign.Left);
            Column(t.FloorArea, 1.1f);
            Column(t.CeilingShort, 1.05f);
            Column(t.Speakers, 1f);
            Column(t.NoiseShort, 0.85f);
            Column(t.Rt60Short, 1.05f);
            if (level) Column("dBA " + mean, 1.1f);
            if (sti) Column("STI " + mean, 1.1f);
            // The head breaks between the name and the limit, not inside the limit
            foreach (CriterionTarget x in targets) Column(x.ShortName + " " + x.Target.Replace(' ', '\u00A0'), 1.15f);
            Column(t.Result, 2.15f, CellAlign.Left);

            // Rooms that are not judged show the same values, only without a verdict
            ReportCriteria all = c.Clone();
            all.SkipRoomsWithoutSpeakers = false;
            foreach (int i in a.TableRooms.OrderBy(i => i))
            {
                RoomStatistics r = a.Rooms[i];
                RoomOutcome outcome = a.Assessments[i].Outcome;
                bool judged = outcome != RoomOutcome.NotAssessed;
                List<CriterionResult> results = judged ? a.Assessments[i].Results : CriteriaEvaluator.Assess(r, a.Area.Output, all, t).Results;
                var cells = new List<string>();
                var status = new List<CellStatus>();
                void Cell(string text, CellStatus s = CellStatus.None) { cells.Add(text); status.Add(s); }
                CellStatus plain = judged ? CellStatus.None : CellStatus.Muted;

                Cell(PlanFigureBuilder.RoomDisplayName(r.Name, t));
                Cell(r.AreaM2 > 0 ? r.AreaM2.ToString(r.AreaM2 < 1000 ? "0.0" : "0", Inv) : "–");
                Cell(r.CeilingHeightM.ToString("0.0#", Inv) + (IsAssumed(r) ? "*" : ""));
                Cell(r.SpeakerCount.ToString(Inv));
                Cell(r.BackgroundDbA.ToString("0", Inv));
                Cell(r.Rt60ByBand[2].ToString("0.00", Inv));
                if (level) Cell(ReportText.Format(VisualizationMode.SPL_A, r[VisualizationMode.SPL_A].Mean), plain);
                if (sti) Cell(ReportText.Format(VisualizationMode.STI, r[VisualizationMode.STI].Mean), plain);
                foreach (CriterionTarget x in targets)
                {
                    CriterionResult result = results.FirstOrDefault(y => y.Kind == x.Kind);
                    bool isSti = x.Kind == CriterionKind.StiMin || x.Kind == CriterionKind.StiMean;
                    Cell(result == null ? "–" : result.Number.ToString(isSti ? "0.00" : "0.0", Inv),
                        judged && result != null && !result.Passed ? CellStatus.Fail : plain);
                }
                Cell(CriteriaEvaluator.OutcomeText(outcome, t), CriteriaEvaluator.OutcomeStatus(outcome));
                table.AddRow(cells.ToArray()).Status = status.ToArray();
            }
            return table;
        }

        /// <summary>The line under the table, empty when there is nothing to explain.</summary>
        public static string Footnote(AreaAnalysis a, ReportText t) =>
            a.TableRooms.Any(i => IsAssumed(a.Rooms[i])) ? "* " + t.CeilingAssumedNote : "";

        static bool IsAssumed(RoomStatistics r) => r.CeilingSource == CeilingHeightSource.Assumed;
    }
}
