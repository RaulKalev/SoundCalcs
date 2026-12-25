using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SoundCalcs.Domain;
using SoundCalcs.IO;
using SoundCalcs.Revit;

namespace SoundCalcs.UI.ViewModels
{
    // The two things SoundCalcs can do by itself: follow the speakers of the model, and calculate again after a change.
    public partial class MainViewModel
    {
        // Revit reports every step of a change apart, and nudging a speaker is many steps: wait until it is quiet
        private static readonly TimeSpan QuietModel = TimeSpan.FromMilliseconds(600), LongestQuiet = TimeSpan.FromSeconds(10), QuietInputs = TimeSpan.FromMilliseconds(800);

        private ModelWatcher _watcher;
        private DispatcherTimer _followTimer, _automaticTimer;
        private TimeSpan _followTook;
        private bool _followPending, _followQueued, _closed;

        // Speakers the model lost while it was followed: undoing the deletion in Revit brings them back
        private readonly HashSet<int> _lostSpeakers = new HashSet<int>();

        /// <summary>A message about what SoundCalcs did by itself. It does not take away the Undo of what the user did just before, nor a problem still to be read.</summary>
        private void SayByItself(string text)
        {
            if (!CanUndo && Problem == "") StatusMessage = text;
        }

        /// <summary>A message of the calculation going on, whoever started it.</summary>
        private void SayOfRun(string text)
        {
            if (!_runIsAutomatic) { StatusMessage = text; return; }
            if (Problem == _automaticProblem) Problem = "";
            SayByItself(text);
        }

        private string _automaticProblem = "";

        /// <summary>Why the run could not start or failed. The next automatic run takes away what an automatic run said.</summary>
        private void SayProblemOfRun(string text)
        {
            if (!_runIsAutomatic) { SayProblem(text); return; }
            _automaticProblem = text;
            Problem = text;
        }

        /// <summary><paramref name="hint"/> to calculate again after a change, unless that happens by itself.</summary>
        private string UnlessAutomatic(string hint) => CalculatesAutomatically ? "" : " " + hint;

        /// <summary>Call in Revit's API context.</summary>
        private void StartAutomatic()
        {
            _followTimer = new DispatcherTimer();
            _followTimer.Tick += (s, e) => { _followTimer.Stop(); FollowModel(); };
            _automaticTimer = new DispatcherTimer { Interval = QuietInputs };
            _automaticTimer.Tick += (s, e) => { _automaticTimer.Stop(); RunAutomatically(); };
            _watcher = new ModelWatcher(_uiApp.Application, WatchedInModel, FollowModelSoon);
            FollowModelSoon();
            RunAutomaticallySoon();
        }

        /// <summary>The window has closed: nothing happens by itself any more, and a run that started so is ended.</summary>
        public void Close()
        {
            _closed = true;
            _followTimer.Stop();
            _automaticTimer.Stop();
            SupersedeRun();
            _dispatcher.Enqueue(_ => { _watcher.Stop(); _placedWatcher?.Stop(); });
        }

        /// <summary>The area's project is the active document again: what waited for it goes on.</summary>
        private void ResumeAutomatic()
        {
            if (_followPending) FollowModelSoon();
            RunAutomaticallySoon();
        }

        // ---- Speakers of the model ----

        /// <summary>Whether the speaker list follows the model by itself, in every project on this computer.</summary>
        public bool FollowsSpeakers
        {
            get => _userSettings.FollowSpeakers;
            set
            {
                if (_userSettings.FollowSpeakers == value) return;
                _userSettings.FollowSpeakers = value;
                OnPropertyChanged(nameof(FollowsSpeakers));
                ScheduleSave();
                FollowModelSoon();
            }
        }

        private ModelInterest WatchedInModel()
        {
            if (_closed || !FollowsSpeakers) return null;
            var ids = new HashSet<int>(_pickedSpeakerIds.Concat(_lostSpeakers));
            return ids.Count == 0 ? null
                : new ModelInterest { Document = _projectDocument, ElementIds = ids, Category = RevitDataCollector.ParseCategory(SpeakerCategoryName) };
        }

        private void FollowModelSoon()
        {
            if (_closed || !FollowsSpeakers || _followTimer == null) return;
            _followPending = true;
            _followTimer.Stop();
            // In a model that is slow to read, Revit gets most of the time
            TimeSpan quiet = TimeSpan.FromTicks(_followTook.Ticks * 4);
            _followTimer.Interval = quiet < QuietModel ? QuietModel : quiet > LongestQuiet ? LongestQuiet : quiet;
            _followTimer.Start();
        }

        private void FollowModel()
        {
            if (_closed || !FollowsSpeakers || _followQueued) return;
            if (!CanEditAreas) { FollowModelSoon(); return; }       // the calculation going on uses the list as it is
            _followQueued = true;
            _dispatcher.Enqueue(app =>
            {
                _followQueued = false;
                var watch = Stopwatch.StartNew();
                try { FollowModel(app); }
                finally { _followTook = watch.Elapsed; }
            });
        }

        /// <summary>
        /// Brings the shown area's speakers in step with the model. The list is touched only when something is different, and then
        /// row by row, so an edit going on in the window and the plan's zoom are not disturbed.
        /// </summary>
        private void FollowModel(UIApplication app)
        {
            if (_closed || !FollowsSpeakers) return;
            Document doc = app.ActiveUIDocument?.Document;
            if (doc == null || !doc.Equals(_projectDocument)) return;          // still pending: goes on when the project is active again
            if (!CanEditAreas) { FollowModelSoon(); return; }
            _followPending = false;
            List<int> listed = _pickedSpeakerIds.ToList(), wanted = listed.Union(_lostSpeakers).ToList();
            if (wanted.Count == 0 || !FromCurrentProject(_speakersProjectKey, _speakersProjectName, "speaker list", out _)) return;

            foreach (SpeakerGroupViewModel g in SpeakerGroups) g.GetMapping();   // stamps the type key on the mapping
            List<SpeakerTypeGroup> current = SpeakerGroups.Select(g => g.GetGroup()).ToList();
            List<SpeakerInstance> fresh = new RevitDataCollector(doc).CollectSpeakersById(wanted, AbLineParameterName);
            SpeakerSyncResult result = ModelSync.MergeSpeakers(current, fresh, wanted, _savedMappings, _unsavedAims, SpeakerLibraryEntries);
            if (ModelSync.SameSpeakers(current, result.Groups)) return;

            UpdateSpeakerGroups(result.Groups);
            List<int> gone = result.MissingIds.Intersect(listed).ToList();
            _lostSpeakers.UnionWith(gone);
            _lostSpeakers.ExceptWith(_pickedSpeakerIds);
            _saveTimer.Stop();
            SaveSettingsCore();
            RefreshPreflight();

            var parts = new List<string>();
            if (result.Moved > 0) parts.Add(PageSummaries.Count(result.Moved, "speaker") + " moved");
            if (result.Retyped > 0) parts.Add($"{result.Retyped} changed type");
            if (gone.Count > 0) parts.Add($"{gone.Count} deleted (removed)");
            if (result.Added > 0) parts.Add($"{result.Added} back in the model");
            if (parts.Count == 0) parts.Add("speaker direction or data changed");
            string text = string.Join(", ", parts);
            FileLogger.Log("Followed the model: " + text + (gone.Count > 0 ? $"; missing ids {string.Join(",", gone)}" : ""));
            SayByItself($"Updated from the model: {text}." + FamilyDataNote(result) +
                (HasResults && !IsActiveAreaCurrent ? UnlessAutomatic("Calculate again to update the results.") : ""));
        }

        /// <summary>Brings the speaker list to <paramref name="groups"/>; the row of a type that stays is kept.</summary>
        private void UpdateSpeakerGroups(List<SpeakerTypeGroup> groups)
        {
            RememberMappings();
            foreach (SpeakerGroupViewModel row in SpeakerGroups.Where(r => groups.All(g => g.TypeKey != r.TypeKey)).ToList()) SpeakerGroups.Remove(row);
            for (int i = 0; i < groups.Count; i++)
            {
                SpeakerGroupViewModel row = SpeakerGroups.FirstOrDefault(r => r.TypeKey == groups[i].TypeKey);
                if (row != null) row.Update(groups[i]);
                else SpeakerGroups.Insert(Math.Min(i, SpeakerGroups.Count), new SpeakerGroupViewModel(groups[i]));
            }
            _pickedSpeakerIds.Clear();
            foreach (SpeakerInstance s in groups.SelectMany(g => g.Instances).Where(s => !s.IsSuggested)) _pickedSpeakerIds.Add(s.ElementId);
            OnPropertyChanged(nameof(PickedSpeakerSummary));
        }

        // ---- Calculation ----

        private readonly AutomaticRuns _automaticRuns = new AutomaticRuns();
        private bool _runIsAutomatic, _runIsSuperseded;

        // Jobs of automatic runs that newer ones replace, by area: their files are not kept
        private readonly Dictionary<string, List<string>> _automaticJobs = new Dictionary<string, List<string>>();

        /// <summary>Whether the shown area is calculated by itself when its results do not match its inputs, in every project on this computer.</summary>
        public bool CalculatesAutomatically
        {
            get => _userSettings.CalculateAutomatically;
            set
            {
                if (_userSettings.CalculateAutomatically == value) return;
                _userSettings.CalculateAutomatically = value;
                OnPropertyChanged(nameof(CalculatesAutomatically));
                ScheduleSave();
                _automaticRuns.Clear();
                RunAutomaticallySoon();
            }
        }

        private bool IsActiveAreaCurrent => Areas.FirstOrDefault(a => a.Id == _project?.ActiveArea?.Id)?.IsCurrent == true;

        /// <summary>A calculation the user started, which others wait for; one that started by itself gives way.</summary>
        private bool IsUserRun => _isRunning && !_runIsAutomatic;

        /// <summary>
        /// Called whenever the area was saved. Outdated results start a run after a quiet moment; an automatic run going on for inputs that
        /// have changed since is ended first.
        /// </summary>
        private void RunAutomaticallySoon()
        {
            if (_loading || _closed || _automaticTimer == null || _runQueue != null || _project?.ActiveArea == null) return;
            if (_isRunning)
            {
                if (_runIsAutomatic && !_runIsSuperseded && _runningFingerprint != null && _runningFingerprint != AreaFingerprint.Compute(_project.ActiveArea))
                {
                    SupersedeRun();
                    SayByItself("Something changed: the calculation starts again.");
                }
                return;
            }
            _automaticTimer.Stop();
            if (CalculatesAutomatically && !IsActiveAreaCurrent) _automaticTimer.Start();
        }

        private void RunAutomatically()
        {
            // A save on its way comes back here
            if (_closed || !CalculatesAutomatically || _isRunning || _runQueue != null || InvalidFieldCount > 0 || _saveTimer.IsEnabled) return;
            Document doc = _uiApp.ActiveUIDocument?.Document;
            if (doc == null || !doc.Equals(_projectDocument)) return;          // ResumeAutomatic
            AnalysisArea area = _project.ActiveArea;
            string inputs = AreaFingerprint.Compute(area);
            if (IsActiveAreaCurrent || !_automaticRuns.MayStart(area.Id, inputs)) return;
            RefreshPreflight();
            if (!CanRun) return;                                               // the Run page says why
            _automaticRuns.Started(area.Id, inputs);
            StartJob(CalculationQuality.Full, automatic: true);
        }

        /// <summary>Ends an automatic run whose results nobody will need.</summary>
        private void SupersedeRun()
        {
            if (!_isRunning || !_runIsAutomatic || _runIsSuperseded) return;
            _runIsSuperseded = true;
            _jobRunner.Cancel();
        }

        /// <summary>After a superseded run has ended, whether it was stopped in time or not.</summary>
        private void AfterSupersededRun(string jobId)
        {
            _runIsSuperseded = false;
            _automaticRuns.Superseded(_runningAreaId);
            JobSerializer.Delete(jobId);
            RunAutomaticallySoon();
        }

        /// <summary>The user stopped a calculation: the inputs as they are now are not calculated by themselves.</summary>
        private void KeepStopped()
        {
            if (_project?.ActiveArea is AnalysisArea area) _automaticRuns.Started(area.Id, AreaFingerprint.Compute(area));
        }

        /// <summary>
        /// Deletes the files of automatic runs that newer ones have replaced; otherwise every small change would leave some megabytes
        /// for a month. The one before the newest stays, because something may still be reading it.
        /// </summary>
        private void ForgetReplacedJobs(string areaId, string jobId)
        {
            if (!_automaticJobs.TryGetValue(areaId, out List<string> jobs)) _automaticJobs[areaId] = jobs = new List<string>();
            jobs.Add(jobId);
            while (jobs.Count > 2)
            {
                JobSerializer.Delete(jobs[0]);
                jobs.RemoveAt(0);
            }
        }
    }
}
