using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.IO;
using SoundCalcs.Report;
using SoundCalcs.Visualization;

namespace SoundCalcs.UI.ViewModels
{
    /// <summary>One choice of "Compare with": an area with results, or none (empty id).</summary>
    public class CompareOption
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public override string ToString() => Name;
    }

    /// <summary>The Results page's comparison: this area's results next to another area's, usually the one it was copied from.</summary>
    public partial class MainViewModel
    {
        private string _compareAreaId = "";     // the area's own choice (AnalysisArea.CompareAreaId)
        private PlanView _planView = PlanView.ThisArea;
        private AreaComparison _comparison;
        private (AcousticJobOutput Output, string OtherJobId, string Name, string OtherName) _comparedFor;   // what it was made from
        private bool _updatingCompareOptions;

        /// <summary>"None", then every other area of the project that has results.</summary>
        public ObservableCollection<CompareOption> CompareOptions { get; } = new ObservableCollection<CompareOption>();

        /// <summary>False until another area is calculated: then the page says how to get something to compare with.</summary>
        public bool HasCompareOptions => CompareOptions.Count > 1;

        public CompareOption SelectedCompareOption
        {
            get => CompareOptions.FirstOrDefault(o => o.Id == _compareAreaId) ?? CompareOptions.FirstOrDefault();
            set
            {
                if (value == null || _updatingCompareOptions || value.Id == SelectedCompareOption?.Id) return;
                _compareAreaId = value.Id;
                RefreshComparison();
                // Picking an area asks what changed, so the plan answers it; the segments lead back
                _planView = _comparison == null ? PlanView.ThisArea : _comparison.HasCommonPoints ? PlanView.Difference : PlanView.SideBySide;
                NotifyPlanView();
                ShowPicture();
                ScheduleSave();
            }
        }

        /// <summary>This area against the chosen one; null when nothing is chosen or there is nothing to compare.</summary>
        public AreaComparison Comparison => _comparison;
        public bool HasComparison => _comparison != null;

        private bool _isCompareOpen;
        /// <summary>Whether the comparison is open on the Results page. It opens by itself when there is one to read.</summary>
        public bool IsCompareOpen
        {
            get => _isCompareOpen;
            set { if (_isCompareOpen != value) { _isCompareOpen = value; OnPropertyChanged(nameof(IsCompareOpen)); } }
        }

        /// <summary>What the closed row says.</summary>
        public string CompareFoldText => _comparison != null ? "With " + _comparison.OtherName
            : HasCompareOptions ? "Choose an area" : "Copy this area to try one";

        /// <summary>What to keep in mind when reading the comparison.</summary>
        public List<string> CompareNotes { get; private set; } = new List<string>();

        /// <summary>The difference of the quantity on the plan, over all points.</summary>
        public string DifferenceAverage => _comparison == null ? ""
            : HeatmapMath.QuantityName(_selectedVisualizationMode) + ": " + LowerFirst(_comparison.DifferenceSummary(_selectedVisualizationMode).Average);
        public string DifferenceShares => _comparison?.DifferenceSummary(_selectedVisualizationMode).Shares ?? "";

        private static string LowerFirst(string s) => s.Length > 0 ? char.ToLowerInvariant(s[0]) + s.Substring(1) : s;

        // ---- What the plan shows ----

        /// <summary>The plan's view as far as the comparison allows it (the viewer binds to this).</summary>
        public PlanView CompareView =>
            _comparison == null || (_planView == PlanView.Difference && !CanShowDifference) ? PlanView.ThisArea : _planView;

        public bool CanShowDifference => _comparison != null && _comparison.HasCommonPoints;

        public bool ShowThisArea
        {
            get => CompareView == PlanView.ThisArea;
            set { if (value) SetPlanView(PlanView.ThisArea); }
        }

        public bool ShowSideBySide
        {
            get => CompareView == PlanView.SideBySide;
            set { if (value) SetPlanView(PlanView.SideBySide); }
        }

        public bool ShowDifference
        {
            get => CompareView == PlanView.Difference;
            set { if (value) SetPlanView(PlanView.Difference); }
        }

        private void SetPlanView(PlanView view)
        {
            if (_planView == view) return;
            _planView = view;
            NotifyPlanView();
            ShowPicture();
        }

        private void NotifyPlanView()
        {
            OnPropertyChanged(nameof(CompareView));
            OnPropertyChanged(nameof(CanShowDifference));
            OnPropertyChanged(nameof(ShowThisArea));
            OnPropertyChanged(nameof(ShowSideBySide));
            OnPropertyChanged(nameof(ShowDifference));
            OnPropertyChanged(nameof(ComparePlanHint));
        }

        /// <summary>How to read what the plan shows.</summary>
        public string ComparePlanHint
        {
            get
            {
                if (_comparison == null) return "";
                switch (CompareView)
                {
                    case PlanView.SideBySide: return "Both layouts in the same colours. They move and zoom together.";
                    case PlanView.Difference:
                        return "Teal: higher here, orange: lower." + (_comparison.Changes.Moved.Count + _comparison.Changes.Removed.Count > 0
                            ? $" Rings: where speakers stood in “{_comparison.OtherName}”." : "");
                    default: return "This area's own heatmap";
                }
            }
        }

        // ---- Keeping it up to date ----

        /// <summary>
        /// Brings the choices and the comparison in step with the project: after a run, another area shown, an area renamed
        /// or deleted. Compares again only when something it depends on changed.
        /// </summary>
        /// <param name="criteriaChanged">Judge the rooms again although the results are the same.</param>
        /// <returns>Whether it compared again; what the plan shows can be another picture then (<see cref="ShowPicture"/>).</returns>
        private bool RefreshComparison(bool criteriaChanged = false)
        {
            if (_project == null) return false;
            AnalysisArea active = _project.ActiveArea;
            List<AnalysisArea> others = _project.Areas.Where(a => a.Id != active.Id && JobSerializer.Exists(a.LastJobId)).ToList();
            UpdateCompareOptions(others);

            AnalysisArea other = others.FirstOrDefault(a => a.Id == _compareAreaId);
            var wanted = (_lastOutput, other?.LastJobId, active.Name, other?.Name);
            bool again = criteriaChanged || !wanted.Equals(_comparedFor), compared = _comparison != null;
            if (again)
            {
                _comparedFor = wanted;
                _comparison = null;
                if (other != null && HasResults && _lastInput != null)
                    try
                    {
                        var (input, output) = LoadJob(other.LastJobId);
                        _comparison = AreaComparison.Build(active.Name, _lastInput, _lastOutput, other.Name, input, output, _project.Criteria);
                    }
                    catch (Exception ex)
                    {
                        FileLogger.Log($"'{active.Name}' could not be compared with '{other.Name}': {ex}");
                    }
                OnPropertyChanged(nameof(Comparison));
                OnPropertyChanged(nameof(HasComparison));
                if (_comparison != null) IsCompareOpen = true;
                NotifyDifference();
                NotifyPlanView();
            }

            OnPropertyChanged(nameof(CompareFoldText));

            var notes = new List<string>();
            if (_comparison != null)
            {
                if (other.ResultStatus == AreaResultStatus.Outdated)
                    notes.Add($"“{other.Name}” has changed since it was calculated. It is compared as it was then.");
                notes.AddRange(_comparison.Notes);
            }
            if (!notes.SequenceEqual(CompareNotes))
            {
                CompareNotes = notes;
                OnPropertyChanged(nameof(CompareNotes));
            }
            return again && (compared || _comparison != null);
        }

        private void NotifyDifference()
        {
            OnPropertyChanged(nameof(DifferenceAverage));
            OnPropertyChanged(nameof(DifferenceShares));
        }

        private void UpdateCompareOptions(List<AnalysisArea> others)
        {
            var wanted = new List<CompareOption> { new CompareOption { Name = "None" } };
            wanted.AddRange(others.Select(a => new CompareOption { Id = a.Id, Name = a.Name }));
            if (!wanted.Select(o => (o.Id, o.Name)).SequenceEqual(CompareOptions.Select(o => (o.Id, o.Name))))
            {
                // The list box clears its selection with the list; that is not a choice
                _updatingCompareOptions = true;
                CompareOptions.Clear();
                foreach (CompareOption o in wanted) CompareOptions.Add(o);
                _updatingCompareOptions = false;
                OnPropertyChanged(nameof(HasCompareOptions));
            }
            OnPropertyChanged(nameof(SelectedCompareOption));
        }

        // The last two jobs read: going back and forth between a layout and its copy reads each only once
        private readonly List<(string Id, AcousticJobInput Input, AcousticJobOutput Output)> _jobCache =
            new List<(string, AcousticJobInput, AcousticJobOutput)>();

        /// <summary>A job's input and output, (null, null) when its files are gone.</summary>
        private (AcousticJobInput Input, AcousticJobOutput Output) LoadJob(string jobId)
        {
            int k = _jobCache.FindIndex(j => j.Id == jobId);
            var job = k >= 0 ? _jobCache[k] : default;
            if (k >= 0) _jobCache.RemoveAt(k);
            else
            {
                var (input, output) = JobSerializer.TryLoad(jobId);
                if (output == null) return (null, null);
                job = (jobId, input, output);
            }
            _jobCache.Insert(0, job);
            if (_jobCache.Count > 2) _jobCache.RemoveAt(2);
            return (job.Input, job.Output);
        }
    }
}
