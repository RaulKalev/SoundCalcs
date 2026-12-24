using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using SoundCalcs.Compute;
using SoundCalcs.Domain;
using SoundCalcs.IO;
using SoundCalcs.Revit;
using SoundCalcs.Visualization;

namespace SoundCalcs.UI.ViewModels
{
    public partial class MainViewModel : INotifyPropertyChanged, INotifyDataErrorInfo
    {
        private readonly UIApplication _uiApp;

        // The window's thread. Revit hosts WPF without a WPF Application, so Application.Current is usually null.
        private readonly System.Windows.Threading.Dispatcher _uiDispatcher;
        private readonly RevitApiDispatcher _dispatcher;
        private readonly JobRunner _jobRunner;
        private readonly FilledRegionRenderer _renderer;

        // True while the constructor applies stored settings (no autosave, no validation noise).
        private bool _loading = true;

        public MainViewModel(UIApplication uiApp)
        {
            _uiApp = uiApp;
            _uiDispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            _dispatcher = new RevitApiDispatcher();
            _jobRunner = new JobRunner();
            _renderer = new FilledRegionRenderer();

            _jobRunner.JobCompleted += OnJobCompleted;

            _saveTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _saveTimer.Tick += (s, e) => { _saveTimer.Stop(); SaveSettingsCore(); };
            _undoTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            _undoTimer.Tick += (s, e) => ClearUndo();

            // User-wide settings (speaker category, A/B parameter, the speaker type library); the layout and Room
            // page values live in the project's areas.
            _userSettings = SettingsStore.Load();
            _speakerCategoryName = _userSettings.AnalysisSettings.SpeakerCategoryName;
            AbLineParameterName = _userSettings.AnalysisSettings.AbLineParameterName ?? "";
            _savedMappings = _userSettings.SpeakerMappings ?? new List<SpeakerProfileMapping>();
            foreach (SpeakerLibraryEntry entry in SpeakerLibraryStore.Load()) SpeakerLibraryEntries.Add(entry);

            // Every change is saved shortly after it is made; the checklist follows the inputs.
            _speakerGroups.CollectionChanged += OnInputCollectionChanged;
            _wallLineGroups.CollectionChanged += OnInputCollectionChanged;
            _detectedRooms.CollectionChanged += OnInputCollectionChanged;

            LoadProjectForCurrentDocument(inRevitContext: true);

            _loading = false;
            PreloadIfcFile();
            ValidateStoredValues();
            RefreshPreflight();
        }

        // Settings saved while a field was out of range come back flagged, so Run stays blocked until fixed.
        private void ValidateStoredValues()
        {
            InRange(nameof(GridSpacing), GridSpacing, 0.1, 10, "m");
            InRange(nameof(ReceiverHeight), ReceiverHeight, 0, 10, "m");
            InRange(nameof(BoundaryOffset), BoundaryOffset, 0, 10, "m");
            InRange(nameof(MinSplThreshold), MinSplThreshold, 0, 150, "dB");
            InRange(nameof(Humidity), Humidity, 0, 100, "%");
            string[] rt = { nameof(RT60_125), nameof(RT60_250), nameof(RT60_500), nameof(RT60_1k), nameof(RT60_2k), nameof(RT60_4k), nameof(RT60_8k) };
            string[] noise = { nameof(Noise_125), nameof(Noise_250), nameof(Noise_500), nameof(Noise_1k), nameof(Noise_2k), nameof(Noise_4k), nameof(Noise_8k) };
            double[] rtValues = GetRT60Array(), noiseValues = GetNoiseArray();
            for (int i = 0; i < OctaveBands.Count; i++)
            {
                InRange(rt[i], rtValues[i], MinRt60, MaxRt60, "s");
                InRange(noise[i], noiseValues[i], MinNoise, MaxNoise, "dB");
            }
        }

        // ========================= AUTOSAVE =========================

        private readonly System.Windows.Threading.DispatcherTimer _saveTimer;

        // Properties stored in settings.json: changing one schedules a save.
        private static readonly HashSet<string> PersistedProperties = new HashSet<string>
        {
            nameof(SelectedLink), nameof(IfcFileOverride), nameof(GridSpacing), nameof(ReceiverHeight), nameof(BoundaryOffset),
            nameof(SpeakerCategoryName), nameof(UseMinSplThreshold), nameof(MinSplThreshold), nameof(AbLineParameterName),
            nameof(BackgroundNoiseDb), nameof(Humidity), nameof(Occupants), nameof(AutoRt60PerRoom),
            nameof(FloorSurface), nameof(CeilingSurface),
            nameof(RT60_125), nameof(RT60_250), nameof(RT60_500), nameof(RT60_1k), nameof(RT60_2k), nameof(RT60_4k), nameof(RT60_8k),
            nameof(Noise_125), nameof(Noise_250), nameof(Noise_500), nameof(Noise_1k), nameof(Noise_2k), nameof(Noise_4k), nameof(Noise_8k)
        };

        private void ScheduleSave()
        {
            if (_loading) return;
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        /// <summary>Writes a pending change now (the window is closing).</summary>
        public void FlushPendingSave()
        {
            if (!_saveTimer.IsEnabled) return;
            _saveTimer.Stop();
            SaveSettingsCore();
        }

        private void OnInputCollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (e.OldItems != null)
                foreach (INotifyPropertyChanged item in e.OldItems.OfType<INotifyPropertyChanged>())
                    item.PropertyChanged -= OnRowChanged;
            if (e.NewItems != null)
                foreach (INotifyPropertyChanged item in e.NewItems.OfType<INotifyPropertyChanged>())
                    item.PropertyChanged += OnRowChanged;
            if (sender == _speakerGroups && (SelectedSpeakerGroup == null || !_speakerGroups.Contains(SelectedSpeakerGroup)))
                SelectedSpeakerGroup = _speakerGroups.FirstOrDefault();
            if (sender == _wallLineGroups && (SelectedWallGroup == null || !_wallLineGroups.Contains(SelectedWallGroup)))
                SelectedWallGroup = _wallLineGroups.FirstOrDefault();
            RefreshPreflight();
        }

        // A speaker or wall row was edited in a table.
        private void OnRowChanged(object sender, PropertyChangedEventArgs e)
        {
            ScheduleSave();
            ScheduleRoomRows();   // an opened wall joins two rooms; a speaker's profile says whether it is on the ceiling
            // The checklist looks at these two
            if (e.PropertyName == nameof(SpeakerGroupViewModel.ProfileSource) || e.PropertyName == nameof(SpeakerGroupViewModel.DirectivityFilePath))
                RefreshPreflight();
        }

        // ========================= PROJECT AND AREAS =========================

        private PluginSettings _userSettings;
        private SoundCalcsProject _project;

        /// <summary>The open project (the active Revit document's SoundCalcs data).</summary>
        public SoundCalcsProject Project => _project;

        /// <summary>Name of the project's document, shown in the title area.</summary>
        public string ProjectName => _project?.ProjectName ?? "";

        public ObservableCollection<AreaItem> Areas { get; } = new ObservableCollection<AreaItem>();

        private AreaItem _selectedAreaItem;
        /// <summary>The area the pages edit; choosing another one saves this one and loads that one.</summary>
        public AreaItem SelectedAreaItem
        {
            get => _selectedAreaItem;
            set
            {
                if (value == null || ReferenceEquals(value, _selectedAreaItem)) return;
                if (!SwitchArea(value.Id))
                {
                    // Refused (a run is going): keep showing the active area
                    OnPropertyChanged(nameof(SelectedAreaItem));
                    return;
                }
            }
        }

        /// <summary>Areas can be switched, added and deleted while nothing is being calculated.</summary>
        public bool CanEditAreas => !_isRunning && _runQueue == null;

        public bool CanDeleteArea => CanEditAreas && Areas.Count > 1;

        /// <summary>More than one area (Run all areas is offered).</summary>
        public bool HasSeveralAreas => Areas.Count > 1;

        /// <summary>The active area's name (renaming it from the Areas bar).</summary>
        public string ActiveAreaName
        {
            get => _project?.ActiveArea?.Name ?? "";
            set
            {
                AnalysisArea a = _project?.ActiveArea;
                string name = (value ?? "").Trim();
                if (a == null || name.Length == 0 || name == a.Name) return;
                a.Name = name;
                OnPropertyChanged(nameof(ActiveAreaName));
                SaveSettingsCore();
            }
        }

        public string ActiveAreaNotes
        {
            get => _project?.ActiveArea?.Notes ?? "";
            set
            {
                AnalysisArea a = _project?.ActiveArea;
                if (a == null || (value ?? "") == a.Notes) return;
                a.Notes = value ?? "";
                OnPropertyChanged(nameof(ActiveAreaNotes));
                ScheduleSave();
            }
        }

        /// <summary>Loads (or creates) the project of the active document and shows its active area.</summary>
        // The Revit document the open project belongs to (to recognise it after Save As)
        private Document _projectDocument;

        /// <param name="inRevitContext">True inside a Revit command: the model can be read right away.</param>
        private void LoadProjectForCurrentDocument(bool inRevitContext)
        {
            _projectDocument = _uiApp?.ActiveUIDocument?.Document;
            CurrentProject(out string key, out string name);
            _project = ProjectStore.LoadOrCreate(key, name, _userSettings, out bool usedLegacy);
            if (string.IsNullOrEmpty(_project.ProjectName)) _project.ProjectName = name;
            if (usedLegacy)
            {
                // The old single layout now lives in this project; never copy it into another one
                _userSettings.LegacyLayoutMigrated = true;
                SettingsStore.Save(_userSettings);
                ProjectStore.Save(_project);
                FileLogger.Log($"Layout from settings.json moved into project '{name}' as '{_project.ActiveArea.Name}'.");
            }
            ShowLinks(null);   // the previous document's
            ApplyArea(_project.ActiveArea);
            RefreshAreaItems();
            OnPropertyChanged(nameof(ProjectName));
            if (inRevitContext) ReadOpenedModel(_projectDocument);
            else _dispatcher.Enqueue(uiApp => ReadOpenedModel(uiApp.ActiveUIDocument?.Document));
        }

        /// <summary>
        /// Reads what a project just opened needs from its model: the links to list, and which results the areas
        /// stored in it use. Then old runs that nothing uses are deleted in the background. Must run in Revit's context.
        /// </summary>
        private void ReadOpenedModel(Document doc)
        {
            if (doc == null || _projectDocument == null || !doc.Equals(_projectDocument)) return;   // switched again
            UpdateLinksFrom(doc);
            if (RememberStoredAreas(doc) && (_project.ModelJobIds.Count > 0 || ProjectStore.Exists(_project.ProjectKey)))
                ProjectStore.Save(_project);

            var inUse = _project.Areas.Select(a => a.LastJobId).Concat(_project.ModelJobIds ?? new List<string>()).ToList();
            System.Threading.Tasks.Task.Run(() => JobCleanup.Run(DateTime.UtcNow, inUse));
        }

        /// <summary>
        /// Records the runs used by the areas stored in the model, so their results are never cleaned up. Returns
        /// whether there was anything new; false also when the model cannot be read (its runs then all stay).
        /// </summary>
        private bool RememberStoredAreas(Document doc)
        {
            try
            {
                return _project.RememberModelJobs(JobCleanup.JobIdsIn(ProjectModelStorage.Read(doc)?.Json));
            }
            catch (Exception ex)
            {
                FileLogger.Log($"The areas stored in the model could not be read: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// When Revit's active document is another project, saves this one and opens that one. A document saved for the
        /// first time (its key changes from its title to its path) keeps its project.
        /// </summary>
        public void CheckActiveDocument()
        {
            if (_project == null || _isRunning || _runQueue != null) return;
            CurrentProject(out string key, out string name);
            if (string.IsNullOrEmpty(key) || string.Equals(key, _project.ProjectKey, StringComparison.OrdinalIgnoreCase)) return;

            FlushPendingSave();
            SaveSettingsCore();
            string oldKey = _project.ProjectKey;

            // The same document under a new path (first save, or Save As): the areas go with it. The file it was
            // before keeps its own copy, except an unsaved document's (its key was only a title).
            Document doc = _uiApp?.ActiveUIDocument?.Document;
            bool sameDocument = doc != null && _projectDocument != null && doc.Equals(_projectDocument);
            if (sameDocument && ProjectStore.Load(key) == null)
            {
                _project.ProjectKey = key;
                _project.ProjectName = name;
                ProjectStore.Save(_project);
                if (!string.IsNullOrEmpty(oldKey) && oldKey.IndexOfAny(new[] { '\\', '/' }) < 0)
                    try { System.IO.File.Delete(ProjectStore.PathFor(oldKey)); } catch { }
                OnPropertyChanged(nameof(ProjectName));
                return;
            }
            ClearUndo();
            LoadProjectForCurrentDocument(inRevitContext: false);
            StatusMessage = $"Project '{name}': area '{_project.ActiveArea.Name}'.";
        }

        /// <summary>Keeps the Areas list in step with the project (names and result status), selecting the active area.</summary>
        private void RefreshAreaItems()
        {
            if (_project == null) return;
            var byId = Areas.ToDictionary(a => a.Id);
            var wanted = _project.Areas.Select(a => byId.TryGetValue(a.Id, out AreaItem item) ? item : new AreaItem(a.Id)).ToList();
            for (int i = 0; i < wanted.Count; i++)
            {
                if (i < Areas.Count && ReferenceEquals(Areas[i], wanted[i])) continue;
                if (Areas.Contains(wanted[i])) Areas.Remove(wanted[i]);
                Areas.Insert(i, wanted[i]);
            }
            while (Areas.Count > wanted.Count) Areas.RemoveAt(Areas.Count - 1);
            foreach (AreaItem item in Areas)
            {
                AnalysisArea a = _project.Find(item.Id);
                item.Update(a, a != null && JobSerializer.Exists(a.LastJobId));
            }
            _selectedAreaItem = Areas.FirstOrDefault(a => a.Id == _project.ActiveArea.Id);
            OnPropertyChanged(nameof(SelectedAreaItem));
            OnPropertyChanged(nameof(CanDeleteArea));
            OnPropertyChanged(nameof(HasSeveralAreas));
            OnPropertyChanged(nameof(ActiveAreaName));
            OnPropertyChanged(nameof(ActiveAreaNotes));
            OnPropertyChanged(nameof(ActiveAreaStatus));
            RefreshComparison();
        }

        /// <summary>One line about the active area's results, for the Run and Results pages.</summary>
        public string ActiveAreaStatus => Areas.FirstOrDefault(a => a.Id == _project?.ActiveArea?.Id)?.StatusText ?? "";

        /// <summary>Saves the active area and shows another one. False when a calculation is running.</summary>
        public bool SwitchArea(string id) => SwitchArea(id, false);

        private bool SwitchArea(string id, bool duringRunAll)
        {
            if (_project == null) return false;
            AnalysisArea target = _project.Find(id);
            if (target == null) return false;
            if (target.Id == _project.ActiveArea.Id) return true;
            if (_isRunning || (_runQueue != null && !duringRunAll))
            {
                StatusMessage = "Areas can be switched when the calculation has finished.";
                return false;
            }
            _saveTimer.Stop();
            SaveSettingsCore();
            ClearUndo();
            _project.ActiveAreaId = target.Id;
            ApplyArea(target);
            ProjectStore.Save(_project);
            RefreshAreaItems();
            if (!duringRunAll) StatusMessage = $"Area '{target.Name}'.";
            return true;
        }

        /// <summary>A new empty area with the active area's link and Room page values, made active.</summary>
        public void AddArea()
        {
            if (_project == null || !CanEditAreas) return;
            SaveSettingsCore();
            var area = new AnalysisArea
            {
                Name = _project.NextAreaName(),
                LinkSelection = SelectedLink != null ? (LinkSelection)SelectedLink.Clone() : new LinkSelection(),
                Settings = BuildAreaSettings()
            };
            _project.Areas.Add(area);
            SwitchArea(area.Id);
            StatusMessage = $"Area '{area.Name}' added. Select its boundary and speakers.";
        }

        /// <summary>A copy of the active area (layout, speakers and settings; not its results), made active.</summary>
        public void DuplicateArea()
        {
            if (_project == null || !CanEditAreas) return;
            SaveSettingsCore();
            AnalysisArea source = _project.ActiveArea;
            AnalysisArea copy = source.CloneAsNew(source.Name + " (copy)");
            _project.Areas.Insert(_project.Areas.IndexOf(source) + 1, copy);
            SwitchArea(copy.Id);
            StatusMessage = $"Area '{source.Name}' duplicated.";
        }

        /// <summary>Deletes the active area (never the last one); Undo brings it back.</summary>
        public void DeleteArea()
        {
            if (_project == null || !CanDeleteArea) return;
            SaveSettingsCore();
            AnalysisArea area = _project.ActiveArea;
            int index = _project.Areas.IndexOf(area);
            AnalysisArea next = _project.Areas[index + 1 < _project.Areas.Count ? index + 1 : index - 1];
            _project.Areas.Remove(area);
            _project.ActiveAreaId = next.Id;
            ApplyArea(next);
            ProjectStore.Save(_project);
            RefreshAreaItems();
            OfferUndo($"Area '{area.Name}' deleted.", "Undo", () =>
            {
                SaveSettingsCore();
                _project.Areas.Insert(Math.Min(index, _project.Areas.Count), area);
                _project.ActiveAreaId = area.Id;
                ApplyArea(area);
                ProjectStore.Save(_project);
                RefreshAreaItems();
                StatusMessage = $"Area '{area.Name}' restored.";
            });
        }

        /// <summary>The Room page values as stored with an area.</summary>
        private AnalysisSettings BuildAreaSettings() => new AnalysisSettings
        {
            GridSpacingM = GridSpacing,
            ReceiverHeightM = ReceiverHeight,
            BoundaryOffsetM = BoundaryOffset,
            SpeakerCategoryName = SpeakerCategoryName,
            UseMinSplThreshold = UseMinSplThreshold,
            MinSplThresholdDb = MinSplThreshold,
            BackgroundNoiseDb = BackgroundNoiseDb,
            RT60ByBand = GetRT60Array(),
            BackgroundNoiseByBand = GetNoiseArray(),
            AbLineParameterName = AbLineParameterName,
            RelativeHumidityPct = Humidity,
            Occupants = Occupants,
            AutoRt60PerRoom = AutoRt60PerRoom,
            FloorSurface = FloorSurface.Preset,
            CeilingSurface = CeilingSurface.Preset
        };

        /// <summary>Writes what the pages show into <paramref name="area"/> (its name, notes and results stay).</summary>
        private void CaptureArea(AnalysisArea area)
        {
            if (area == null) return;
            area.LinkSelection = SelectedLink ?? new LinkSelection();
            area.Settings = BuildAreaSettings();
            area.WallGroups = WallLineGroups.Select(vm => vm.GetGroup()).ToList();
            area.BoundaryRooms = DetectedRooms.ToList();
            area.BoundaryLineIds = _boundaryLineIds.ToList();
            area.WallsDetected = _wallsDetected;
            area.SelectedRoom = _selectedRoom?.Clone();
            area.RoomSettings = CaptureRoomSettings();
            foreach (SpeakerGroupViewModel g in SpeakerGroups) g.GetMapping();   // stamps the type key on the mapping
            area.SpeakerGroups = SpeakerGroups.Select(vm => vm.GetGroup()).ToList();
            area.SpeakerLineFilter = _speakerLineFilter;
            area.LayoutProjectKey = _layoutProjectKey;
            area.LayoutProjectName = _layoutProjectName;
            area.SpeakersProjectKey = _speakersProjectKey;
            area.SpeakersProjectName = _speakersProjectName;
            area.CompareAreaId = _compareAreaId;
        }

        /// <summary>Shows <paramref name="area"/> on the pages (a copy: editing never touches the stored area directly).</summary>
        private void ApplyArea(AnalysisArea area)
        {
            AnalysisArea a = area.DeepCopy();
            bool wasLoading = _loading;
            _loading = true;
            try
            {
                _layoutProjectKey = a.LayoutProjectKey;
                _layoutProjectName = a.LayoutProjectName;
                _speakersProjectKey = a.SpeakersProjectKey;
                _speakersProjectName = a.SpeakersProjectName;
                _compareAreaId = a.CompareAreaId ?? "";
                SelectedLink = a.LinkSelection ?? new LinkSelection();

                AnalysisSettings st = a.Settings ?? new AnalysisSettings();
                GridSpacing = st.GridSpacingM;
                ReceiverHeight = st.ReceiverHeightM;
                BoundaryOffset = st.BoundaryOffsetM;
                UseMinSplThreshold = st.UseMinSplThreshold;
                MinSplThreshold = st.MinSplThresholdDb;
                BackgroundNoiseDb = st.BackgroundNoiseDb;
                LoadOctaveBandSettings(st);
                SpeakerLineFilter = a.SpeakerLineFilter;

                _unsavedAims.Clear();
                SpeakerGroups.Clear();
                _pickedSpeakerIds.Clear();
                foreach (SpeakerTypeGroup grp in a.SpeakerGroups)
                {
                    // Settings written before groups carried their mapping: take the type's from the library
                    if (grp.Mapping == null)
                        grp.Mapping = _savedMappings.FirstOrDefault(m => m.TypeKey == grp.TypeKey)?.Clone() ?? new SpeakerProfileMapping { TypeKey = grp.TypeKey };
                    SpeakerGroups.Add(new SpeakerGroupViewModel(grp));
                    foreach (SpeakerInstance inst in grp.Instances)
                        if (!_pickedSpeakerIds.Contains(inst.ElementId)) _pickedSpeakerIds.Add(inst.ElementId);
                }
                SelectedSpeakerGroup = SpeakerGroups.FirstOrDefault();
                OnPropertyChanged(nameof(PickedSpeakerSummary));

                WallLineGroups.Clear();
                foreach (WallLineGroup grp in a.WallGroups)
                {
                    grp.WallType = WallTypeCatalog.FindByKey(grp.WallType?.Key ?? "");
                    WallLineGroups.Add(new WallLineGroupViewModel(grp));
                }
                DetectedRooms.Clear();
                foreach (RoomPolygon room in a.BoundaryRooms) DetectedRooms.Add(room);
                _boundaryLineIds = a.BoundaryLineIds ?? new List<int>();
                _wallsDetected = a.WallsDetected;
                SetSelectedRoom(a.SelectedRoom);
                _roomSettings = a.RoomSettings ?? new List<RoomSettings>();
                UpdateRoomRows();

                // The area's last results, if their files are still there
                var (input, output) = LoadJob(area.LastJobId);
                ShowResults(input, output);
                LastRunSummary = output == null ? "" : RunSummary(output);
            }
            finally
            {
                _loading = wasLoading;
            }
            if (!_loading)
            {
                ValidateStoredValues();
                PreloadIfcFile();
                RefreshPreflight();
            }
            OnPropertyChanged(nameof(ActiveAreaName));
            OnPropertyChanged(nameof(ActiveAreaNotes));
        }

        private static string RunSummary(AcousticJobOutput output) =>
            $"{output.ReceiverCount} points | {output.Quality} | " +
            $"SPL: {output.MinSplDb:F1}–{output.MaxSplDb:F1} dB | dBA: {output.MinSplDbA:F1}–{output.MaxSplDbA:F1} | " +
            $"STI: {output.MinSti:F2}–{output.MaxSti:F2} | C80 avg: {output.AvgC80Db:F1} dB | D50 avg: {output.AvgD50:F2} | " +
            $"Time: {output.ComputeTimeSeconds:F1}s";

        // ---- Run all areas ----

        private Queue<string> _runQueue;
        private string _runAllReturnId;
        private CalculationQuality _runAllQuality;
        private int _runAllTotal, _runAllDone;
        private readonly List<string> _runAllSkipped = new List<string>();
        private string _runningAreaId, _runningFingerprint;

        /// <summary>"Area 2 of 5" while every area is being calculated; empty otherwise.</summary>
        public string RunAllProgress => _runQueue == null ? "" : $"Area {_runAllDone + 1} of {_runAllTotal}";

        public bool IsRunningAll => _runQueue != null;

        /// <summary>Calculates every area in turn (areas that cannot run are skipped), then returns to the active one.</summary>
        public void RunAllAreas(CalculationQuality quality) =>
            RunAreas(_project?.Areas.Select(a => a.Id) ?? Enumerable.Empty<string>(), quality);

        /// <summary>Calculates the given areas in project order (the report dialog's "Calculate").</summary>
        public void RunAreas(IEnumerable<string> areaIds, CalculationQuality quality)
        {
            if (_project == null || _isRunning || _runQueue != null) return;
            var wanted = new HashSet<string>(areaIds);
            if (wanted.Count == 0) return;
            SaveSettingsCore();
            _runQueue = new Queue<string>(_project.Areas.Where(a => wanted.Contains(a.Id)).Select(a => a.Id));
            _runAllReturnId = _project.ActiveArea.Id;
            _runAllQuality = quality;
            _runAllTotal = _runQueue.Count;
            _runAllDone = 0;
            _runAllSkipped.Clear();
            OnPropertyChanged(nameof(IsRunningAll));
            OnPropertyChanged(nameof(CanEditAreas));
            OnPropertyChanged(nameof(CanDeleteArea));
            RunNextQueuedArea();
        }

        private void RunNextQueuedArea()
        {
            while (_runQueue != null && _runQueue.Count > 0)
            {
                AnalysisArea area = _project.Find(_runQueue.Dequeue());
                if (area == null) { _runAllDone++; continue; }
                SwitchArea(area.Id, true);
                OnPropertyChanged(nameof(RunAllProgress));
                RefreshPreflight();
                if (_runBlockedReason == null) StartJob(_runAllQuality);
                if (_isRunning) return;
                _runAllSkipped.Add($"{area.Name} ({_runBlockedReason ?? "could not start"})");
                _runAllDone++;
            }
            FinishRunAll(false);
        }

        private void FinishRunAll(bool canceled)
        {
            if (_runQueue == null) return;
            int done = _runAllDone - _runAllSkipped.Count;
            _runQueue = null;
            OnPropertyChanged(nameof(IsRunningAll));
            OnPropertyChanged(nameof(RunAllProgress));
            OnPropertyChanged(nameof(CanEditAreas));
            OnPropertyChanged(nameof(CanDeleteArea));
            if (_runAllReturnId != null) SwitchArea(_runAllReturnId, false);
            string msg = canceled ? $"Calculation canceled after {done} area(s)." : $"Areas calculated: {done} of {_runAllTotal}.";
            if (_runAllSkipped.Count > 0) msg += " Skipped: " + string.Join("; ", _runAllSkipped) + ".";
            StatusMessage = msg;
        }

        /// <summary>
        /// The project's areas as the report sees them: each area's last job (input and output read from the job files),
        /// its walls and speakers and whether its results are current.
        /// </summary>
        public List<Report.ReportAreaData> BuildReportAreas()
        {
            var list = new List<Report.ReportAreaData>();
            if (_project == null) return list;
            SaveSettingsCore();
            foreach (AnalysisArea a in _project.Areas)
            {
                var (input, output) = JobSerializer.TryLoad(a.LastJobId);
                list.Add(new Report.ReportAreaData
                {
                    AreaId = a.Id,
                    AreaName = a.Name,
                    Notes = a.Notes,
                    LevelName = a.SpeakerGroups.SelectMany(g => g.Instances).Select(i => i.LevelName).FirstOrDefault(n => !string.IsNullOrEmpty(n)) ?? "",
                    Input = input,
                    Output = output,
                    WallGroups = a.WallGroups,
                    SpeakerGroups = a.SpeakerGroups,
                    Status = input == null || output == null ? Report.AreaResultStatus.NotCalculated : a.ResultStatus
                });
            }
            return list;
        }

        // ---- Areas in the Revit model ----

        /// <summary>Stores a copy of the project's areas and report settings in the model (Revit transaction).</summary>
        public void StoreAreasInModel()
        {
            if (_project == null) return;
            SaveSettingsCore();
            string json = ProjectStore.Serialize(_project);
            int count = _project.Areas.Count;
            StatusMessage = "Storing the areas in the model...";
            _dispatcher.Enqueue(uiApp =>
            {
                Document doc = uiApp.ActiveUIDocument?.Document;
                if (doc == null) { SetStatusFromRevitThread("No active document."); return; }
                try
                {
                    // The results of the copy being replaced (an older version of the file still has it) and of the new one stay
                    _uiDispatcher?.Invoke(() =>
                    {
                        RememberStoredAreas(doc);
                        _project.RememberModelJobs(JobCleanup.JobIdsIn(json));
                        ProjectStore.Save(_project);
                    });
                    bool ok = ProjectModelStorage.Write(doc, json, out string error);
                    SetStatusFromRevitThread(ok
                        ? $"{count} area(s) stored in '{doc.Title}'. Save the model (and synchronise) so others get them; results stay on this computer."
                        : $"The areas could not be stored: {error}.");
                }
                catch (Exception ex)
                {
                    FileLogger.Log($"Storing areas in the model failed: {ex}");
                    SetStatusFromRevitThread($"The areas could not be stored: {ex.Message}");
                }
            });
        }

        /// <summary>Replaces the project's areas with the copy stored in the model (Undo brings the current ones back).</summary>
        public void LoadAreasFromModel()
        {
            if (_project == null || !CanEditAreas) return;
            StatusMessage = "Reading the areas stored in the model...";
            _dispatcher.Enqueue(uiApp =>
            {
                Document doc = uiApp.ActiveUIDocument?.Document;
                if (doc == null) { SetStatusFromRevitThread("No active document."); return; }
                try
                {
                    var stored = ProjectModelStorage.Read(doc);
                    _uiDispatcher?.Invoke(() => ApplyStoredProject(stored?.Json, stored?.SavedUtc, stored?.SavedBy));
                }
                catch (Exception ex)
                {
                    FileLogger.Log($"Reading areas from the model failed: {ex}");
                    SetStatusFromRevitThread($"The areas could not be read: {ex.Message}");
                }
            });
        }

        private void ApplyStoredProject(string json, string savedUtc, string savedBy)
        {
            if (string.IsNullOrWhiteSpace(json)) { StatusMessage = "This model has no stored areas. Use Store in model first."; return; }
            if (!CanEditAreas) { StatusMessage = "Areas can be loaded when the calculation has finished."; return; }
            SoundCalcsProject stored;
            try { stored = ProjectStore.Deserialize(json); }
            catch (Exception ex) { StatusMessage = $"The stored areas could not be read: {ex.Message}"; return; }
            if (stored == null) { StatusMessage = "The stored areas could not be read."; return; }
            stored.Normalise();

            _project.RememberModelJobs(JobCleanup.JobIdsIn(json));
            SaveSettingsCore();
            string before = ProjectStore.Serialize(_project);
            stored.RememberModelJobs(_project.ModelJobIds);
            // The copy belongs to this document now (whatever path it was stored from)
            stored.ProjectKey = _project.ProjectKey;
            stored.ProjectName = _project.ProjectName;
            ReplaceProject(stored);
            string when = DateTime.TryParse(savedUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime t)
                ? t.ToLocalTime().ToString("d MMM yyyy HH:mm") : "";
            OfferUndo($"{stored.Areas.Count} area(s) loaded from the model" +
                (when.Length > 0 ? $" (stored {when}{(string.IsNullOrEmpty(savedBy) ? "" : " by " + savedBy)})" : "") + ".", "Undo", () =>
            {
                SoundCalcsProject previous = ProjectStore.Deserialize(before);
                previous.Normalise();
                ReplaceProject(previous);
                StatusMessage = "The previous areas are back.";
            });
        }

        private void ReplaceProject(SoundCalcsProject project)
        {
            _project = project;
            ApplyArea(_project.ActiveArea);
            ProjectStore.Save(_project);
            RefreshAreaItems();
            OnPropertyChanged(nameof(Project));
        }

        /// <summary>Saves the project after the report dialog changed its report settings.</summary>
        public void SaveProject()
        {
            if (_project != null) ProjectStore.Save(_project);
        }

        // ========================= PROJECT ORIGIN =========================

        private string _layoutProjectKey, _layoutProjectName, _speakersProjectKey, _speakersProjectName;

        /// <summary>The active document's identity: its path (title while unsaved) and its title.</summary>
        private void CurrentProject(out string key, out string name)
        {
            Document doc = _uiApp?.ActiveUIDocument?.Document;
            name = doc?.Title ?? "";
            key = doc == null ? "" : (string.IsNullOrEmpty(doc.PathName) ? doc.Title : doc.PathName);
        }

        private void MarkLayoutFromCurrentProject()
        {
            CurrentProject(out _layoutProjectKey, out _layoutProjectName);
        }

        private void MarkSpeakersFromCurrentProject()
        {
            CurrentProject(out _speakersProjectKey, out _speakersProjectName);
        }

        // ========================= RUN CHECKLIST =========================

        private List<PreflightItem> _preflightItems = new List<PreflightItem>();

        /// <summary>The Run page checklist: what the run will use and anything that looks wrong.</summary>
        public List<PreflightItem> PreflightItems
        {
            get => _preflightItems;
            private set { _preflightItems = value; OnPropertyChanged(nameof(PreflightItems)); }
        }

        private string _runBlockedReason;
        /// <summary>Why Run is disabled, or null.</summary>
        public string RunBlockedReason
        {
            get => _runBlockedReason;
            private set { _runBlockedReason = value; OnPropertyChanged(nameof(RunBlockedReason)); }
        }

        /// <summary>Warnings and blockers, for the sidebar badge.</summary>
        public int PreflightIssueCount => _preflightItems.Count(i => !i.IsOk);

        /// <summary>Recomputes the checklist from the current inputs.</summary>
        public void RefreshPreflight()
        {
            ScheduleRoomRows();
            RefreshPreflightItems();
        }

        private void RefreshPreflightItems()
        {
            if (_loading) return;
            var all = SpeakerGroups.SelectMany(g => g.GetGroup().Instances).ToList();
            string lineName = _speakerLineFilter == SpeakerLineFilterType.ALine ? "A line"
                : _speakerLineFilter == SpeakerLineFilterType.BLine ? "B line" : null;
            var included = lineName == null ? all
                : all.Where(s => JobInputBuilder.IsOnLine(s.AbLine, lineName.Substring(0, 1))).ToList();

            CurrentProject(out string key, out _);
            var items = RunPreflight.Check(new PreflightInput
            {
                Boundary = DetectedRooms.ToList(),
                CalculationRoom = _selectedRoom,
                WallLineStyleCount = WallLineGroups.Count,
                Speakers = all,
                IncludedSpeakers = included,
                SpeakerTypes = SpeakerGroups.Where(g => g.GetGroup().Instances.Any(included.Contains)).Select(g => g.GetMapping()).ToList(),
                LineFilterName = lineName,
                ProjectKey = key,
                LayoutProjectKey = _layoutProjectKey,
                LayoutProjectName = _layoutProjectName,
                SpeakersProjectKey = _speakersProjectKey,
                SpeakersProjectName = _speakersProjectName,
                Rooms = RoomRows.Select(r => r.Room).ToList(),
                InvalidFieldCount = _errors.Count
            });

            PreflightItems = items;
            RunBlockedReason = RunPreflight.BlockReason(items);
            OnPropertyChanged(nameof(CanRun));
            OnPropertyChanged(nameof(PreflightIssueCount));
            OnPropertyChanged(nameof(CanRefreshSpeakers));
            OnPropertyChanged(nameof(CanRefreshLayout));
        }

        // ========================= UNDO =========================

        private Action _undoAction;
        private string _undoLabel = "Undo";
        private bool _offeringUndo;
        private readonly System.Windows.Threading.DispatcherTimer _undoTimer;

        /// <summary>True while the status line offers to undo the last destructive action.</summary>
        public bool CanUndo => _undoAction != null;

        /// <summary>Label of the status line's undo button ("Undo", "Draw again").</summary>
        public string UndoLabel => _undoLabel;

        /// <summary>Shows <paramref name="message"/> with an undo button for a while, instead of asking first.</summary>
        private void OfferUndo(string message, string label, Action undo)
        {
            _offeringUndo = true;
            StatusMessage = message;
            _offeringUndo = false;
            _undoAction = undo;
            _undoLabel = label;
            _undoTimer.Stop();
            _undoTimer.Start();
            OnPropertyChanged(nameof(CanUndo));
            OnPropertyChanged(nameof(UndoLabel));
        }

        private void ClearUndo()
        {
            _undoTimer.Stop();
            if (_undoAction == null) return;
            _undoAction = null;
            OnPropertyChanged(nameof(CanUndo));
        }

        public void Undo()
        {
            Action undo = _undoAction;
            ClearUndo();
            undo?.Invoke();
        }

        // ========================= VALIDATION =========================

        // Fields whose last entry was out of range, with the message shown under the field.
        private readonly Dictionary<string, string> _errors = new Dictionary<string, string>();

        public bool HasErrors => _errors.Count > 0;

        public event EventHandler<DataErrorsChangedEventArgs> ErrorsChanged;

        public System.Collections.IEnumerable GetErrors(string propertyName)
        {
            if (propertyName != null && _errors.TryGetValue(propertyName, out string message))
                return new[] { message };
            return Enumerable.Empty<string>();
        }

        /// <summary>
        /// True when <paramref name="value"/> is within range. Otherwise the field shows why under its label.
        /// The value is kept as typed (reverting it would fight the user mid-typing: "0" on the way to "0.3"),
        /// and the Run checklist blocks until every field is back in range.
        /// </summary>
        private bool InRange(string property, double value, double min, double max, string unit)
        {
            bool ok = !double.IsNaN(value) && value >= min && value <= max;
            if (_loading) return ok;
            bool changed;
            if (ok) changed = _errors.Remove(property);
            else
            {
                // Numbers as the field reads them (WPF bindings parse with a '.' decimal point)
                string message = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "Enter a value from {0:0.##} to {1:0.##} {2}.", min, max, unit);
                changed = !_errors.TryGetValue(property, out string old) || old != message;
                _errors[property] = message;
            }
            if (changed)
            {
                ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(property));
                OnPropertyChanged(nameof(HasErrors));
                RefreshPreflight();
            }
            return ok;
        }

        // ========================= SPEAKER CATEGORY =========================

        public class CategoryOption
        {
            public string Key { get; set; }
            public string Label { get; set; }
        }

        /// <summary>Revit categories a speaker family may use, with the names Revit shows.</summary>
        public List<CategoryOption> SpeakerCategoryOptions { get; } = new List<CategoryOption>
        {
            new CategoryOption { Key = "OST_DataDevices", Label = "Data Devices" },
            new CategoryOption { Key = "OST_CommunicationDevices", Label = "Communication Devices" },
            new CategoryOption { Key = "OST_ElectricalFixtures", Label = "Electrical Fixtures" },
            new CategoryOption { Key = "OST_ElectricalEquipment", Label = "Electrical Equipment" },
            new CategoryOption { Key = "OST_MechanicalEquipment", Label = "Mechanical Equipment" },
            new CategoryOption { Key = "OST_GenericModel", Label = "Generic Models" }
        };

        private SpeakerGroupViewModel _selectedSpeakerGroup;
        /// <summary>The speaker type whose per-band data the detail card edits.</summary>
        public SpeakerGroupViewModel SelectedSpeakerGroup
        {
            get => _selectedSpeakerGroup;
            set
            {
                _selectedSpeakerGroup = value;
                OnPropertyChanged(nameof(SelectedSpeakerGroup));
                // Preselect only this type's own model, so "Use" never offers another speaker's data by default.
                SelectedLibraryEntry = SpeakerLibrary.FindForFamily(SpeakerLibraryEntries, value?.GetGroup().FamilyData);
            }
        }

        // ========================= MODEL TAB =========================

        private ObservableCollection<LinkSelection> _availableLinks = new ObservableCollection<LinkSelection>();
        public ObservableCollection<LinkSelection> AvailableLinks
        {
            get => _availableLinks;
            set { _availableLinks = value; OnPropertyChanged(nameof(AvailableLinks)); }
        }

        // Whether the open document's links have been read, and whether the list is being filled right now
        private bool _linksRead, _fillingLinks;

        /// <summary>Shown in place of an empty list, once the model has been read.</summary>
        public string LinksNote => _linksRead && AvailableLinks.Count == 0
            ? "No linked models found. Link the architectural model in Revit; it is listed here when you come back to this window."
            : "";

        /// <summary>
        /// The selected link's entry in the list, or null when none is selected or it is not in the model any more.
        /// The list selects by reference, while <see cref="SelectedLink"/> belongs to the area.
        /// </summary>
        public LinkSelection ListedLink
        {
            get => AvailableLinks.FirstOrDefault(l => l.LinkInstanceId == _selectedLink.LinkInstanceId);
            set
            {
                if (_fillingLinks) return;   // the list drops its selection while it is emptied
                SelectedLink = (LinkSelection)value?.Clone();
            }
        }

        private LinkSelection _selectedLink = new LinkSelection();
        public LinkSelection SelectedLink
        {
            get => _selectedLink;
            set
            {
                _selectedLink = value ?? new LinkSelection();
                OnPropertyChanged(nameof(SelectedLink));
                OnPropertyChanged(nameof(ListedLink));
                OnPropertyChanged(nameof(SelectedLinkIsIfc));
                OnPropertyChanged(nameof(IfcFileOverride));
                OnPropertyChanged(nameof(IfcFileStatus));
                PreloadIfcFile();
            }
        }

        // ========================= IFC LINK (experimental) =========================

        /// <summary>True when the selected link is an IFC: Detect walls rebuilds its walls from their shapes.</summary>
        public bool SelectedLinkIsIfc => _selectedLink != null && _selectedLink.IsValid && _selectedLink.IsIfc;

        /// <summary>
        /// The original .ifc chosen by the user for the selected link; empty = the one next to the link's converted
        /// copy. Stored with the link, so another link (or project) doesn't inherit it.
        /// </summary>
        public string IfcFileOverride
        {
            get => _selectedLink?.IfcFileOverride ?? "";
            set
            {
                if (_selectedLink == null) return;
                _selectedLink.IfcFileOverride = value?.Trim().Trim('"') ?? "";
                if (ListedLink != null) ListedLink.IfcFileOverride = _selectedLink.IfcFileOverride;   // stays when another link is looked at
                OnPropertyChanged(nameof(IfcFileOverride));
                OnPropertyChanged(nameof(IfcFileStatus));
                PreloadIfcFile();
            }
        }


        /// <summary>The original IFC file Detect walls reads axes and layers from, or null when there is none.</summary>
        private string IfcFilePath()
        {
            string path = IfcFileOverride.Length > 0 ? IfcFileOverride : _selectedLink?.IfcFilePath ?? "";
            return path.Length > 0 && System.IO.File.Exists(path) ? path : null;
        }

        /// <summary>One line under the link list about the original IFC file.</summary>
        public string IfcFileStatus
        {
            get
            {
                if (!SelectedLinkIsIfc) return "";
                string path = IfcFilePath();
                if (path != null)
                    return $"Wall axes and layers from {System.IO.Path.GetFileName(path)}" +
                        (IfcFileOverride.Length > 0 ? " (chosen)" : "") + ".";
                return IfcFileOverride.Length > 0
                    ? $"{System.IO.Path.GetFileName(IfcFileOverride)} was not found. Walls come from the link's shapes only."
                    : "Original .ifc not found next to the link. Walls come from the link's shapes only; choose the file for exact wall lines.";
            }
        }

        // Parsed IFC files, kept while unchanged on disk (reading a large model takes a moment)
        private static readonly Dictionary<string, (DateTime Written, Domain.Ifc.IfcFileData Data)> IfcFileCache =
            new Dictionary<string, (DateTime, Domain.Ifc.IfcFileData)>(StringComparer.OrdinalIgnoreCase);

        private static Domain.Ifc.IfcFileData LoadIfcFile(string path, out string error)
        {
            error = null;
            try
            {
                DateTime written = System.IO.File.GetLastWriteTimeUtc(path);
                lock (IfcFileCache)
                    if (IfcFileCache.TryGetValue(path, out var cached) && cached.Written == written) return cached.Data;
                var data = Domain.Ifc.IfcWallReader.Read(path);
                lock (IfcFileCache) IfcFileCache[path] = (written, data);
                return data;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                FileLogger.Log($"IFC file '{path}' could not be read: {ex}");
                return null;
            }
        }

        // The IFC file being read in the background since the link (or file) was chosen
        private System.Threading.Tasks.Task<(Domain.Ifc.IfcFileData Data, string Error)> _ifcPreload;
        private string _ifcPreloadPath;

        /// <summary>Starts reading the selected IFC link's original file in the background, so Detect walls finds it ready.</summary>
        private void PreloadIfcFile()
        {
            if (_loading || !SelectedLinkIsIfc) return;
            string path = IfcFilePath();
            if (path == null || path == _ifcPreloadPath) return;
            _ifcPreloadPath = path;
            _ifcPreload = System.Threading.Tasks.Task.Run(() =>
            {
                var data = LoadIfcFile(path, out string error);
                return (data, error);
            });
        }

        // What the last wall detection did with the IFC link, for the status line
        private string _lastIfcReport;

        /// <summary>
        /// Walls of the selected IFC link, rebuilt from their shapes and, when the original file is available,
        /// placed from its axes and layer thicknesses.
        /// </summary>
        private List<WallLineGroup> DetectIfcWallGroups(RevitDataCollector collector)
        {
            List<IfcLinkWall> linkWalls = collector.ReadIfcLinkWalls(_selectedLink.LinkInstanceId);

            string fileError = null;
            string path = IfcFilePath();
            // Wait for the background read (usually finished long ago), then take it from the cache, which
            // reads the file again if it changed since
            if (path != null && _ifcPreload != null && _ifcPreloadPath == path) _ifcPreload.Wait();
            Domain.Ifc.IfcFileData file = path != null ? LoadIfcFile(path, out fileError) : null;

            var options = new IfcWallBuildOptions { File = file };
            if (_wallCutElevM is double cut)
            {
                // Keep the walls the floor's cut plane passes through
                double level = _wallLevelElevM ?? cut - options.ProbeHeightM;
                options.LevelElevationM = level;
                options.ProbeHeightM = cut - level;
            }
            IfcWallBuildResult built = IfcWallBuilder.Build(linkWalls, options);

            string fileNote = fileError != null ? $"IFC file unreadable ({fileError})"
                : path == null ? "no original IFC file"
                : built.FileStatus;
            _lastIfcReport = built.Summary() + (fileNote.Length > 0 ? "; " + fileNote : "");
            FileLogger.Log($"IFC walls from '{_selectedLink.LinkName}': {_lastIfcReport}" +
                (file != null ? $"; file {file.Schema}, {file.Walls.Count} walls, unit {file.LengthUnitM} m" +
                    (file.Warnings.Count > 0 ? ", " + string.Join("; ", file.Warnings) : "") : ""));
            return built.Groups;
        }

        // The floor walls are detected on: the cut plane elevation they must pass through, and the floor's level
        // (metres). Taken from the active plan view by Detect walls and kept for Refresh; null = every storey.
        private double? _wallCutElevM;
        private double? _wallLevelElevM;
        private string _wallLevelName;

        /// <summary>
        /// Sets the floor walls are detected on: the active plan view's level and view-range cut plane, else
        /// <see cref="AnalysisLevelElevation"/> cut at listener height, else every storey.
        /// </summary>
        private void ResolveWallFloor()
        {
            Autodesk.Revit.DB.View view = _uiApp.ActiveUIDocument?.ActiveView;
            if (RevitDataCollector.TryGetPlanCut(view, out string name, out double levelM, out double cutM))
            {
                _wallLevelName = name;
                _wallLevelElevM = levelM;
                _wallCutElevM = cutM;
                return;
            }
            _wallLevelName = null;
            _wallLevelElevM = AnalysisLevelElevation();
            _wallCutElevM = _wallLevelElevM + 1.2;
        }

        /// <summary>"on 10. korrus (cut at 31.20 m)" for the status line; empty when every storey is read.</summary>
        private string WallFloorNote() =>
            _wallCutElevM is double cut
                ? $" on {(_wallLevelName ?? $"the floor at {_wallLevelElevM:F2} m")} (cut at {cut:F2} m)"
                : "";

        /// <summary>
        /// Without picked boundary lines, the boundary is the outline of the detected walls, on their floor.
        /// </summary>
        private bool ApplyWallBoundary(List<WallLineGroup> groups)
        {
            if (_boundaryLineIds.Count > 0) return false;
            double floor = _wallLevelElevM
                ?? groups.SelectMany(g => g.Segments).Select(s => s.BaseElevationM).DefaultIfEmpty(0).Min();
            RoomPolygon boundary = JobInputBuilder.BoundaryFromWallGroups(groups, floor);
            if (boundary == null) return false;
            DetectedRooms.Clear();
            DetectedRooms.Add(boundary);
            FileLogger.Log($"Boundary from walls: {boundary.Vertices.Count} pts, area={boundary.Area:F1}m², floorElev={floor:F3}m");
            return true;
        }

        /// <summary>
        /// Floor level the walls are taken at: the boundary's, else the speakers' most common level, else none
        /// (every storey's walls).
        /// </summary>
        private double? AnalysisLevelElevation()
        {
            if (DetectedRooms.Count > 0) return DetectedRooms[0].FloorElevationM;
            var levels = SpeakerGroups.SelectMany(g => g.GetGroup().Instances)
                .Where(i => !string.IsNullOrEmpty(i.LevelName)).Select(i => i.LevelElevationM).ToList();
            if (levels.Count == 0) return null;
            return levels.GroupBy(e => e).OrderByDescending(g => g.Count()).First().Key;
        }

        private string _speakerCategoryName = "OST_DataDevices";
        public string SpeakerCategoryName
        {
            get => _speakerCategoryName;
            set { _speakerCategoryName = value; OnPropertyChanged(nameof(SpeakerCategoryName)); }
        }

        private ObservableCollection<RoomPolygon> _detectedRooms = new ObservableCollection<RoomPolygon>();
        public ObservableCollection<RoomPolygon> DetectedRooms
        {
            get => _detectedRooms;
            set { _detectedRooms = value; OnPropertyChanged(nameof(DetectedRooms)); }
        }

        private ObservableCollection<WallLineGroupViewModel> _wallLineGroups = new ObservableCollection<WallLineGroupViewModel>();
        public ObservableCollection<WallLineGroupViewModel> WallLineGroups
        {
            get => _wallLineGroups;
            set { _wallLineGroups = value; OnPropertyChanged(nameof(WallLineGroups)); }
        }

        private WallLineGroupViewModel _selectedWallGroup;
        /// <summary>The walls whose sound insulation is shown per band under the table.</summary>
        public WallLineGroupViewModel SelectedWallGroup
        {
            get => _selectedWallGroup;
            set
            {
                if (ReferenceEquals(_selectedWallGroup, value)) return;
                _selectedWallGroup = value;
                OnPropertyChanged(nameof(SelectedWallGroup));
            }
        }

        /// <summary>Gives the selected walls the R values in <paramref name="text"/> (copied from a datasheet or test report).</summary>
        public void PasteWallInsulation(string text)
        {
            WallLineGroupViewModel row = SelectedWallGroup;
            if (row == null) return;
            double[] bands = WallInsulation.Parse(text, out string error);
            if (bands == null) { StatusMessage = error; return; }
            ChangeWallInsulation(row, bands, $"'{row.LineStyleName}' takes the pasted values: Rw {WallInsulation.Rating(bands)}.");
        }

        /// <summary>Gives the selected walls their wall type's values again.</summary>
        public void ResetWallInsulation()
        {
            if (SelectedWallGroup != null)
                ChangeWallInsulation(SelectedWallGroup, null, $"'{SelectedWallGroup.LineStyleName}' uses its wall type's values again.");
        }

        private void ChangeWallInsulation(WallLineGroupViewModel row, double[] bands, string message)
        {
            double[] before = row.GetGroup().InsulationByBand;
            row.SetInsulation(bands);
            OfferUndo(message, "Undo", () =>
            {
                row.SetInsulation(before);
                StatusMessage = "Sound insulation restored.";
            });
        }

        /// <summary>
        /// Let the user pick detail lines in Revit that form a closed boundary.
        /// The lines are stitched into a polygon and used as the analysis area.
        /// </summary>
        public void SelectBoundary(Action hideWindow, Action showWindow)
        {
            Document doc = _uiApp.ActiveUIDocument?.Document;
            if (doc == null) { StatusMessage = "No active document."; return; }

            IList<Autodesk.Revit.DB.Reference> pickedRefs = null;
            try
            {
                hideWindow();
                pickedRefs = _uiApp.ActiveUIDocument.Selection.PickObjects(
                    Autodesk.Revit.UI.Selection.ObjectType.Element,
                    new DetailLineSelectionFilter(),
                    "Select detail lines representing walls. Press Finish when done.");
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                showWindow();
                StatusMessage = "Boundary selection cancelled.";
                return;
            }
            catch (Exception ex)
            {
                showWindow();
                StatusMessage = $"Pick failed: {ex.Message}";
                return;
            }

            showWindow();

            if (pickedRefs == null || pickedRefs.Count < 3)
            {
                StatusMessage = "Need at least 3 lines to form walls.";
                return;
            }

            var ids = pickedRefs.Select(r => RevitCompat.GetIdValue(r.ElementId)).ToList();
            List<WallLineGroup> groups = new RevitDataCollector(doc).ReadBoundaryLines(ids, out List<int> found, out double lineZ);
            if (groups.Count == 0)
            {
                StatusMessage = "No wall segments extracted.";
                return;
            }

            // Line styles traced before keep the wall type and height set for them
            ModelSync.KeepWallSettings(WallLineGroups.Select(w => w.GetGroup()), groups);
            _wallsDetected = false;
            ApplyBoundaryLines(groups, lineZ, found, replaceWalls: true);
            MarkLayoutFromCurrentProject();
            string roomNote = RefreshSelectedRoom(doc, wallsChangedOnly: true);

            // Auto-persist so walls survive window close/reopen
            SaveSettingsCore();
            RefreshPreflight();
            ReadRoomsFromModel(quiet: true);
            RoomPolygon boundary = DetectedRooms[0];
            StatusMessage = $"Boundary selected: {boundary.Area:F0} m², {WallLineGroups.Count} line style(s), " +
                $"{groups.Sum(g => g.SegmentCount)} segments." + (roomNote != null ? " " + roomNote + "." : "");
        }

        /// <summary>
        /// Makes the boundary the convex hull of <paramref name="groups"/> and, with
        /// <paramref name="replaceWalls"/>, the walls the line groups. <paramref name="lineIds"/> are the
        /// lines they were read from, so Refresh can read them again.
        /// </summary>
        private void ApplyBoundaryLines(List<WallLineGroup> groups, double lineZ, List<int> lineIds, bool replaceWalls)
        {
            if (replaceWalls)
            {
                WallLineGroups.Clear();
                foreach (var grp in groups)
                    WallLineGroups.Add(new WallLineGroupViewModel(grp));
            }

            // Floor elevation: prefer speaker level elevation if available
            double elevM = lineZ;
            var allSpeakers = SpeakerGroups.SelectMany(g => g.GetGroup().Instances).ToList();
            var speakersWithLevel = allSpeakers.Where(s => !string.IsNullOrEmpty(s.LevelName)).ToList();
            if (speakersWithLevel.Count > 0)
            {
                elevM = speakersWithLevel
                    .Select(s => s.LevelElevationM)
                    .GroupBy(e => e)
                    .OrderByDescending(g => g.Count())
                    .First().Key;
            }

            // The boundary: the lines' own outline when they close (concave buildings stay concave), else their hull
            List<Vec2> hull = JobInputBuilder.BoundaryFromWalls(groups.SelectMany(g => g.Segments).ToList());
            var boundary = new RoomPolygon
            {
                Vertices = hull,
                FloorElevationM = elevM,
                Name = "Boundary"
            };

            FileLogger.Log($"Boundary: {groups.Sum(g => g.SegmentCount)} wall segments from {lineIds.Count} lines, " +
                $"hull={hull.Count} pts, area={boundary.Area:F1}m², floorElev={elevM:F3}m");

            DetectedRooms.Clear();
            DetectedRooms.Add(boundary);
            _boundaryLineIds = lineIds.ToList();
        }

        /// <summary>
        /// Auto-collect Wall elements from the host document and the selected linked model,
        /// group them by wall type, estimate STC from thickness and type name, and populate
        /// WallLineGroups. The user can then review and override the wall types and their insulation.
        /// </summary>
        public void AutoDetectWalls()
        {
            Document doc = _uiApp.ActiveUIDocument?.Document;
            if (doc == null) { StatusMessage = "No active document."; return; }

            ResolveWallFloor();
            List<WallLineGroup> allGroups = DetectWallGroups(doc);
            if (allGroups.Count == 0)
            {
                StatusMessage = $"No wall elements found{WallFloorNote()}." + (_lastIfcReport != null ? $" IFC link: {_lastIfcReport}." : "");
                return;
            }

            // Wall types detected before keep the rating and height set for them
            ModelSync.KeepWallSettings(WallLineGroups.Select(w => w.GetGroup()), allGroups);
            WallLineGroups.Clear();
            foreach (var grp in allGroups)
                WallLineGroups.Add(new WallLineGroupViewModel(grp));
            _wallsDetected = true;
            bool boundaryFromWalls = ApplyWallBoundary(allGroups);
            MarkLayoutFromCurrentProject();
            string roomNote = RefreshSelectedRoom(doc, wallsChangedOnly: true);

            int totalSegs = allGroups.Sum(g => g.SegmentCount);
            FileLogger.Log($"AutoDetectWalls: {WallLineGroups.Count} types, {totalSegs} segments{WallFloorNote()}");

            // Auto-persist so walls survive window close/reopen
            SaveSettingsCore();
            RefreshPreflight();
            ReadRoomsFromModel(quiet: true);
            StatusMessage = $"Detected {WallLineGroups.Count} wall type(s), {totalSegs} segment(s){WallFloorNote()}" +
                (_lastIfcReport != null ? $" ({_lastIfcReport})" : "") +
                (boundaryFromWalls ? $"; boundary {DetectedRooms[0].Area:F0} m² from the walls" : "") +
                (roomNote != null ? "; " + roomNote : "") +
                ". Check the wall types in the table.";
        }

        /// <summary>The Wall elements of the host and the selected linked model, one group per wall type.</summary>
        private List<WallLineGroup> DetectWallGroups(Document doc)
        {
            var collector = new RevitDataCollector(doc);
            var allGroups = new List<WallLineGroup>();
            _lastIfcReport = null;
            allGroups.AddRange(collector.GetHostWallGroups(_wallCutElevM));
            if (SelectedLink != null && SelectedLink.IsValid)
            {
                // An IFC link's walls are shapes, read by the IFC path (with its doors, windows and columns)
                if (SelectedLink.IsIfc) allGroups.AddRange(DetectIfcWallGroups(collector));
                else allGroups.AddRange(collector.GetLinkWallGroups(SelectedLink.LinkInstanceId, _wallCutElevM));
            }
            return allGroups;
        }

        // Detail lines the boundary was traced from, and whether the walls came from "Detect walls"
        // instead of those lines: what Refresh reads again.
        private List<int> _boundaryLineIds = new List<int>();
        private bool _wallsDetected;

        /// <summary>True when the boundary or walls came from the model and can be read again.</summary>
        public bool CanRefreshLayout => _boundaryLineIds.Count > 0 || _wallsDetected;

        /// <summary>
        /// Reads the boundary lines (and detected walls) again so moved, extended or deleted lines show up,
        /// keeping the wall type and height set for each line style / wall type.
        /// </summary>
        public void RefreshLayoutFromModel()
        {
            Document doc = _uiApp.ActiveUIDocument?.Document;
            if (doc == null) { StatusMessage = "No active document."; return; }
            if (!CanRefreshLayout)
            {
                StatusMessage = "Nothing to refresh: select the boundary or detect the walls first.";
                return;
            }
            if (!FromCurrentProject(_layoutProjectKey, _layoutProjectName, "boundary", out string why))
            {
                StatusMessage = why;
                return;
            }

            var walls = WallLineGroups.ToList();
            var rooms = DetectedRooms.ToList();
            var lineIds = _boundaryLineIds.ToList();
            bool detected = _wallsDetected;
            RoomSelection pickedRoom = _selectedRoom?.Clone();
            var previous = walls.Select(w => w.GetGroup()).ToList();
            var parts = new List<string>();

            if (_boundaryLineIds.Count > 0)
            {
                List<WallLineGroup> groups = new RevitDataCollector(doc).ReadBoundaryLines(_boundaryLineIds, out List<int> found, out double lineZ);
                if (groups.Count == 0)
                {
                    // Keep the last boundary; the detected walls can still be refreshed
                    if (!_wallsDetected)
                    {
                        StatusMessage = "None of the boundary lines are in the model any more. Select the boundary again.";
                        return;
                    }
                    parts.Add("boundary lines deleted (boundary kept; select it again)");
                }
                else
                {
                    int lost = _boundaryLineIds.Count - found.Count;
                    if (!_wallsDetected) ModelSync.KeepWallSettings(previous, groups);
                    ApplyBoundaryLines(groups, lineZ, found, replaceWalls: !_wallsDetected);
                    parts.Add($"boundary {DetectedRooms[0].Area:F0} m² from {found.Count} line(s)" +
                        (lost > 0 ? $", {lost} deleted line(s) dropped" : ""));
                }
            }

            if (_wallsDetected)
            {
                // The floor the walls were detected on (after a window reopen: the active plan's)
                if (_wallCutElevM == null) ResolveWallFloor();
                List<WallLineGroup> groups = DetectWallGroups(doc);
                ModelSync.KeepWallSettings(previous, groups);
                WallLineGroups.Clear();
                foreach (var grp in groups)
                    WallLineGroups.Add(new WallLineGroupViewModel(grp));
                parts.Add($"{groups.Count} wall type(s), {groups.Sum(g => g.SegmentCount)} segment(s){WallFloorNote()}" +
                    (_lastIfcReport != null ? $" ({_lastIfcReport})" : ""));
                if (ApplyWallBoundary(groups)) parts.Add($"boundary {DetectedRooms[0].Area:F0} m² from the walls");
            }

            string roomNote = RefreshSelectedRoom(doc, wallsChangedOnly: false);
            if (roomNote != null) parts.Add(roomNote);

            SaveSettingsCore();
            RefreshPreflight();
            ReadRoomsFromModel(quiet: true);
            OfferUndo("Refreshed from the model: " + string.Join("; ", parts) + ". Wall types kept.", "Undo", () =>
            {
                WallLineGroups.Clear();
                foreach (var w in walls) WallLineGroups.Add(w);
                DetectedRooms.Clear();
                foreach (var r in rooms) DetectedRooms.Add(r);
                _boundaryLineIds = lineIds;
                _wallsDetected = detected;
                SetSelectedRoom(pickedRoom);
                SaveSettingsCore();
                RefreshPreflight();
                StatusMessage = "Boundary and walls restored.";
            });
        }

        /// <summary>
        /// False (with the reason) when <paramref name="what"/> was taken from another project than the
        /// active one: its element ids mean nothing here.
        /// </summary>
        private bool FromCurrentProject(string key, string name, string what, out string why)
        {
            why = null;
            CurrentProject(out string currentKey, out _);
            if (string.IsNullOrEmpty(key) || string.Equals(key, currentKey, StringComparison.OrdinalIgnoreCase)) return true;
            why = $"The {what} comes from '{name}'. Open that project to refresh it, or pick again here.";
            return false;
        }

        /// <summary>
        /// Clear all selected walls and the boundary polygon so the user can pick fresh ones.
        /// The status line offers Undo for a while instead of asking first.
        /// </summary>
        public void ClearWalls()
        {
            if (WallLineGroups.Count == 0 && DetectedRooms.Count == 0) return;
            var walls = WallLineGroups.ToList();
            var rooms = DetectedRooms.ToList();
            var lineIds = _boundaryLineIds;
            bool detected = _wallsDetected;
            RoomSelection pickedRoom = _selectedRoom;
            string key = _layoutProjectKey, name = _layoutProjectName;

            WallLineGroups.Clear();
            DetectedRooms.Clear();
            _boundaryLineIds = new List<int>();
            _wallsDetected = false;
            SetSelectedRoom(null);
            _layoutProjectKey = _layoutProjectName = null;
            SaveSettingsCore();
            RefreshPreflight();

            OfferUndo("Boundary and walls cleared.", "Undo", () =>
            {
                foreach (var w in walls) WallLineGroups.Add(w);
                foreach (var r in rooms) DetectedRooms.Add(r);
                _boundaryLineIds = lineIds;
                _wallsDetected = detected;
                SetSelectedRoom(pickedRoom);
                _layoutProjectKey = key;
                _layoutProjectName = name;
                SaveSettingsCore();
                RefreshPreflight();
                StatusMessage = "Boundary and walls restored.";
            });
        }

        // ========================= CALCULATION ROOM =========================

        // The room the calculation is limited to (null = the whole boundary)
        private RoomSelection _selectedRoom;

        /// <summary>True when the calculation is limited to one picked room.</summary>
        public bool HasSelectedRoom => _selectedRoom != null;

        /// <summary>"101 Office, 24 m²" or "Whole boundary", for the Model page.</summary>
        public string SelectedRoomSummary =>
            _selectedRoom == null ? "Whole boundary" : _selectedRoom.Summary;

        private void SetSelectedRoom(RoomSelection room)
        {
            _selectedRoom = room;
            OnPropertyChanged(nameof(HasSelectedRoom));
            OnPropertyChanged(nameof(SelectedRoomSummary));
        }

        /// <summary>
        /// Lets the user click inside a room in the plan; the calculation is then limited to that room's listener
        /// points. The room is the Revit Room there (host model, then the linked Revit model), else the room the
        /// walls enclose around the point. Without a boundary yet, the room becomes the boundary as well.
        /// </summary>
        public void PickCalculationRoom(Action hideWindow, Action showWindow)
        {
            UIDocument uidoc = _uiApp.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null) { StatusMessage = "No active document."; return; }

            XYZ picked;
            try
            {
                hideWindow();
                picked = uidoc.Selection.PickPoint(Autodesk.Revit.UI.Selection.ObjectSnapTypes.None,
                    "Click inside the room to calculate. Press Esc to cancel.");
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                showWindow();
                StatusMessage = "Room selection cancelled.";
                return;
            }
            catch (Exception ex)
            {
                showWindow();
                StatusMessage = "Open a floor plan to pick the room in" + (ex is Autodesk.Revit.Exceptions.InvalidOperationException ? "." : $" ({ex.Message}).");
                return;
            }
            showWindow();

            var point = new Vec2(UnitConversion.FtToM(picked.X), UnitConversion.FtToM(picked.Y));
            double floorM = RevitDataCollector.TryGetPlanCut(uidoc.ActiveView, out _, out double levelM, out _)
                ? levelM
                : DetectedRooms.Count > 0 ? DetectedRooms[0].FloorElevationM : UnitConversion.FtToM(picked.Z);

            RoomSelection room = FindRoomAt(doc, point, floorM);
            if (room == null)
            {
                StatusMessage = WallLineGroups.Count == 0
                    ? "No room there. Place Revit rooms in the model, or detect the walls first so the room can be found from them."
                    : "No room there: the point is in no Revit room and the walls don't close around it.";
                return;
            }

            RoomSelection previous = _selectedRoom;
            bool boundaryAdded = false;
            if (DetectedRooms.Count == 0)
            {
                // No boundary yet: the room is the whole layout
                RoomPolygon boundary = room.Polygon.Clone();
                boundary.Name = "Boundary";
                DetectedRooms.Add(boundary);
                boundaryAdded = true;
            }
            MarkLayoutFromCurrentProject();
            SetSelectedRoom(room);
            SaveSettingsCore();
            RefreshPreflight();
            if (boundaryAdded) ReadRoomsFromModel(quiet: true);
            FileLogger.Log($"Calculation room: '{room.Name}' ({room.Source}, id {room.ElementId}, link {room.LinkInstanceId}), " +
                $"{room.Polygon.Area:F1} m², picked at ({point.X:F2}, {point.Y:F2})");

            OfferUndo($"Calculating only in {room.Summary}" +
                (room.Source == RoomSelectionSource.Walls ? " (found from the walls)" : "") +
                (boundaryAdded ? "; it is also the boundary" : "") + ".", "Undo", () =>
            {
                if (boundaryAdded) DetectedRooms.Clear();
                SetSelectedRoom(previous);
                SaveSettingsCore();
                RefreshPreflight();
                StatusMessage = previous == null ? "Calculating the whole boundary again." : $"Calculating only in {previous.Summary}.";
            });
        }

        /// <summary>Drops the picked room: the whole boundary is calculated again.</summary>
        public void CalculateWholeBoundary()
        {
            if (_selectedRoom == null) return;
            RoomSelection previous = _selectedRoom;
            SetSelectedRoom(null);
            SaveSettingsCore();
            RefreshPreflight();
            OfferUndo("Calculating the whole boundary.", "Undo", () =>
            {
                SetSelectedRoom(previous);
                SaveSettingsCore();
                RefreshPreflight();
                StatusMessage = $"Calculating only in {previous.Summary}.";
            });
        }

        /// <summary>The Revit Room at <paramref name="point"/>, else the room the enclosing walls form around it.</summary>
        private RoomSelection FindRoomAt(Document doc, Vec2 point, double floorM)
        {
            int linkId = SelectedLink != null && SelectedLink.IsValid && !SelectedLink.IsIfc ? SelectedLink.LinkInstanceId : 0;
            // Rooms are looked up a metre above their floor: inside the room's height, clear of the floor slab
            RoomSelection room = new RevitDataCollector(doc).FindRevitRoomAt(point, floorM + 1.0, linkId);
            if (room == null)
            {
                RoomPolygon walled = JobInputBuilder.RoomAtPoint(EnclosingSegments(), point, floorM);
                if (walled != null)
                {
                    walled.Name = $"Room at {point.X:F1}, {point.Y:F1}";
                    room = new RoomSelection { Name = walled.Name, Source = RoomSelectionSource.Walls, Polygon = walled };
                }
            }
            if (room != null)
            {
                room.PickX = point.X;
                room.PickY = point.Y;
            }
            return room;
        }

        /// <summary>The wall segments that close off rooms (as the calculation splits the boundary with).</summary>
        private List<WallSegment2D> EnclosingSegments() =>
            WallLineGroups.Select(w => w.GetGroup()).Where(g => JobInputBuilder.IsEnclosing(g)).SelectMany(g => g.Segments).ToList();

        /// <summary>
        /// Reads the picked room again after the walls or the model changed: a Revit room by its id (else at the
        /// picked point), a wall room from the current walls. With <paramref name="wallsChangedOnly"/>, a Revit
        /// room is left as it is. Returns a note for the status line, or null when nothing was picked. A room that
        /// is no longer found keeps its last outline.
        /// </summary>
        private string RefreshSelectedRoom(Document doc, bool wallsChangedOnly)
        {
            RoomSelection old = _selectedRoom;
            if (old == null) return null;
            if (wallsChangedOnly && old.Source == RoomSelectionSource.RevitRoom) return null;

            double floorM = old.Polygon?.FloorElevationM ?? (DetectedRooms.Count > 0 ? DetectedRooms[0].FloorElevationM : 0);
            RoomSelection fresh = null;
            if (old.Source == RoomSelectionSource.RevitRoom && old.ElementId != 0)
                fresh = new RevitDataCollector(doc).ReadRevitRoom(old.ElementId, old.LinkInstanceId);
            if (fresh == null)
                fresh = FindRoomAt(doc, old.PickPoint, floorM);
            if (fresh == null)
                return $"{old.Name} not found any more (last outline kept; pick the room again)";

            fresh.PickX = old.PickX;
            fresh.PickY = old.PickY;
            SetSelectedRoom(fresh);
            return $"room {fresh.Summary}";
        }

        /// <summary>
        /// Computes the convex hull of a set of 2D points (Andrew's monotone chain).
        /// Returns vertices in CCW order.
        /// </summary>
        private static List<Vec2> ConvexHull(List<Vec2> points)
            => JobInputBuilder.ConvexHull(points);

        // ========================= SPEAKERS TAB =========================

        private ObservableCollection<SpeakerGroupViewModel> _speakerGroups = new ObservableCollection<SpeakerGroupViewModel>();
        public ObservableCollection<SpeakerGroupViewModel> SpeakerGroups
        {
            get => _speakerGroups;
            set { _speakerGroups = value; OnPropertyChanged(nameof(SpeakerGroups)); }
        }

        private List<SpeakerProfileMapping> _savedMappings = new List<SpeakerProfileMapping>();

        /// <summary>
        /// ElementIds of speakers the user has picked in the Revit viewport.
        /// When non-empty, only these speakers are used for the computation.
        /// </summary>
        private ObservableCollection<int> _pickedSpeakerIds = new ObservableCollection<int>();
        public ObservableCollection<int> PickedSpeakerIds
        {
            get => _pickedSpeakerIds;
            set { _pickedSpeakerIds = value; OnPropertyChanged(nameof(PickedSpeakerIds)); OnPropertyChanged(nameof(PickedSpeakerSummary)); }
        }

        public string PickedSpeakerSummary =>
            _pickedSpeakerIds.Count == 0
                ? "No speakers selected"
                : $"{_pickedSpeakerIds.Count} speaker(s) selected";

        /// <summary>
        /// Let the user pick a speaker element in the Revit viewport.
        /// The window must be hidden during PickObject so the user can interact with Revit.
        /// </summary>
        public void PickSpeaker(Action hideWindow, Action showWindow)
        {
            Document doc = _uiApp.ActiveUIDocument?.Document;
            if (doc == null) { StatusMessage = "No active document."; return; }

            IList<Autodesk.Revit.DB.Reference> pickedRefs = null;
            try
            {
                hideWindow();
                BuiltInCategory pickCat = RevitDataCollector.ParseCategory(SpeakerCategoryName);
                pickedRefs = _uiApp.ActiveUIDocument.Selection.PickObjects(
                    Autodesk.Revit.UI.Selection.ObjectType.Element,
                    new CategorySelectionFilter(pickCat),
                    "Select speaker elements in the model. Press Finish when done.");
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                showWindow();
                StatusMessage = "Speaker pick cancelled.";
                return;
            }
            catch (Exception ex)
            {
                showWindow();
                StatusMessage = $"Pick failed: {ex.Message}";
                return;
            }

            showWindow();

            if (pickedRefs == null || pickedRefs.Count == 0)
            {
                StatusMessage = "No elements selected.";
                return;
            }

            var pickedIds = pickedRefs.Select(r => RevitCompat.GetIdValue(r.ElementId)).Distinct().ToList();
            SpeakerSyncResult result = AddSpeakers(doc, pickedIds, out int skipped);

            int gone = result.MissingIds.Count - skipped;
            string msg = $"{result.Added} speaker(s) added.";
            if (skipped > 0) msg += $" {skipped} non-speaker element(s) ignored.";
            if (gone > 0) msg += $" {gone} deleted speaker(s) removed.";
            msg += FamilyDataNote(result) + $" {PickedSpeakerSummary}";
            StatusMessage = msg;
        }

        /// <summary>
        /// Adds every speaker of the category that stands inside the boundary on its level, without picking in the view.
        /// Speakers already in the list stay, also those outside.
        /// </summary>
        public void AddSpeakersInBoundary()
        {
            Document doc = _uiApp.ActiveUIDocument?.Document;
            if (doc == null) { StatusMessage = "No active document."; return; }
            var boundary = DetectedRooms.Where(r => r.Vertices.Count >= 3).ToList();
            if (boundary.Count == 0)
            {
                StatusMessage = "Select the boundary on the Model page first: this adds the speakers inside it.";
                return;
            }
            if (!FromCurrentProject(_layoutProjectKey, _layoutProjectName, "boundary", out string why))
            {
                StatusMessage = why;
                return;
            }

            var before = SpeakerGroups.ToList();
            var beforeIds = _pickedSpeakerIds.ToList();
            string key = _speakersProjectKey, name = _speakersProjectName;

            var families = new HashSet<string>(SpeakerGroups.Select(g => g.FamilyName));
            List<SpeakerInstance> found = new RevitDataCollector(doc).FindSpeakers(
                RevitDataCollector.ParseCategory(SpeakerCategoryName), families, AbLineParameterName, out int otherDevices);
            List<SpeakerInstance> inside = SpeakerFinder.InsideBoundary(found, boundary, out int otherLevels);
            FileLogger.Log($"AddSpeakersInBoundary: {found.Count} speakers in the model, {inside.Count} inside, " +
                $"{otherLevels} inside in plan on other levels, {otherDevices} other devices");

            string category = SpeakerCategoryOptions.FirstOrDefault(c => c.Key == SpeakerCategoryName)?.Label ?? SpeakerCategoryName;
            if (inside.Count == 0)
            {
                StatusMessage = found.Count == 0
                    ? $"No speaker families found in {category}. Check the category, or pick one speaker first so its family is known."
                    : otherLevels > 0
                        ? $"No speakers inside the boundary on its level ({otherLevels} on other levels)."
                        : $"None of the model's {found.Count} speakers is inside the boundary.";
                return;
            }

            SpeakerSyncResult result = AddSpeakers(doc, inside.Select(s => s.ElementId).ToList(), out _);
            string msg = $"{inside.Count} speaker(s) inside the boundary, {result.Added} added.";
            if (otherLevels > 0) msg += $" {otherLevels} on other levels left out.";
            msg += FamilyDataNote(result);
            OfferUndo(msg, "Undo", () => RestoreSpeakers(before, beforeIds, key, name));
        }

        /// <summary>
        /// Reads the speakers <paramref name="newIds"/> into the list and saves. <paramref name="skipped"/> counts those
        /// that are no speakers (not placed at a point).
        /// </summary>
        private SpeakerSyncResult AddSpeakers(Document doc, List<int> newIds, out int skipped)
        {
            // The speakers already in the list are read again too: they keep their settings and aims. A list
            // from another project is replaced (its element ids mean other elements here); only the type
            // settings carry over.
            bool sameProject = FromCurrentProject(_speakersProjectKey, _speakersProjectName, "speaker list", out _);
            List<SpeakerTypeGroup> current = sameProject
                ? SpeakerGroups.Select(g => g.GetGroup()).ToList()
                : SpeakerGroups.Select(g => new SpeakerTypeGroup { TypeKey = g.TypeKey, Mapping = g.GetMapping(), FamilyData = g.GetGroup().FamilyData }).ToList();
            var wanted = (sameProject ? _pickedSpeakerIds.Union(newIds) : newIds).ToList();
            List<SpeakerInstance> fresh = new RevitDataCollector(doc).CollectSpeakersById(wanted, AbLineParameterName);
            var freshIds = new HashSet<int>(fresh.Select(f => f.ElementId));

            SpeakerSyncResult result = ModelSync.MergeSpeakers(current, fresh, wanted, _savedMappings, sameProject ? _unsavedAims : null, SpeakerLibraryEntries);
            if (!sameProject) _unsavedAims.Clear();
            ApplySpeakerGroups(result.Groups);

            skipped = newIds.Count(id => !freshIds.Contains(id));
            MarkSpeakersFromCurrentProject();
            SaveSettingsCore();
            RefreshPreflight();
            return result;
        }

        /// <summary>What came from the library or the families by itself, for the status line.</summary>
        private static string FamilyDataNote(SpeakerSyncResult result)
        {
            string note = "";
            if (result.FromLibrary > 0) note += $" {result.FromLibrary} type(s) filled in from your speaker library.";
            if (result.FamilyUpdates > 0) note += $" {result.FamilyUpdates} type(s) updated from the family data.";
            return note;
        }

        private void RestoreSpeakers(List<SpeakerGroupViewModel> groups, List<int> ids, string projectKey, string projectName)
        {
            SpeakerGroups.Clear();
            foreach (var g in groups) SpeakerGroups.Add(g);
            _pickedSpeakerIds.Clear();
            foreach (int id in ids) _pickedSpeakerIds.Add(id);
            _speakersProjectKey = projectKey;
            _speakersProjectName = projectName;
            OnPropertyChanged(nameof(PickedSpeakerSummary));
            SaveSettingsCore();
            RefreshPreflight();
            StatusMessage = "Speakers restored.";
        }

        // ========================= SPEAKER LIBRARY =========================

        /// <summary>The user's speaker products, for all projects.</summary>
        public ObservableCollection<SpeakerLibraryEntry> SpeakerLibraryEntries { get; } = new ObservableCollection<SpeakerLibraryEntry>();

        private SpeakerLibraryEntry _selectedLibraryEntry;
        public SpeakerLibraryEntry SelectedLibraryEntry
        {
            get => _selectedLibraryEntry;
            set
            {
                _selectedLibraryEntry = value;
                OnPropertyChanged(nameof(SelectedLibraryEntry));
                OnPropertyChanged(nameof(HasLibraryEntry));
            }
        }

        public bool HasLibraryEntry => _selectedLibraryEntry != null;

        /// <summary>Gives the selected type the selected product's data.</summary>
        public void UseLibraryEntry()
        {
            SpeakerGroupViewModel type = SelectedSpeakerGroup;
            SpeakerLibraryEntry entry = SelectedLibraryEntry;
            if (type == null || entry == null) return;
            SpeakerProfileMapping before = type.GetMapping();
            type.ApplyMapping(SpeakerLibrary.Apply(entry, before));
            OfferUndo($"{type.TypeName} now uses {entry.Name}.", "Undo", () =>
            {
                type.ApplyMapping(before);
                StatusMessage = "Speaker data restored.";
            });
        }

        /// <summary>Stores the selected type's data as a product.</summary>
        public void SaveToLibrary()
        {
            if (SelectedSpeakerGroup == null) return;
            SelectedSpeakerGroup.GetMapping();
            SpeakerLibraryEntry entry = SpeakerLibrary.FromType(SelectedSpeakerGroup.GetGroup());
            bool replaces = SpeakerLibraryEntries.Any(e => string.Equals(e.Name, entry.Name, StringComparison.OrdinalIgnoreCase));
            string msg = replaces ? $"{entry.Name} updated in your library." : $"{entry.Name} saved to your library.";
            if (entry.Model.Length > 0) msg += " New speaker types of this model get its data by themselves.";
            ChangeLibrary(SpeakerLibrary.With(SpeakerLibraryEntries, entry), entry.Name, msg);
        }

        public void DeleteLibraryEntry()
        {
            if (SelectedLibraryEntry == null) return;
            string name = SelectedLibraryEntry.Name;
            ChangeLibrary(SpeakerLibrary.Without(SpeakerLibraryEntries, name), null, $"{name} deleted from your library.");
        }

        private void ChangeLibrary(List<SpeakerLibraryEntry> library, string select, string message)
        {
            var before = SpeakerLibraryEntries.ToList();
            string selectedBefore = SelectedLibraryEntry?.Name;
            if (!SpeakerLibraryStore.Save(library, out string error))
            {
                StatusMessage = $"The speaker library could not be saved: {error}";
                return;
            }
            ShowLibrary(library, select);
            OfferUndo(message, "Undo", () =>
            {
                bool saved = SpeakerLibraryStore.Save(before, out string undoError);
                if (saved) ShowLibrary(before, selectedBefore);
                StatusMessage = saved ? "Speaker library restored." : $"The speaker library could not be saved: {undoError}";
            });
        }

        private void ShowLibrary(List<SpeakerLibraryEntry> library, string select)
        {
            SpeakerLibraryEntries.Clear();
            foreach (SpeakerLibraryEntry e in library) SpeakerLibraryEntries.Add(e);
            SelectedLibraryEntry = SpeakerLibraryEntries.FirstOrDefault(e => e.Name == select);
        }

        /// <summary>
        /// Uses a polar table CSV for the selected type. A file that can't be read is refused with the reason; a type
        /// whose profile would ignore the file (omni, GLL) becomes a ceiling cone.
        /// </summary>
        public void SetDirectivityFile(string path)
        {
            SpeakerGroupViewModel type = SelectedSpeakerGroup;
            if (type == null) return;
            if (!PolarTable.TryLoad(path, out _, out string error))
            {
                StatusMessage = $"{System.IO.Path.GetFileName(path)} can't be used: {error}";
                return;
            }
            bool ignored = type.ProfileSource == ProfileSourceType.SimpleOmni || type.ProfileSource == ProfileSourceType.GllFile;
            if (ignored) type.ProfileSource = ProfileSourceType.SimpleConical;
            type.DirectivityFilePath = path;
            StatusMessage = $"{type.TypeName} uses {System.IO.Path.GetFileName(path)}." +
                (ignored ? " Its profile is now the ceiling cone; choose the wall profile if it hangs on a wall." : "");
        }

        /// <summary>True when there are picked speakers to read again.</summary>
        public bool CanRefreshSpeakers => _pickedSpeakerIds.Count > 0;

        /// <summary>
        /// Reads the picked speakers from the model again: new positions, levels, types and A/B lines.
        /// Type settings and the aim corrections made in the viewer are kept; deleted speakers are dropped.
        /// </summary>
        public void RefreshSpeakersFromModel()
        {
            Document doc = _uiApp.ActiveUIDocument?.Document;
            if (doc == null) { StatusMessage = "No active document."; return; }
            if (!CanRefreshSpeakers)
            {
                StatusMessage = "Nothing to refresh: pick the speakers first.";
                return;
            }
            if (!FromCurrentProject(_speakersProjectKey, _speakersProjectName, "speaker list", out string why))
            {
                StatusMessage = why;
                return;
            }

            var groups = SpeakerGroups.ToList();
            var ids = _pickedSpeakerIds.ToList();
            string key = _speakersProjectKey, name = _speakersProjectName;

            List<SpeakerInstance> fresh = new RevitDataCollector(doc).CollectSpeakersById(ids, AbLineParameterName);
            SpeakerSyncResult result = ModelSync.MergeSpeakers(groups.Select(g => g.GetGroup()), fresh, ids, _savedMappings, _unsavedAims, SpeakerLibraryEntries);
            ApplySpeakerGroups(result.Groups);
            SaveSettingsCore();
            RefreshPreflight();

            var parts = new List<string> { $"{fresh.Count} speaker(s) read", $"{result.Moved} moved" };
            if (result.Retyped > 0) parts.Add($"{result.Retyped} changed type");
            if (result.MissingIds.Count > 0) parts.Add($"{result.MissingIds.Count} deleted (removed)");
            if (result.AimsKept > 0) parts.Add($"{result.AimsKept} aim correction(s) kept");
            if (result.FromLibrary > 0) parts.Add($"{result.FromLibrary} type(s) filled in from the library");
            if (result.FamilyUpdates > 0) parts.Add($"{result.FamilyUpdates} type(s) updated from the family data");
            FileLogger.Log("RefreshSpeakersFromModel: " + string.Join(", ", parts) +
                (result.MissingIds.Count > 0 ? $"; missing ids {string.Join(",", result.MissingIds)}" : ""));

            OfferUndo("Refreshed from the model: " + string.Join(", ", parts) + ". Re-run to update the results.", "Undo",
                () => RestoreSpeakers(groups, ids, key, name));
        }

        /// <summary>
        /// Keeps the settings of every type in the list, so a type that leaves it (all its speakers deleted,
        /// retyped or cleared) gets them back when it returns.
        /// </summary>
        private void RememberMappings()
        {
            foreach (SpeakerGroupViewModel g in SpeakerGroups)
            {
                SpeakerProfileMapping m = g.GetMapping();
                _savedMappings.RemoveAll(x => x.TypeKey == m.TypeKey);
                _savedMappings.Add(m);
            }
        }

        /// <summary>Shows <paramref name="groups"/> as the speaker list; the selected type stays selected.</summary>
        private void ApplySpeakerGroups(List<SpeakerTypeGroup> groups)
        {
            RememberMappings();
            string selectedType = SelectedSpeakerGroup?.TypeKey;
            SpeakerGroups.Clear();
            _pickedSpeakerIds.Clear();
            foreach (SpeakerTypeGroup group in groups)
            {
                SpeakerGroups.Add(new SpeakerGroupViewModel(group));
                foreach (SpeakerInstance inst in group.Instances)
                    _pickedSpeakerIds.Add(inst.ElementId);
            }
            SelectedSpeakerGroup = SpeakerGroups.FirstOrDefault(g => g.TypeKey == selectedType) ?? SpeakerGroups.FirstOrDefault();
            OnPropertyChanged(nameof(PickedSpeakerSummary));
        }

        /// <summary>
        /// Clear the picked speakers. The status line offers Undo for a while instead of asking first.
        /// </summary>
        public void ClearPickedSpeakers()
        {
            if (SpeakerGroups.Count == 0 && _pickedSpeakerIds.Count == 0) return;
            var groups = SpeakerGroups.ToList();
            var ids = _pickedSpeakerIds.ToList();
            string key = _speakersProjectKey, name = _speakersProjectName;

            RememberMappings();
            _pickedSpeakerIds.Clear();
            SpeakerGroups.Clear();
            _speakersProjectKey = _speakersProjectName = null;
            OnPropertyChanged(nameof(PickedSpeakerSummary));
            SaveSettingsCore();
            RefreshPreflight();

            OfferUndo("Speakers cleared.", "Undo", () =>
            {
                foreach (int id in ids) _pickedSpeakerIds.Add(id);
                foreach (var g in groups) SpeakerGroups.Add(g);
                _speakersProjectKey = key;
                _speakersProjectName = name;
                OnPropertyChanged(nameof(PickedSpeakerSummary));
                SaveSettingsCore();
                RefreshPreflight();
                StatusMessage = "Speakers restored.";
            });
        }

        // ========================= GRID TAB =========================

        private double _gridSpacing = 1.0;
        public double GridSpacing
        {
            get => _gridSpacing;
            set { InRange(nameof(GridSpacing), value, 0.1, 10, "m"); _gridSpacing = value; OnPropertyChanged(nameof(GridSpacing)); }
        }

        private double _receiverHeight = 1.2;
        public double ReceiverHeight
        {
            get => _receiverHeight;
            set { InRange(nameof(ReceiverHeight), value, 0, 10, "m"); _receiverHeight = value; OnPropertyChanged(nameof(ReceiverHeight)); }
        }

        private double _boundaryOffset = 0.3;
        public double BoundaryOffset
        {
            get => _boundaryOffset;
            set { InRange(nameof(BoundaryOffset), value, 0, 10, "m"); _boundaryOffset = value; OnPropertyChanged(nameof(BoundaryOffset)); }
        }

        private bool _useMinSplThreshold;
        public bool UseMinSplThreshold
        {
            get => _useMinSplThreshold;
            set { _useMinSplThreshold = value; OnPropertyChanged(nameof(UseMinSplThreshold)); }
        }

        private double _minSplThreshold = 65.0;
        public double MinSplThreshold
        {
            get => _minSplThreshold;
            set { InRange(nameof(MinSplThreshold), value, 0, 150, "dB"); _minSplThreshold = value; OnPropertyChanged(nameof(MinSplThreshold)); }
        }

        private string _abLineParameterName = "";
        public string AbLineParameterName
        {
            get => _abLineParameterName;
            set { _abLineParameterName = value; OnPropertyChanged(nameof(AbLineParameterName)); }
        }

        private double _backgroundNoiseDb = 35.0;
        public double BackgroundNoiseDb
        {
            get => _backgroundNoiseDb;
            set { _backgroundNoiseDb = value; OnPropertyChanged(nameof(BackgroundNoiseDb)); }
        }

        private double _humidity = 50.0;
        public double Humidity
        {
            get => _humidity;
            set { InRange(nameof(Humidity), value, 0, 100, "%"); _humidity = value; OnPropertyChanged(nameof(Humidity)); }
        }

        // --- Floor / ceiling finishes (reflections + RT60 estimate) ---
        public List<SurfaceMaterialInfo> FloorSurfaceOptions => SurfaceMaterialCatalog.FloorOptions;
        public List<SurfaceMaterialInfo> CeilingSurfaceOptions => SurfaceMaterialCatalog.CeilingOptions;

        private SurfaceMaterialInfo _floorSurface =
            SurfaceMaterialCatalog.Find(SurfaceMaterialCatalog.FloorOptions, SurfaceMaterialCatalog.DefaultFloor);
        public SurfaceMaterialInfo FloorSurface
        {
            get => _floorSurface;
            set { _floorSurface = value ?? FloorSurfaceOptions[0]; OnPropertyChanged(nameof(FloorSurface)); }
        }

        private bool _autoRt60PerRoom;
        /// <summary>
        /// When on, each room detected in the boundary gets its own RT60 estimated from its
        /// geometry and materials at run time, instead of the RT60 values entered above.
        /// </summary>
        public bool AutoRt60PerRoom
        {
            get => _autoRt60PerRoom;
            set { _autoRt60PerRoom = value; OnPropertyChanged(nameof(AutoRt60PerRoom)); }
        }

        private int _occupants;
        /// <summary>People in the room: their absorption shortens the estimated RT60.</summary>
        public int Occupants
        {
            get => _occupants;
            set { _occupants = Math.Max(0, value); OnPropertyChanged(nameof(Occupants)); }
        }

        private SurfaceMaterialInfo _ceilingSurface =
            SurfaceMaterialCatalog.Find(SurfaceMaterialCatalog.CeilingOptions, SurfaceMaterialCatalog.DefaultCeiling);
        public SurfaceMaterialInfo CeilingSurface
        {
            get => _ceilingSurface;
            set { _ceilingSurface = value ?? CeilingSurfaceOptions[0]; OnPropertyChanged(nameof(CeilingSurface)); }
        }

        // --- Per-octave-band RT60 properties ---
        // Valid ranges of the octave-band table
        private const double MinRt60 = 0.05, MaxRt60 = 20, MinNoise = 0, MaxNoise = 130;

        private double _rt60_125 = OctaveBands.DefaultRT60[0];
        public double RT60_125 { get => _rt60_125; set { InRange(nameof(RT60_125), value, MinRt60, MaxRt60, "s"); _rt60_125 = value; OnPropertyChanged(nameof(RT60_125)); } }
        private double _rt60_250 = OctaveBands.DefaultRT60[1];
        public double RT60_250 { get => _rt60_250; set { InRange(nameof(RT60_250), value, MinRt60, MaxRt60, "s"); _rt60_250 = value; OnPropertyChanged(nameof(RT60_250)); } }
        private double _rt60_500 = OctaveBands.DefaultRT60[2];
        public double RT60_500 { get => _rt60_500; set { InRange(nameof(RT60_500), value, MinRt60, MaxRt60, "s"); _rt60_500 = value; OnPropertyChanged(nameof(RT60_500)); } }
        private double _rt60_1k = OctaveBands.DefaultRT60[3];
        public double RT60_1k { get => _rt60_1k; set { InRange(nameof(RT60_1k), value, MinRt60, MaxRt60, "s"); _rt60_1k = value; OnPropertyChanged(nameof(RT60_1k)); } }
        private double _rt60_2k = OctaveBands.DefaultRT60[4];
        public double RT60_2k { get => _rt60_2k; set { InRange(nameof(RT60_2k), value, MinRt60, MaxRt60, "s"); _rt60_2k = value; OnPropertyChanged(nameof(RT60_2k)); } }
        private double _rt60_4k = OctaveBands.DefaultRT60[5];
        public double RT60_4k { get => _rt60_4k; set { InRange(nameof(RT60_4k), value, MinRt60, MaxRt60, "s"); _rt60_4k = value; OnPropertyChanged(nameof(RT60_4k)); } }
        private double _rt60_8k = OctaveBands.DefaultRT60[6];
        public double RT60_8k { get => _rt60_8k; set { InRange(nameof(RT60_8k), value, MinRt60, MaxRt60, "s"); _rt60_8k = value; OnPropertyChanged(nameof(RT60_8k)); } }

        // --- Per-octave-band background noise properties ---
        private double _noise_125 = OctaveBands.DefaultBackgroundNoise[0];
        public double Noise_125 { get => _noise_125; set { InRange(nameof(Noise_125), value, MinNoise, MaxNoise, "dB"); _noise_125 = value; OnPropertyChanged(nameof(Noise_125)); } }
        private double _noise_250 = OctaveBands.DefaultBackgroundNoise[1];
        public double Noise_250 { get => _noise_250; set { InRange(nameof(Noise_250), value, MinNoise, MaxNoise, "dB"); _noise_250 = value; OnPropertyChanged(nameof(Noise_250)); } }
        private double _noise_500 = OctaveBands.DefaultBackgroundNoise[2];
        public double Noise_500 { get => _noise_500; set { InRange(nameof(Noise_500), value, MinNoise, MaxNoise, "dB"); _noise_500 = value; OnPropertyChanged(nameof(Noise_500)); } }
        private double _noise_1k = OctaveBands.DefaultBackgroundNoise[3];
        public double Noise_1k { get => _noise_1k; set { InRange(nameof(Noise_1k), value, MinNoise, MaxNoise, "dB"); _noise_1k = value; OnPropertyChanged(nameof(Noise_1k)); } }
        private double _noise_2k = OctaveBands.DefaultBackgroundNoise[4];
        public double Noise_2k { get => _noise_2k; set { InRange(nameof(Noise_2k), value, MinNoise, MaxNoise, "dB"); _noise_2k = value; OnPropertyChanged(nameof(Noise_2k)); } }
        private double _noise_4k = OctaveBands.DefaultBackgroundNoise[5];
        public double Noise_4k { get => _noise_4k; set { InRange(nameof(Noise_4k), value, MinNoise, MaxNoise, "dB"); _noise_4k = value; OnPropertyChanged(nameof(Noise_4k)); } }
        private double _noise_8k = OctaveBands.DefaultBackgroundNoise[6];
        public double Noise_8k { get => _noise_8k; set { InRange(nameof(Noise_8k), value, MinNoise, MaxNoise, "dB"); _noise_8k = value; OnPropertyChanged(nameof(Noise_8k)); } }

        private double[] GetRT60Array() => new[] { _rt60_125, _rt60_250, _rt60_500, _rt60_1k, _rt60_2k, _rt60_4k, _rt60_8k };
        private double[] GetNoiseArray() => new[] { _noise_125, _noise_250, _noise_500, _noise_1k, _noise_2k, _noise_4k, _noise_8k };

        /// <summary>
        /// Auto-estimate RT60 from detected room geometry and wall absorption preset
        /// using the Eyring-Norris formula. Populates the 7 per-band RT60 fields.
        /// </summary>
        public void EstimateRT60()
        {
            if (DetectedRooms.Count == 0)
            {
                StatusMessage = "No boundary defined. Click 'Select Boundary' first.";
                return;
            }

            // Same geometry steps as a run: every room's own ceiling height, and how much of the boundary is backed by
            // (non-opening) wall lines.
            List<RoomPolygon> parts = RoomsWithSettings();
            var rooms = DetectedRooms.Select(r => r.Clone()).ToList();
            RoomDetector.ComputeEnclosureRatios(rooms, EnclosingSegments());

            double floorArea = rooms.Sum(r => r.Area);
            double perimeter = rooms.Sum(r => r.Perimeter);
            double covered = rooms.Sum(r => r.WallCoverageM);
            // The height that gives the rooms' total volume
            double partsArea = parts.Sum(r => r.EffectiveAreaM2);
            double ceilingH = partsArea <= 0 ? SPLCalculator.DefaultCeilingHeightM : parts.Sum(r => r.EffectiveAreaM2 *
                (r.CeilingHeightM > 0.5 ? r.CeilingHeightM : SPLCalculator.DefaultCeilingHeightM)) / partsArea;

            // Every wall line counts with its type's surface material ("Open" absorbs fully)
            var wallLines = WallLineGroups
                .Select(w => w.GetGroup())
                .Where(g => g.TotalLengthM > 0)
                .Select(g => (g.TotalLengthM, (g.WallType ?? WallTypeCatalog.Default).AbsorptionByBand))
                .ToList();

            double[] rt60 = Compute.RoomAcoustics.EstimateRt60FromGeometry(
                floorArea, perimeter, ceilingH, wallLines, covered,
                FloorSurface.AbsorptionByBand, CeilingSurface.AbsorptionByBand,
                Occupants, 20.0, Humidity);

            RT60_125 = rt60[0]; RT60_250 = rt60[1]; RT60_500 = rt60[2]; RT60_1k = rt60[3];
            RT60_2k  = rt60[4]; RT60_4k  = rt60[5]; RT60_8k  = rt60[6];

            double open = Math.Max(0, perimeter - covered);
            StatusMessage = $"RT60 estimated (Eyring): {floorArea:F0} m² × {ceilingH:F1} m = {floorArea * ceilingH:F0} m³, " +
                $"{open:F0} m of open boundary, {Occupants} people. 500 Hz RT60 = {rt60[2]:F2} s";
        }

        private void LoadOctaveBandSettings(AnalysisSettings s)
        {
            double[] rt = s.RT60ByBand ?? OctaveBands.DefaultRT60;
            if (rt.Length >= OctaveBands.Count)
            {
                RT60_125 = rt[0]; RT60_250 = rt[1]; RT60_500 = rt[2]; RT60_1k = rt[3];
                RT60_2k = rt[4]; RT60_4k = rt[5]; RT60_8k = rt[6];
            }
            Humidity = s.RelativeHumidityPct;
            Occupants = s.Occupants;
            AutoRt60PerRoom = s.AutoRt60PerRoom;
            FloorSurface = SurfaceMaterialCatalog.Find(SurfaceMaterialCatalog.FloorOptions, s.FloorSurface);
            CeilingSurface = SurfaceMaterialCatalog.Find(SurfaceMaterialCatalog.CeilingOptions, s.CeilingSurface);

            double[] n = s.BackgroundNoiseByBand ?? OctaveBands.DefaultBackgroundNoise;
            if (n.Length >= OctaveBands.Count)
            {
                Noise_125 = n[0]; Noise_250 = n[1]; Noise_500 = n[2]; Noise_1k = n[3];
                Noise_2k = n[4]; Noise_4k = n[5]; Noise_8k = n[6];
            }
        }

        // ========================= RUN TAB =========================

        private bool _isRunning;
        public bool IsRunning
        {
            get => _isRunning;
            set
            {
                _isRunning = value;
                OnPropertyChanged(nameof(IsRunning));
                OnPropertyChanged(nameof(CanRun));
                OnPropertyChanged(nameof(CanEditAreas));
                OnPropertyChanged(nameof(CanDeleteArea));
            }
        }

        /// <summary>Run is possible when nothing is running and the checklist has no blocker (see <see cref="RunBlockedReason"/>).</summary>
        public bool CanRun => !_isRunning && _runBlockedReason == null;

        private SpeakerLineFilterType _speakerLineFilter = SpeakerLineFilterType.Both;
        public SpeakerLineFilterType SpeakerLineFilter
        {
            get => _speakerLineFilter;
            set
            {
                _speakerLineFilter = value;
                OnPropertyChanged(nameof(SpeakerLineFilter));
                OnPropertyChanged(nameof(FilterBoth));
                OnPropertyChanged(nameof(FilterALine));
                OnPropertyChanged(nameof(FilterBLine));
                RefreshPreflight();
            }
        }

        public bool FilterBoth
        {
            get => _speakerLineFilter == SpeakerLineFilterType.Both;
            set { if (value) SpeakerLineFilter = SpeakerLineFilterType.Both; }
        }

        public bool FilterALine
        {
            get => _speakerLineFilter == SpeakerLineFilterType.ALine;
            set { if (value) SpeakerLineFilter = SpeakerLineFilterType.ALine; }
        }

        public bool FilterBLine
        {
            get => _speakerLineFilter == SpeakerLineFilterType.BLine;
            set { if (value) SpeakerLineFilter = SpeakerLineFilterType.BLine; }
        }

        private double _progress;
        public double Progress
        {
            get => _progress;
            set { _progress = value; OnPropertyChanged(nameof(Progress)); OnPropertyChanged(nameof(ProgressPercent)); }
        }

        public string ProgressPercent => $"{_progress * 100:F0}%";

        private string _statusMessage = "Ready";
        public string StatusMessage
        {
            get => _statusMessage;
            set
            {
                // A new message replaces an Undo offer (it no longer describes what the button would undo).
                if (!_offeringUndo) ClearUndo();
                _statusMessage = value;
                OnPropertyChanged(nameof(StatusMessage));
            }
        }

        private string _lastRunSummary = "";
        public string LastRunSummary
        {
            get => _lastRunSummary;
            set { _lastRunSummary = value; OnPropertyChanged(nameof(LastRunSummary)); }
        }

        // ========================= RESULTS TAB =========================

        private AcousticJobOutput _lastOutput;
        public AcousticJobOutput LastOutput
        {
            get => _lastOutput;
            set
            {
                _lastOutput = value;
                OnPropertyChanged(nameof(LastOutput));
                OnPropertyChanged(nameof(HasResults));
                OnPropertyChanged(nameof(LegendItems));
            }
        }

        public bool HasResults => _lastOutput != null && _lastOutput.Results.Count > 0;

        private VisualizationMode _selectedVisualizationMode = VisualizationMode.SPL;
        public VisualizationMode SelectedVisualizationMode
        {
            get => _selectedVisualizationMode;
            set
            {
                _selectedVisualizationMode = value;
                OnPropertyChanged(nameof(SelectedVisualizationMode));
                OnPropertyChanged(nameof(LegendItems));
                OnPropertyChanged(nameof(VisualizationModeTitle));
                OnPropertyChanged(nameof(VisualizationModeDescription));
                NotifyDifference();
            }
        }

        /// <summary>Short title for the currently selected visualization mode.</summary>
        public string VisualizationModeTitle
        {
            get
            {
                switch (_selectedVisualizationMode)
                {
                    case VisualizationMode.SPL:     return "SPL — Sound Pressure Level";
                    case VisualizationMode.SPL_A:   return "SPL (A-weighted) — dBA";
                    case VisualizationMode.STI:     return "STI — Speech Transmission Index";
                    case VisualizationMode.C80:     return "C80 — Clarity";
                    case VisualizationMode.SPL_125: return "SPL at 125 Hz";
                    case VisualizationMode.SPL_250: return "SPL at 250 Hz";
                    case VisualizationMode.SPL_500: return "SPL at 500 Hz";
                    case VisualizationMode.SPL_1k:  return "SPL at 1 kHz";
                    case VisualizationMode.SPL_2k:  return "SPL at 2 kHz";
                    case VisualizationMode.SPL_4k:  return "SPL at 4 kHz";
                    case VisualizationMode.SPL_8k:  return "SPL at 8 kHz";
                    default: return _selectedVisualizationMode.ToString();
                }
            }
        }

        /// <summary>
        /// Plain-language description of what the current visualization mode means
        /// and how to interpret its values. Shown to the right of the legend.
        /// </summary>
        public string VisualizationModeDescription
        {
            get
            {
                switch (_selectedVisualizationMode)
                {
                    case VisualizationMode.SPL:
                        return "Total broadband sound level at each point (dB SPL). " +
                               "Higher = louder. Typical PA/VA target: 70–85 dB. " +
                               "Coverage uniformity goal: ≤ 6 dB variation across the listening area.";
                    case VisualizationMode.SPL_A:
                        return "A-weighted SPL in dBA (IEC 61672-1). Weights frequencies to match " +
                               "human hearing sensitivity — mid-range counts more, very low and very high less. " +
                               "Used for noise exposure regulations. Typical occupational limit: 85 dBA (8 hr).";
                    case VisualizationMode.STI:
                        return "Speech Transmission Index per IEC 60268-16:2020. Scale: " +
                               "Bad < 0.30 | Poor 0.30–0.45 | Fair 0.45–0.60 | Good 0.60–0.75 | Excellent > 0.75. " +
                               "Target for PA/VA systems: ≥ 0.50. Critical venues (emergency, courtrooms): ≥ 0.65.";
                    case VisualizationMode.C80:
                        return "Clarity C80 (dB): ratio of sound arriving in the first 80 ms to sound arriving later. " +
                               "Positive = more direct/early energy reaching the listener. " +
                               "Target for speech intelligibility: C80 > 0 dB. Computed from 500 Hz + 1 kHz bands.";
                    case VisualizationMode.SPL_125:
                    case VisualizationMode.SPL_250:
                        return "Low-frequency SPL. Useful for diagnosing bass build-up in corners, " +
                               "room resonances, and boom from subwoofers. High values here can mask speech.";
                    case VisualizationMode.SPL_500:
                    case VisualizationMode.SPL_1k:
                    case VisualizationMode.SPL_2k:
                        return "Mid-frequency SPL — the most important range for speech clarity and music presence. " +
                               "Uniformity in these bands has the greatest impact on intelligibility.";
                    case VisualizationMode.SPL_4k:
                    case VisualizationMode.SPL_8k:
                        return "High-frequency SPL. Shows where air absorption, distance, or obstructions " +
                               "reduce treble projection. Low values here result in muffled sound at the back of the room.";
                    default:
                        return "";
                }
            }
        }

        public VisualizationMode[] AvailableVisualizationModes { get; } =
            (VisualizationMode[])Enum.GetValues(typeof(VisualizationMode));

        /// <summary>
        /// Legend items for the color band display in the Results tab.
        /// </summary>
        public ObservableCollection<LegendItem> LegendItems
        {
            get
            {
                var items = new ObservableCollection<LegendItem>();
                if (_lastOutput == null || _lastOutput.Results.Count == 0)
                    return items;

                List<(int Band, string ColorHex, string Label)> bands;
                int bandIndex = GetOctaveBandIndex(_selectedVisualizationMode);

                // Use the exact range the renderer used (written back after render),
                // but only when the rendered mode matches the current selection.
                // This prevents stale SPL ranges from appearing in the STI legend.
                bool hasRenderedRange = _lastOutput.RenderedMaxVal > _lastOutput.RenderedMinVal
                    && string.Equals(_lastOutput.RenderedMode,
                        _selectedVisualizationMode.ToString(),
                        StringComparison.Ordinal);

                if (_selectedVisualizationMode == VisualizationMode.STI)
                {
                    double lo = hasRenderedRange ? _lastOutput.RenderedMinVal : _lastOutput.MinSti;
                    double hi = hasRenderedRange ? _lastOutput.RenderedMaxVal : _lastOutput.MaxSti;
                    bands = FilledRegionRenderer.GetStiLegendBands(lo, hi);
                }
                else if (_selectedVisualizationMode == VisualizationMode.SPL_A)
                {
                    double lo = hasRenderedRange ? _lastOutput.RenderedMinVal : _lastOutput.MinSplDbA;
                    double hi = hasRenderedRange ? _lastOutput.RenderedMaxVal : _lastOutput.MaxSplDbA;
                    bands = FilledRegionRenderer.GetLegendBands(lo, hi, " dBA");
                }
                else if (_selectedVisualizationMode == VisualizationMode.C80)
                {
                    double lo = hasRenderedRange ? _lastOutput.RenderedMinVal : _lastOutput.MinC80Db;
                    double hi = hasRenderedRange ? _lastOutput.RenderedMaxVal : _lastOutput.MaxC80Db;
                    bands = FilledRegionRenderer.GetLegendBands(lo, hi, " dB C80");
                }
                else if (bandIndex >= 0
                    && _lastOutput.MinSplDbByBand != null
                    && _lastOutput.MaxSplDbByBand != null)
                {
                    string freq = OctaveBands.Labels[bandIndex];
                    double lo = hasRenderedRange ? _lastOutput.RenderedMinVal : _lastOutput.MinSplDbByBand[bandIndex];
                    double hi = hasRenderedRange ? _lastOutput.RenderedMaxVal : _lastOutput.MaxSplDbByBand[bandIndex];
                    bands = FilledRegionRenderer.GetLegendBands(lo, hi, $" dB @ {freq} Hz");
                }
                else
                {
                    double lo = hasRenderedRange ? _lastOutput.RenderedMinVal
                        : (UseMinSplThreshold ? MinSplThreshold : _lastOutput.MinSplDb);
                    double hi = hasRenderedRange ? _lastOutput.RenderedMaxVal : _lastOutput.MaxSplDb;
                    bands = FilledRegionRenderer.GetLegendBands(lo, hi);
                }

                foreach (var (_, hex, label) in bands)
                    items.Add(new LegendItem { ColorHex = hex, Label = label });

                return items;
            }
        }

        /// <summary>
        /// Maps per-band VisualizationMode values to their OctaveBands index (0-6).
        /// Returns -1 for SPL and STI (non-band modes).
        /// </summary>
        internal static int GetOctaveBandIndex(VisualizationMode mode)
            => HeatmapMath.GetOctaveBandIndex(mode);

        // ========================= COMMANDS =========================

        /// <summary>
        /// Refresh linked models list. Must be called from Revit context.
        /// </summary>
        public void RefreshLinks()
        {
            StatusMessage = "Collecting linked models...";
            Document doc = _uiApp.ActiveUIDocument?.Document;
            if (doc == null) { StatusMessage = "No active document."; return; }
            if (!UpdateLinksFrom(doc)) { StatusMessage = "The linked models could not be read (details in the log)."; return; }

            string gone = "";
            if (SelectedLink.IsValid && ListedLink == null)
            {
                gone = $" '{SelectedLink.LinkName}' is not in the model any more.";
                SelectedLink = null;
            }
            StatusMessage = $"Found {AvailableLinks.Count} linked model(s).{gone}";
        }

        /// <summary>
        /// Brings the links list up to date without a message, when Revit gets to it (the window came to the front).
        /// </summary>
        public void UpdateLinks()
        {
            if (_isRunning || _runQueue != null) return;
            _dispatcher.Enqueue(uiApp =>
            {
                Document doc = uiApp.ActiveUIDocument?.Document;
                if (doc == null || _projectDocument == null || !doc.Equals(_projectDocument)) return;
                if (!_isRunning && _runQueue == null) UpdateLinksFrom(doc);
            });
        }

        /// <summary>Lists the links of <paramref name="doc"/>; the selected one keeps its chosen IFC file.</summary>
        private bool UpdateLinksFrom(Document doc)
        {
            try
            {
                List<LinkSelection> links = new RevitDataCollector(doc).GetAvailableLinks();
                LinkSelection.KeepIfcFiles(links, AvailableLinks, SelectedLink);
                _uiDispatcher.Invoke(() => ShowLinks(links));
                return true;
            }
            catch (Exception ex)
            {
                FileLogger.Log($"The linked models could not be read: {ex}");
                return false;
            }
        }

        /// <summary>Fills the links list when it changed; null = not read yet (another document was opened).</summary>
        private void ShowLinks(List<LinkSelection> links)
        {
            _linksRead = links != null;
            links = links ?? new List<LinkSelection>();
            bool same = links.Count == AvailableLinks.Count && links.Zip(AvailableLinks, (a, b) => a.SameAs(b)).All(x => x);
            if (!same)
            {
                _fillingLinks = true;
                try
                {
                    AvailableLinks.Clear();
                    foreach (LinkSelection link in links) AvailableLinks.Add(link);
                }
                finally { _fillingLinks = false; }
            }
            OnPropertyChanged(nameof(LinksNote));

            // The area's link as the model has it now (a reloaded link can have another path)
            LinkSelection current = ListedLink;
            if (current != null && !current.SameAs(SelectedLink)) SelectedLink = (LinkSelection)current.Clone();
            else OnPropertyChanged(nameof(ListedLink));
        }

        /// <summary>Save settings to disk and update the status bar.</summary>
        public void SaveSettings() => SaveSettingsCore(updateStatus: true);

        void SaveSettingsCore(bool updateStatus = false)
        {
            // The active area (layout, speakers, Room page values) goes to the project file
            if (_project != null)
            {
                CaptureArea(_project.ActiveArea);
                ProjectStore.Save(_project);
            }

            // User-wide: the speaker category, A/B parameter and every speaker type's settings (also of types not in
            // the list now). The Room page values are kept as the starting point of new projects.
            AnalysisSettings user = BuildAreaSettings();
            user.SpeakerCategoryName = SpeakerCategoryName;
            user.AbLineParameterName = AbLineParameterName;
            _userSettings.AnalysisSettings = user;
            _userSettings.SpeakerMappings = SpeakerGroups.Select(g => g.GetMapping())
                .Concat(_savedMappings.Where(m => SpeakerGroups.All(g => g.TypeKey != m.TypeKey))).ToList();
            SettingsStore.Save(_userSettings);

            RefreshAreaItems();
            if (updateStatus) StatusMessage = "Settings saved.";
        }

        /// <summary>
        /// Store the user-adjusted aim angle for a speaker in Revit ExtensibleStorage
        /// and persist the updated FacingDirection to the JSON settings.
        /// Must be called after the viewer has already updated FacingDirection in-memory.
        /// </summary>
        public void SetSpeakerAimAngle(int elementId, double angleDeg)
        {
            // Kept as a correction to the family's facing, so it survives a refresh after the speaker moves.
            // Until the model has it, a refresh keeps this one instead of the model's older value.
            var aimed = SpeakerGroups.SelectMany(g => g.GetGroup().Instances).Where(i => i.ElementId == elementId).ToList();
            foreach (SpeakerInstance inst in aimed)
                inst.AimOffsetDeg = SpeakerAim.OffsetFor(angleDeg, inst.ModelAimDeg);
            _unsavedAims.Add(elementId);

            // Only into the project the speakers come from (the same element id is another element elsewhere)
            if (!FromCurrentProject(_speakersProjectKey, _speakersProjectName, "speaker list", out string why))
            {
                StatusMessage = why + " The aim is kept in SoundCalcs only.";
                SaveSettingsCore();
                return;
            }
            string typeKey = aimed.FirstOrDefault()?.TypeKey;

            _dispatcher.Enqueue(uiApp =>
            {
                Document doc = uiApp.ActiveUIDocument?.Document;
                if (doc == null) return;
                Element elem = doc.GetElement(RevitCompat.ToElementId(elementId));
                var fi = elem as FamilyInstance;
                if (fi == null || (typeKey != null && $"{fi.Symbol?.Family?.Name} : {fi.Symbol?.Name}" != typeKey))
                {
                    FileLogger.Log($"SetSpeakerAimAngle: id={elementId} is not the speaker '{typeKey}' in this model; not stored");
                    SetStatusFromRevitThread("The aim could not be stored: that speaker is not in this model. SoundCalcs keeps it.");
                    return;
                }
                if (SpeakerRotationStorage.Write(doc, elementId, angleDeg, out string error))
                {
                    _unsavedAims.Remove(elementId);
                    // The family's real facing (unknown for speakers saved by older versions)
                    double? modelAim = elem != null ? SpeakerRotationStorage.ModelAimDeg(elem) : null;
                    foreach (SpeakerInstance inst in aimed)
                    {
                        inst.ModelAimDeg = modelAim;
                        inst.AimOffsetDeg = SpeakerAim.OffsetFor(angleDeg, modelAim);
                    }
                    ScheduleSave();
                    FileLogger.Log($"SetSpeakerAimAngle: id={elementId}, angle={angleDeg:F1}°");
                }
                else
                {
                    FileLogger.Log($"SetSpeakerAimAngle: id={elementId} not stored in the model: {error}");
                    SetStatusFromRevitThread($"The aim could not be stored in the model ({error}). SoundCalcs keeps it.");
                }
            });
            SaveSettingsCore();
            StatusMessage = $"Speaker aim set to {angleDeg:F0}°. Re-run the analysis to update the heatmap.";
        }

        // Speakers aimed in the viewer whose aim is not (yet) stored in the model
        private readonly HashSet<int> _unsavedAims = new HashSet<int>();

        /// <summary>
        /// Start the SPL computation job.
        /// </summary>
        public void StartJob(CalculationQuality quality = CalculationQuality.Full)
        {
            if (IsRunning) return;

            Document doc = _uiApp.ActiveUIDocument?.Document;
            if (doc == null) { StatusMessage = "No active document."; return; }

            RefreshPreflight();
            if (_runBlockedReason != null)
            {
                StatusMessage = _runBlockedReason;
                return;
            }

            StatusMessage = "Building compute input...";
            IsRunning = true;
            Progress = 0;

            try
            {
                // Build sources
                var sources = new List<ComputeSource>();

                foreach (SpeakerGroupViewModel gvm in SpeakerGroups)
                {
                    SpeakerProfileMapping mapping = gvm.GetMapping();
                    foreach (SpeakerInstance inst in gvm.GetGroup().Instances)
                    {
                        // Filter by A/B line when a filter other than Both is active
                        if (_speakerLineFilter != SpeakerLineFilterType.Both)
                        {
                            string targetLine = _speakerLineFilter == SpeakerLineFilterType.ALine ? "A" : "B";
                            if (!JobInputBuilder.IsOnLine(inst.AbLine, targetLine))
                                continue;
                        }

                        // Wall-mounted: direction from per-instance drag line, tilted as the type is.
                        // Omni / Conical: straight down.
                        Vec3 facing = JobInputBuilder.ResolveFacing(mapping.ProfileSource, inst.FacingDirection, mapping.TiltDownDeg);

                        sources.Add(new ComputeSource
                        {
                            Position = inst.Position,
                            FacingDirection = facing,
                            Profile = mapping,
                            ElementId = inst.ElementId,
                            TypeName = gvm.DisplayName
                        });
                        FileLogger.Log($"Source: Id={inst.ElementId}, Pos={inst.Position}, " +
                            $"Level='{inst.LevelName}', LevelElev={inst.LevelElevationM:F3}m, " +
                            $"HeightAboveLevel={inst.ElevationFromLevelM:F3}m");
                    }
                }

                // Build receivers
                var collector = new RevitDataCollector(doc);
                var analysisSettings = new AnalysisSettings
                {
                    GridSpacingM = GridSpacing,
                    ReceiverHeightM = ReceiverHeight,
                    BoundaryOffsetM = BoundaryOffset
                };

                var receivers = new List<ReceiverPoint>();
                var surfaces = new List<Domain.Polygon>();
                var analysisRooms = new List<RoomPolygon>();
                int globalIndex = 0;

                // Use the boundary polygon from SelectBoundary
                if (DetectedRooms.Count == 0)
                {
                    StatusMessage = "No boundary defined. Click 'Select Boundary' first.";
                    IsRunning = false;
                    return;
                }

                // Openings ("Open (No Wall)") and low screens don't enclose a room.
                var allWallSegs = new List<WallSegment2D>();
                foreach (var wvm in WallLineGroups)
                    if (JobInputBuilder.IsEnclosing(wvm.GetGroup()))
                        allWallSegs.AddRange(wvm.GetGroup().Segments);

                // Split the boundary into the rooms its walls form (plus the open remainder),
                // each with its own volume and reverberant field; receivers cover the boundary.
                StatusMessage = $"Generating grid in boundary with {sources.Count} speakers...";
                // With a picked room, the whole layout is still calculated as one acoustic system, but only that
                // room's listener points: the slow part, so a room of a large floor takes a fraction of the time
                var built = JobInputBuilder.BuildRoomsAndReceivers(DetectedRooms.ToList(), allWallSegs, analysisSettings, _selectedRoom);
                analysisRooms = built.Rooms;
                receivers = built.Receivers;
                globalIndex = receivers.Count;

                // Enclosure ratio: how much of each room's perimeter is backed by walls.
                RoomDetector.ComputeEnclosureRatios(analysisRooms, allWallSegs);

                // Each room's ceiling height (typed, from the model, from its speakers) and background noise.
                JobInputBuilder.ApplyRoomSettings(analysisRooms, CeilingSpeakers(), _roomSettings);

                if (AutoRt60PerRoom)
                {
                    JobInputBuilder.EstimateRoomRt60s(analysisRooms,
                        WallLineGroups.Select(w => w.GetGroup()).Select(g => new JobInputBuilder.WallLines
                        {
                            Segments = g.Segments,
                            Absorption = (g.WallType ?? WallTypeCatalog.Default).AbsorptionByBand,
                            Enclosing = JobInputBuilder.IsEnclosing(g)
                        }).ToList(),
                        FloorSurface.AbsorptionByBand, CeilingSurface.AbsorptionByBand, Occupants, 20.0, Humidity);
                }

                foreach (RoomPolygon room in analysisRooms)
                    FileLogger.Log($"'{room.Name}': {receivers.Count(r => analysisRooms.IndexOf(room) == r.RoomIndex)} grid pts, " +
                        $"area={room.EffectiveAreaM2:F1}m², ceiling={room.CeilingHeightM:F2}m ({room.CeilingSource}), enclosure={room.EnclosureRatio:F2}" +
                        (room.RT60ByBand != null ? $", RT60(500Hz)={room.RT60ByBand[2]:F2}s" : ""));
                FileLogger.Log($"Analysis: {analysisRooms.Count} room(s), " +
                    $"{sources.Count} speakers, {receivers.Count} receiver points");

                if (receivers.Count == 0)
                {
                    StatusMessage = _selectedRoom != null
                        ? $"No listener points in {_selectedRoom.Name}: it is outside the boundary or smaller than the grid spacing."
                        : "No receiver points generated. Check grid settings.";
                    IsRunning = false;
                    return;
                }

                // Build job input
                string jobId = JobSerializer.NewJobId();

                // Wall segments with the sound insulation of their wall types, or the values entered for them
                List<WallLineGroup> wallGroups = WallLineGroups.Select(w => w.GetGroup()).ToList();
                foreach (WallLineGroup grp in wallGroups)
                    FileLogger.Log($"  WallGroup '{grp.LineStyleName}': {grp.SegmentCount} segs, " +
                        $"type='{grp.WallType?.DisplayName}', {grp.RatingText}, R={string.Join("/", grp.EffectiveInsulation)}, surface={grp.WallType?.Surface}");
                List<ComputeWall> computeWalls = JobInputBuilder.BuildWalls(wallGroups);
                FileLogger.Log($"Wall segments for calc: {computeWalls.Count} " +
                    $"(groups: {WallLineGroups.Count})");

                CurrentProject(out string projectKey, out string projectName);
                AnalysisArea runArea = _project?.ActiveArea;
                AnalysisSettings snapshot = BuildAreaSettings();
                var input = new AcousticJobInput
                {
                    JobId = jobId,
                    ProjectKey = projectKey,
                    ProjectName = projectName,
                    AreaId = runArea?.Id ?? "",
                    AreaName = runArea?.Name ?? "",
                    Settings = snapshot,
                    SpeakerLineFilter = _speakerLineFilter,
                    Sources = sources,
                    Surfaces = surfaces,
                    Receivers = receivers,
                    Rooms = analysisRooms,
                    Walls = computeWalls,
                    Quality = quality,
                    Environment = new EnvironmentSettings
                    {
                        BackgroundNoiseDb = BackgroundNoiseDb,
                        RT60ByBand = GetRT60Array(),
                        BackgroundNoiseByBand = GetNoiseArray(),
                        RelativeHumidityPct = Humidity,
                        FloorSurface = FloorSurface.Preset,
                        CeilingSurface = CeilingSurface.Preset
                    }
                };

                // Log elevation summary for debugging
                if (sources.Count > 0 && receivers.Count > 0)
                {
                    double srcMinZ = sources.Min(s => s.Position.Z);
                    double srcMaxZ = sources.Max(s => s.Position.Z);
                    double rcvMinZ = receivers.Min(r => r.Position.Z);
                    double rcvMaxZ = receivers.Max(r => r.Position.Z);
                    FileLogger.Log($"Elevation summary: " +
                        $"Source Z=[{srcMinZ:F3}..{srcMaxZ:F3}]m, " +
                        $"Receiver Z=[{rcvMinZ:F3}..{rcvMaxZ:F3}]m");
                }

                // Save settings before running (silently: the status line shows the run); the fingerprint of the
                // area's inputs tells later whether these results still match them
                _saveTimer.Stop();
                SaveSettingsCore();
                _runningAreaId = runArea?.Id;
                _runningFingerprint = runArea != null ? AreaFingerprint.Compute(runArea) : "";

                StatusMessage = $"Job started ({quality}): {sources.Count} sources, {receivers.Count} receivers...";

                // Run on background thread — capture dispatcher so progress
                // updates marshal correctly even when SynchronizationContext is
                // not the WPF DispatcherSynchronizationContext (Revit 2024 / net48).
                var dispatcher = _uiDispatcher
                    ?? System.Windows.Threading.Dispatcher.CurrentDispatcher;
                var progress = new Progress<double>(p =>
                {
                    if (dispatcher.CheckAccess())
                    {
                        Progress = p;
                        StatusMessage = $"Computing... {p * 100:F0}%";
                    }
                    else
                    {
                        dispatcher.BeginInvoke(new Action(() =>
                        {
                            Progress = p;
                            StatusMessage = $"Computing... {p * 100:F0}%";
                        }));
                    }
                });

                _runningInput = input;
                _jobRunner.Start(input, progress);
            }
            catch (Exception ex)
            {
                StatusMessage = $"Job start failed: {ex.Message}";
                IsRunning = false;
                FileLogger.Log($"StartJob error: {ex}");
            }
        }

        /// <summary>
        /// Cancel the running job.
        /// </summary>
        public void CancelJob()
        {
            if (_runQueue != null) _runQueue.Clear();
            _jobRunner.Cancel();
            StatusMessage = "Cancelling...";
        }

        private void OnJobCompleted(AcousticJobOutput output)
        {
            // JobCompleted fires on the thread-pool; marshal to the UI thread
            // so bound properties update reliably on both net48 and net8.
            var dispatcher = _uiDispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.BeginInvoke(new Action(() => OnJobCompleted(output)));
                return;
            }

            IsRunning = false;
            AcousticJobInput input = _runningInput;
            _runningInput = null;

            // A canceled or failed run keeps the results already shown (e.g. the Draft before a canceled Full run)
            if (output.WasCanceled)
            {
                StatusMessage = LastOutput != null ? "Job canceled. The previous results are still shown." : "Job canceled.";
                LastRunSummary = $"Canceled after {output.ComputeTimeSeconds:F1}s";
                FinishRunAll(true);
                return;
            }
            if (output.Error != null)
            {
                StatusMessage = $"The calculation failed: {output.Error} (details in the log).";
                LastRunSummary = $"Failed after {output.ComputeTimeSeconds:F1}s";
                if (_runQueue != null)
                {
                    _runAllSkipped.Add($"{output.AreaName} (failed: {output.Error})");
                    _runAllDone++;
                    _uiDispatcher?.BeginInvoke(new Action(RunNextQueuedArea));
                }
                return;
            }

            // The results belong to the area the run was started for (it is recorded even if it is no longer shown)
            AnalysisArea area = _project?.Find(string.IsNullOrEmpty(output.AreaId) ? _runningAreaId : output.AreaId);
            if (area != null)
            {
                area.LastJobId = output.JobId;
                area.LastRunUtc = output.Timestamp;
                area.LastRunQuality = output.Quality;
                area.ResultFingerprint = _runningFingerprint ?? "";
                ProjectStore.Save(_project);
            }
            if (area == null || area.Id == _project.ActiveArea.Id)
            {
                ShowResults(input, output);
                LastRunSummary = RunSummary(output);
            }
            RefreshAreaItems();
            StatusMessage = $"Results ready{(area != null && _project.Areas.Count > 1 ? $" for '{area.Name}'" : "")}: {DateTime.Now:HH:mm:ss}";

            if (_runQueue != null)
            {
                _runAllDone++;
                _uiDispatcher?.BeginInvoke(new Action(RunNextQueuedArea));
            }
        }

        /// <summary>
        /// Visualize results on the active view. Uses ExternalEvent.
        /// Works in plan view, 3D view, or section view.
        /// </summary>
        public void VisualizeResults()
        {
            if (LastOutput == null || LastOutput.Results.Count == 0)
            {
                StatusMessage = "No results to visualize.";
                return;
            }

            StatusMessage = "Rendering heatmap...";
            AcousticJobOutput output = LastOutput;

            _dispatcher.Enqueue(uiApp =>
            {
                try
                {
                    Document doc = uiApp.ActiveUIDocument?.Document;
                    View view = doc?.ActiveView;
                    if (doc == null || view == null)
                    {
                        SetStatusFromRevitThread("No active view found.");
                        return;
                    }

                    string note = _renderer.Render(doc, view, output,
                        _selectedVisualizationMode,
                        UseMinSplThreshold ? MinSplThreshold : (double?)null);
                    int bi = GetOctaveBandIndex(_selectedVisualizationMode);
                    string modeLabel = _selectedVisualizationMode == VisualizationMode.STI ? "STI"
                        : _selectedVisualizationMode == VisualizationMode.SPL_A ? "SPL (dBA)"
                        : _selectedVisualizationMode == VisualizationMode.C80   ? "C80 (Clarity)"
                        : bi >= 0 ? $"SPL @{OctaveBands.Labels[bi]} Hz"
                        : "SPL";
                    SetStatusFromRevitThread($"{modeLabel} heatmap rendered: {output.Results.Count} points on '{view.Name}'"
                        + (note == null ? "" : ". " + note));
                    // Refresh legend so it shows the actual rendered min/max range
                    _uiDispatcher?.Invoke(
                        () => OnPropertyChanged(nameof(LegendItems)));
                }
                catch (Exception ex)
                {
                    // Build a detailed message including inner exceptions
                    string detail = ex.Message;
                    if (ex.InnerException != null)
                        detail += " → " + ex.InnerException.Message;

                    // Include the first line of stack trace to identify the failing method
                    string trace = ex.StackTrace;
                    if (!string.IsNullOrEmpty(trace))
                    {
                        string firstLine = trace.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                        if (firstLine != null)
                            detail += " | " + firstLine.Trim();
                    }

                    FileLogger.Log($"Visualize failed: {ex}");
                    SetStatusFromRevitThread($"Heatmap failed: {detail}");
                }
            });
        }

        /// <summary>
        /// Clear visualization from active view. Uses ExternalEvent.
        /// </summary>
        public void ClearVisualization()
        {
            _dispatcher.Enqueue(uiApp =>
            {
                try
                {
                    Document doc = uiApp.ActiveUIDocument?.Document;
                    View view = doc?.ActiveView;
                    if (doc == null || view == null)
                    {
                        SetStatusFromRevitThread("No active view found.");
                        return;
                    }

                    _renderer.Clear(doc, view);
                    string viewName = view.Name;
                    _uiDispatcher?.Invoke(() =>
                    {
                        if (HasResults)
                            OfferUndo($"Heatmap removed from '{viewName}'.", "Draw again", VisualizeResults);
                        else
                            StatusMessage = $"Heatmap removed from '{viewName}'.";
                    });
                }
                catch (Exception ex)
                {
                    FileLogger.Log($"Clear failed: {ex}");
                    SetStatusFromRevitThread($"Clear failed: {ex.Message}");
                }
            });

            StatusMessage = "Clearing...";
        }

        /// <summary>
        /// Update StatusMessage from the Revit API thread by marshaling to the WPF dispatcher.
        /// </summary>
        private void SetStatusFromRevitThread(string message)
        {
            if (_uiDispatcher != null && !_uiDispatcher.CheckAccess())
                _uiDispatcher.Invoke(() => StatusMessage = message);
            else
                StatusMessage = message;
        }

        /// <summary>
        /// Load the latest result file from disk.
        /// </summary>
        public void ImportLatestResults()
        {
            try
            {
                // The active area's latest results; else (results saved before areas) the latest of any run, which
                // then becomes this area's results, marked as out of date (its inputs are unknown)
                AnalysisArea area = _project?.ActiveArea;
                AcousticJobOutput output = area != null ? JobSerializer.LoadLatestOutputForArea(area.Id) : null;
                if (output == null)
                {
                    output = JobSerializer.LoadLatestOutput();
                    if (output != null && !string.IsNullOrEmpty(output.AreaId) && _project?.Find(output.AreaId) != null)
                        output = null;   // belongs to another area of this project
                }
                if (output == null)
                {
                    StatusMessage = "No result files found for this area.";
                    return;
                }
                if (area != null && area.LastJobId != output.JobId)
                {
                    area.LastJobId = output.JobId;
                    area.LastRunUtc = output.Timestamp;
                    area.LastRunQuality = output.Quality;
                    area.ResultFingerprint = output.AreaId == area.Id ? area.ResultFingerprint : "";
                    ProjectStore.Save(_project);
                    RefreshAreaItems();
                }

                ShowResults(JobSerializer.TryLoad(output.JobId).Input, output);
                LastRunSummary = $"{output.ReceiverCount} points | " +
                    $"SPL: {output.MinSplDb:F1} - {output.MaxSplDb:F1} dB | " +
                    $"STI: {output.MinSti:F2} - {output.MaxSti:F2} | " +
                    $"Imported from {output.JobId}";
                StatusMessage = "Results imported.";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Import failed: {ex.Message}";
            }
        }

        // ========================= INotifyPropertyChanged =========================

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string name)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
            if (PersistedProperties.Contains(name)) ScheduleSave();
            if (!_settingAreaNoise && name.StartsWith("Noise_", StringComparison.Ordinal)) OnPropertyChanged(nameof(AreaNoiseChoice));
        }
    }

    public class DetailLineSelectionFilter : Autodesk.Revit.UI.Selection.ISelectionFilter
    {
        public bool AllowElement(Element elem)
        {
            return elem is CurveElement ce && ce.CurveElementType == CurveElementType.DetailCurve;
        }

        public bool AllowReference(Autodesk.Revit.DB.Reference reference, XYZ position)
        {
            return false;
        }
    }

    public class CategorySelectionFilter : Autodesk.Revit.UI.Selection.ISelectionFilter
    {
        private readonly BuiltInCategory _category;

        public CategorySelectionFilter(BuiltInCategory category)
        {
            _category = category;
        }

        public bool AllowElement(Element elem)
        {
            return elem?.Category != null
                && RevitCompat.GetIdValue(elem.Category.Id) == (int)_category;
        }

        public bool AllowReference(Autodesk.Revit.DB.Reference reference, XYZ position)
        {
            return false;
        }
    }

    public class WallLineGroupViewModel : INotifyPropertyChanged
    {
        private readonly WallLineGroup _group;

        public WallLineGroupViewModel(WallLineGroup group)
        {
            _group = group;
            Insulation = new BandFields(() => _group.EffectiveInsulation, SetInsulation,
                WallInsulation.MinDb, WallInsulation.MaxDb, "dB", () => _group.EffectiveInsulation);
        }

        public string LineStyleName => _group.LineStyleName;
        public int SegmentCount => _group.SegmentCount;
        public string TotalLength => $"{_group.TotalLengthM:F1}m";

        /// <summary>Available wall types for the ComboBox.</summary>
        public List<WallTypeInfo> AvailableWallTypes => WallTypeCatalog.All;

        public WallTypeInfo WallType
        {
            get => _group.WallType;
            set
            {
                if (_group.WallType != value)
                {
                    _group.WallType = value;
                    _group.InsulationByBand = null;   // choosing a type means its values, not the ones entered before
                    _group.UserEdited = true;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(WallType)));
                    RaiseInsulation();
                }
            }
        }

        /// <summary>Laboratory R per band: the wall type's until one is typed, then the walls' own.</summary>
        public BandFields Insulation { get; }

        /// <summary>"STC 55" of the wall type, or "Rw 48" of the values entered.</summary>
        public string RatingText => _group.RatingText;

        public bool HasOwnInsulation => _group.HasOwnInsulation;

        /// <summary>An opening insulates nothing, so it has no values to edit.</summary>
        public bool CanEditInsulation => !JobInputBuilder.IsOpening(_group.WallType);

        public string InsulationNote =>
            !CanEditInsulation ? "An opening lets all sound through."
            : HasOwnInsulation ? $"Your values, {RatingText}. The wall type only sets the surface."
            : $"Typical values for the wall type, {RatingText}. Type a value, or paste them from a datasheet, to give these walls their own.";

        /// <summary>Gives the walls their own values; null (or the type's own values) goes back to the wall type's.</summary>
        public void SetInsulation(double[] bands)
        {
            bool typeValues = bands != null && _group.WallType != null && bands.SequenceEqual(_group.WallType.InsulationByBand);
            _group.InsulationByBand = typeValues ? null : (double[])bands?.Clone();
            _group.UserEdited = true;
            RaiseInsulation();
        }

        private void RaiseInsulation()
        {
            Insulation.Refresh();
            foreach (string name in new[] { nameof(RatingText), nameof(HasOwnInsulation), nameof(CanEditInsulation), nameof(InsulationNote) })
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        /// <summary>Wall height in metres, 0 = full height (floor to ceiling).</summary>
        public double HeightM
        {
            get => _group.HeightM;
            set
            {
                double v = Math.Max(0, value);
                if (Math.Abs(_group.HeightM - v) > 1e-9)
                {
                    _group.HeightM = v;
                    _group.UserEdited = true;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HeightM)));
                }
            }
        }

        public WallLineGroup GetGroup() => _group;

        public event PropertyChangedEventHandler PropertyChanged;
    }

    public class LegendItem
    {
        public string ColorHex { get; set; }
        public string Label { get; set; }

        public System.Windows.Media.Color ColorValue
        {
            get
            {
                try
                {
                    var c = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(ColorHex);
                    return c;
                }
                catch
                {
                    return System.Windows.Media.Colors.Gray;
                }
            }
        }
    }
}
