using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.UI.ViewModels;
using SoundCalcs.Visualization;

namespace SoundCalcs.Report
{
    public enum RoomOutcome
    {
        Pass,
        Fail,
        NotAssessed
    }

    public enum CriterionKind { StiMin, StiMean, SplSpread, SplMinA, SignalToNoise }

    /// <summary>One criterion applied to one room.</summary>
    public class CriterionResult
    {
        public CriterionKind Kind { get; set; }
        public string Name { get; set; } = "";

        /// <summary>The name in two words, for lists where the full one does not fit.</summary>
        public string ShortName { get; set; } = "";
        public string Target { get; set; } = "";
        public string Value { get; set; } = "";
        public bool Passed { get; set; }

        // For comparing two calculations (AreaComparison)

        /// <summary><see cref="Value"/> as a number.</summary>
        public double Number { get; set; }

        /// <summary><see cref="Target"/> as a number.</summary>
        public double Limit { get; set; }
        public bool LowerIsBetter { get; set; }

        /// <summary>The smallest change of <see cref="Number"/> that counts as one.</summary>
        public double NoticeableStep { get; set; } = CriteriaEvaluator.LevelStepDb;

        /// <summary>
        /// Whether going past the target brings nothing more: a level has to be high enough, and louder still is not
        /// better.
        /// </summary>
        public bool TargetIsEnough { get; set; }
    }

    public class RoomAssessment
    {
        public RoomStatistics Room { get; set; }
        public RoomOutcome Outcome { get; set; } = RoomOutcome.NotAssessed;
        public List<CriterionResult> Results { get; set; } = new List<CriterionResult>();
    }

    /// <summary>A criterion that is switched on, and its limit.</summary>
    public class CriterionTarget
    {
        public CriterionKind Kind { get; set; }
        public double Limit { get; set; }
        public string Name { get; set; } = "";
        public string ShortName { get; set; } = "";
        public string Target { get; set; } = "";
    }

    /// <summary>Judges rooms against <see cref="ReportCriteria"/>. Revit-free.</summary>
    public static class CriteriaEvaluator
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>
        /// Smallest changes that count when two calculations are compared: about what a listener can notice, and well
        /// above what moving a grid point changes.
        /// </summary>
        public const double StiStep = 0.03, LevelStepDb = 1.0;

        static string StiMinTarget(ReportCriteria c) => "≥ " + c.StiMin.ToString("0.00", Inv);
        static string StiMeanTarget(ReportCriteria c) => "≥ " + c.StiMeanMin.ToString("0.00", Inv);
        static string SplSpreadTarget(ReportCriteria c) => "≤ " + c.SplSpreadMaxDb.ToString("0.#", Inv) + " dB";
        static string SplMinATarget(ReportCriteria c) => "≥ " + c.SplMinDbA.ToString("0.#", Inv) + " dBA";
        static string SnrTarget(ReportCriteria c) => "≥ " + c.SignalToNoiseMinDb.ToString("0.#", Inv) + " dB";

        /// <summary>The criteria that are switched on, in the order rooms are judged by them.</summary>
        public static List<CriterionTarget> Targets(ReportCriteria c, ReportText t)
        {
            var list = new List<CriterionTarget>();
            void Add(bool on, CriterionKind kind, double limit, string name, string shortName, string target)
            {
                if (on) list.Add(new CriterionTarget { Kind = kind, Limit = limit, Name = name, ShortName = shortName, Target = target });
            }
            Add(c.CheckStiMin, CriterionKind.StiMin, c.StiMin, t.CritStiMin, t.ShortStiMin, StiMinTarget(c));
            Add(c.CheckStiMean, CriterionKind.StiMean, c.StiMeanMin, t.CritStiMean, t.ShortStiMean, StiMeanTarget(c));
            Add(c.CheckSplSpread, CriterionKind.SplSpread, c.SplSpreadMaxDb, t.CritSplSpread, t.ShortSplSpread, SplSpreadTarget(c));
            Add(c.CheckSplMinA, CriterionKind.SplMinA, c.SplMinDbA, t.CritSplMinA, t.ShortSplMinA, SplMinATarget(c));
            Add(c.CheckSignalToNoise, CriterionKind.SignalToNoise, c.SignalToNoiseMinDb, t.CritSnr, t.ShortSnr, SnrTarget(c));
            return list;
        }

        /// <summary>Every room of a job with its result, in the job's room order (the report and the Results page).</summary>
        public static List<RoomAssessment> AssessRooms(AcousticJobInput input, AcousticJobOutput output, ReportCriteria c, ReportText t) =>
            RoomStatisticsCalculator.Compute(input, output, t.OutsideRooms).Select(room => Assess(room, output, c, t)).ToList();

        public static RoomAssessment Assess(RoomStatistics room, AcousticJobOutput output, ReportCriteria c, ReportText t)
        {
            var a = new RoomAssessment { Room = room };
            if (room.ReceiverCount == 0 || (c.SkipRoomsWithoutSpeakers && room.SpeakerCount == 0))
                return a;

            // Point criteria use the value that the required share of points reaches (the minimum at 100 %)
            double coverage = Math.Max(0.5, Math.Min(1.0, c.PointCoverage));
            double q = 1.0 - coverage;
            double[] Sorted(VisualizationMode m)
            {
                double[] v = room.ResultIndices.Select(i => HeatmapMath.GetValue(output.Results[i], m)).ToArray();
                Array.Sort(v);
                return v;
            }
            string covNote = coverage < 1.0 ? string.Format(Inv, " (P{0:0})", q * 100) : "";

            if (c.CheckStiMin)
            {
                double v = RoomStatisticsCalculator.Percentile(Sorted(VisualizationMode.STI), q);
                a.Results.Add(new CriterionResult
                {
                    Kind = CriterionKind.StiMin, Limit = c.StiMin, Name = t.CritStiMin, ShortName = t.ShortStiMin, Target = StiMinTarget(c),
                    Value = v.ToString("0.00", Inv) + covNote, Passed = v >= c.StiMin - 1e-9,
                    Number = v, NoticeableStep = StiStep
                });
            }
            if (c.CheckStiMean)
            {
                double v = room[VisualizationMode.STI].Mean;
                a.Results.Add(new CriterionResult
                {
                    Kind = CriterionKind.StiMean, Limit = c.StiMeanMin, Name = t.CritStiMean, ShortName = t.ShortStiMean, Target = StiMeanTarget(c),
                    Value = v.ToString("0.00", Inv), Passed = v >= c.StiMeanMin - 1e-9,
                    Number = v, NoticeableStep = StiStep
                });
            }
            if (c.CheckSplSpread)
            {
                double[] spl = Sorted(VisualizationMode.SPL);
                double lo = RoomStatisticsCalculator.Percentile(spl, q / 2), hi = RoomStatisticsCalculator.Percentile(spl, 1 - q / 2);
                double v = hi - lo;
                a.Results.Add(new CriterionResult
                {
                    Kind = CriterionKind.SplSpread, Limit = c.SplSpreadMaxDb, Name = t.CritSplSpread, ShortName = t.ShortSplSpread, Target = SplSpreadTarget(c),
                    Value = v.ToString("0.0", Inv) + " dB", Passed = v <= c.SplSpreadMaxDb + 1e-9,
                    Number = v, LowerIsBetter = true
                });
            }
            if (c.CheckSplMinA || c.CheckSignalToNoise)
            {
                double v = RoomStatisticsCalculator.Percentile(Sorted(VisualizationMode.SPL_A), q);
                if (c.CheckSplMinA)
                    a.Results.Add(new CriterionResult
                    {
                        Kind = CriterionKind.SplMinA, Limit = c.SplMinDbA, Name = t.CritSplMinA, ShortName = t.ShortSplMinA, Target = SplMinATarget(c),
                        Value = v.ToString("0.0", Inv) + " dBA" + covNote, Passed = v >= c.SplMinDbA - 1e-9,
                        Number = v, TargetIsEnough = true
                    });
                if (c.CheckSignalToNoise && !double.IsNaN(room.BackgroundDbA))
                {
                    double snr = v - room.BackgroundDbA;
                    a.Results.Add(new CriterionResult
                    {
                        Kind = CriterionKind.SignalToNoise, Limit = c.SignalToNoiseMinDb, Name = t.CritSnr, ShortName = t.ShortSnr, Target = SnrTarget(c),
                        Value = snr.ToString("0.0", Inv) + " dB" + covNote, Passed = snr >= c.SignalToNoiseMinDb - 1e-9,
                        Number = snr, TargetIsEnough = true
                    });
                }
            }

            a.Outcome = a.Results.Count == 0 ? RoomOutcome.NotAssessed
                : a.Results.All(r => r.Passed) ? RoomOutcome.Pass : RoomOutcome.Fail;
            return a;
        }

        /// <summary>
        /// How far a point is above the limits that every point has to meet (STI, level, level over noise): 0 is on the
        /// limit, below 0 misses one. The smallest of them, in steps of 0.05 STI and 3 dB, and at most 1. Variation and
        /// the average are of the room as a whole, so no point misses them.
        /// </summary>
        public static double Margin(ReceiverResult r, RoomStatistics room, ReportCriteria c)
        {
            double m = 1;
            if (c.CheckStiMin) m = Math.Min(m, (r.Sti - c.StiMin) / 0.05);
            if (c.CheckSplMinA) m = Math.Min(m, (r.SplDbA - c.SplMinDbA) / 3);
            if (c.CheckSignalToNoise && !double.IsNaN(room.BackgroundDbA)) m = Math.Min(m, (r.SplDbA - room.BackgroundDbA - c.SignalToNoiseMinDb) / 3);
            return m;
        }

        public static string OutcomeText(RoomOutcome o, ReportText t) =>
            o == RoomOutcome.Pass ? t.Pass : o == RoomOutcome.Fail ? t.Fail : t.NotAssessed;

        public static CellStatus OutcomeStatus(RoomOutcome o) =>
            o == RoomOutcome.Pass ? CellStatus.Pass : o == RoomOutcome.Fail ? CellStatus.Fail : CellStatus.Muted;
    }
}
