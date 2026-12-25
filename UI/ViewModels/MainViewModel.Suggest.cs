using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SoundCalcs.Compute;
using SoundCalcs.Domain;
using SoundCalcs.UI.Language;
using SoundCalcs.IO;

namespace SoundCalcs.UI.ViewModels
{
    /// <summary>"Suggest a speaker layout": finds one in the background and shows it as a new area with its results.</summary>
    public partial class MainViewModel
    {
        private LayoutOptionsViewModel _layoutOptions;
        public LayoutOptionsViewModel LayoutOptions => _layoutOptions ?? (_layoutOptions = new LayoutOptionsViewModel(() =>
        {
            ScheduleSave();
            RefreshRoomResults();
        }));

        /// <summary>A suggested layout has been made and is shown: the window goes to Results.</summary>
        public event Action LayoutSuggested;

        private CancellationTokenSource _suggestCancel;

        private void RefreshLayoutOptions()
        {
            if (_loading) return;
            foreach (SpeakerGroupViewModel g in SpeakerGroups) g.GetMapping();
            LayoutOptions.Update(RoomRows, SpeakerGroups.Select(g => g.GetGroup()), SpeakerLibraryEntries, _project?.Criteria, _selectedRoom);
        }

        public void SuggestLayout()
        {
            if (_project == null || !CanStartLongRun) return;
            UpdateRoomRows();   // walls edited a moment ago
            RefreshPreflightItems();
            string blocked = LayoutOptions.BlockedReason ?? (InvalidFieldCount > 0 ? "Some values on the Room page are not valid." : null);
            if (blocked != null) { SayProblem(blocked); return; }

            _saveTimer.Stop();
            SaveSettingsCore();
            AnalysisArea source = _project.ActiveArea;
            LayoutRequest request = LayoutOptions.Request(source.DeepCopy(), _project.SuggestedAreaName(source.Name, UiText.T("suggested")));
            CurrentProject(out string projectKey, out string projectName);
            FileLogger.Log($"SuggestLayout: {request.RoomPoints.Count} room(s) of '{source.Name}' with '{request.Speaker.TypeKey}', " +
                $"{request.Speaker.Mapping.OnAxisSplDb:F1} dB at 1 m, level >= {request.Criteria.SplMinDbA} dBA, STI >= {request.Criteria.StiMin}");

            _runIsAutomatic = _runIsSuperseded = false;
            IsRunning = true;
            Progress = 0;
            StatusMessage = "Finding a speaker layout...";
            _suggestCancel = new CancellationTokenSource();
            CancellationToken token = _suggestCancel.Token;
            IProgress<double> progress = ProgressOnPage("Finding a speaker layout...");
            var dispatcher = _uiDispatcher ?? System.Windows.Threading.Dispatcher.CurrentDispatcher;
            Task.Run(() =>
            {
                LayoutSuggestion suggestion = null;
                string problem = null;
                bool stopped = false;
                var time = Stopwatch.StartNew();
                try
                {
                    suggestion = LayoutSuggester.Suggest(request, token, progress);
                    suggestion.Input.JobId = suggestion.Output.JobId = JobSerializer.NewJobId();
                    suggestion.Input.ProjectKey = suggestion.Output.ProjectKey = projectKey;
                    suggestion.Input.ProjectName = projectName;
                    suggestion.Output.ComputeTimeSeconds = time.Elapsed.TotalSeconds;
                    JobSerializer.SaveInput(suggestion.Input);
                    JobSerializer.SaveOutput(suggestion.Output);
                }
                catch (OperationCanceledException) { stopped = true; }
                catch (Exception ex)
                {
                    FileLogger.Log($"SuggestLayout failed: {ex}");
                    problem = $"No layout could be suggested: {ex.Message}";
                }
                dispatcher.BeginInvoke(new Action(() => ShowSuggestion(problem == null && !stopped ? suggestion : null, problem, source.Id, projectKey, projectName)));
            });
        }

        private void ShowSuggestion(LayoutSuggestion suggestion, string problem, string sourceId, string projectKey, string projectName)
        {
            IsRunning = false;
            _suggestCancel = null;
            if (suggestion == null)
            {
                Progress = 0;
                if (problem != null) SayProblem(problem);
                else StatusMessage = "Stopped. Nothing was changed.";
                RunAutomaticallySoon();      // what changed meanwhile
                return;
            }
            AnalysisArea area = suggestion.Area, source = _project?.Find(sourceId);
            if (source == null)
            {
                SayProblem("The layout was not kept: its area is no longer open.");
                return;
            }

            area.LastJobId = suggestion.Output.JobId;
            area.LastRunUtc = suggestion.Output.Timestamp;
            area.LastRunQuality = suggestion.Output.Quality;
            if (string.IsNullOrEmpty(area.SpeakersProjectKey)) { area.SpeakersProjectKey = projectKey; area.SpeakersProjectName = projectName; }
            _project.Areas.Insert(_project.Areas.IndexOf(source) + 1, area);
            SwitchArea(area.Id);
            // As the pages hold the area now (the rooms' settings are listed anew): what a later change is compared with
            SaveSettingsCore();
            area.ResultFingerprint = AreaFingerprint.Compute(area);
            ProjectStore.Save(_project);
            RefreshAreaItems();

            int met = area.SuggestedRooms.Count(r => r.Met), all = area.SuggestedRooms.Count;
            FileLogger.Log("SuggestLayout: " + string.Join("; ", area.SuggestedRooms.Select(r => $"{r.SpeakerCount} ({r.Layout}) {(r.Met ? "met" : "not met")} {r.Note}")));
            StatusMessage = $"Layout suggested in '{area.Name}': {PageSummaries.Count(area.SuggestedRooms.Sum(r => r.SpeakerCount), "speaker")}, " +
                (all == 1 ? (met == 1 ? "the room meets the targets." : "the room does not meet the targets yet.") : $"{met} of {all} rooms meet the targets.");
            LayoutSuggested?.Invoke();
        }
    }
}
