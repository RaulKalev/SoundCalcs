using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using SoundCalcs.Domain;
using SoundCalcs.Domain.Ifc;
using SoundCalcs.IO;
using SoundCalcs.Revit;

namespace SoundCalcs.UI.ViewModels
{
    // Model page: the models walls are read from (the open one and its links), and detecting the walls in them.
    public partial class MainViewModel
    {
        // ========================= MODELS =========================

        // The active area's models, chosen IFC files and floor
        private WallDetectionSettings _detection = new WallDetectionSettings();

        // The links of the open document; null = not read yet
        private List<LinkSelection> _links;

        /// <summary>The open model, then every link in it.</summary>
        public ObservableCollection<WallModelRowViewModel> WallModels { get; } = new ObservableCollection<WallModelRowViewModel>();

        /// <summary>Shown under the open model when nothing is linked, once the model has been read.</summary>
        public string LinksNote => _links != null && _links.Count == 0
            ? "No linked models. Link the architectural, structural and interior models in Revit; they are listed here when you come back to this window."
            : "";

        /// <summary>Fills the list for the active area.</summary>
        private void ShowWallModels()
        {
            CurrentProject(out _, out string name);
            WallModels.Clear();
            WallModels.Add(new WallModelRowViewModel(null, name, _detection.Uses(WallDetectionSettings.OpenModel), OnModelUsedChanged));
            // Those with walls in them first, those not loaded last
            foreach (LinkSelection link in (_links ?? new List<LinkSelection>()).OrderBy(l => l.HasWalls ? 0 : l.IsLoaded ? 1 : 2))
            {
                var row = new WallModelRowViewModel(link, name, _detection.Uses(link.LinkInstanceId), OnModelUsedChanged);
                if (row.IsIfc) row.ShowIfcFile(_detection.IfcFileOf(link), _detection.ChosenIfcFile(link.LinkInstanceId).Length > 0, null);
                WallModels.Add(row);
            }
            OnPropertyChanged(nameof(LinksNote));
            OnPropertyChanged(nameof(ModelsText));
        }

        private void OnModelUsedChanged(WallModelRowViewModel row)
        {
            _detection.SetUsed(row.Id, row.IsUsed);
            OnPropertyChanged(nameof(ModelsText));
            ScheduleSave();
            PreloadIfcFiles();
            if (_wallsDetected)
                StatusMessage = $"{row.Name} is {(row.IsUsed ? "used" : "left out")} the next time you detect the walls or refresh.";
        }

        /// <summary>Links whose Revit rooms are looked up: those used for walls (an IFC link has no Revit rooms).</summary>
        private List<int> RoomLinkIds() =>
            (_links ?? new List<LinkSelection>()).Where(l => !l.IsIfc && _detection.Uses(l.LinkInstanceId)).Select(l => l.LinkInstanceId).ToList();

        /// <summary>Reads the list of linked models again. Must be called from Revit context.</summary>
        public void RefreshLinks()
        {
            Document doc = _uiApp.ActiveUIDocument?.Document;
            if (doc == null) { SayProblem(NoModel); return; }
            StatusMessage = UpdateLinksFrom(doc)
                ? $"Found {PageSummaries.Count(_links.Count, "linked model")}."
                : "The linked models could not be read (details in the log).";
        }

        /// <summary>
        /// Brings the list up to date without a message, when Revit gets to it (the window came to the front).
        /// </summary>
        public void UpdateLinks()
        {
            if (IsUserRun || _runQueue != null) return;
            _dispatcher.Enqueue(uiApp =>
            {
                Document doc = uiApp.ActiveUIDocument?.Document;
                if (doc == null || _projectDocument == null || !doc.Equals(_projectDocument)) return;
                if (!IsUserRun && _runQueue == null) UpdateLinksFrom(doc);
            });
        }

        private bool UpdateLinksFrom(Document doc)
        {
            try
            {
                List<LinkSelection> links = new RevitDataCollector(doc).GetAvailableLinks();
                _uiDispatcher.Invoke(() => ShowLinks(links));
                return true;
            }
            catch (Exception ex)
            {
                FileLogger.Log($"The linked models could not be read: {ex}");
                return false;
            }
        }

        /// <summary>Fills the models list when the links changed; null = not read yet (another document was opened).</summary>
        private void ShowLinks(List<LinkSelection> links)
        {
            bool same = links != null && _links != null && links.Count == _links.Count &&
                links.Zip(_links, (a, b) => a.SameAs(b)).All(x => x);
            _links = links;
            if (same) return;
            ShowWallModels();
            PreloadIfcFiles();
        }

        // ---- The original files of IFC links ----

        /// <summary>Sets the original .ifc of an IFC link; empty goes back to the one next to its converted copy.</summary>
        public void ChooseIfcFile(WallModelRowViewModel row, string path)
        {
            if (row?.Link == null) return;
            _detection.ChooseIfcFile(row.Id, path);
            row.ShowIfcFile(_detection.IfcFileOf(row.Link), _detection.ChosenIfcFile(row.Id).Length > 0, null);
            ScheduleSave();
            PreloadIfcFiles();
        }

        // Parsed IFC files, kept while unchanged on disk (reading a large model takes a moment). Each is read once: Detect
        // walls waits for the ones being read in the background, but never for a file it doesn't need.
        private static readonly Dictionary<string, (DateTime Written, Lazy<IfcFileData> Data)> IfcFileCache =
            new Dictionary<string, (DateTime, Lazy<IfcFileData>)>(StringComparer.OrdinalIgnoreCase);

        private static IfcFileData LoadIfcFile(string path, out string error)
        {
            error = null;
            try
            {
                DateTime written = System.IO.File.GetLastWriteTimeUtc(path);
                Lazy<IfcFileData> file;
                lock (IfcFileCache)
                {
                    if (!IfcFileCache.TryGetValue(path, out var cached) || cached.Written != written)
                        IfcFileCache[path] = cached = (written, new Lazy<IfcFileData>(() => ReadIfcFile(path)));
                    file = cached.Data;
                }
                return file.Value;
            }
            catch (Exception ex)
            {
                lock (IfcFileCache) IfcFileCache.Remove(path);   // tried again the next time
                error = ex.Message;
                FileLogger.Log($"IFC file '{path}' could not be read: {ex}");
                return null;
            }
        }

        private static IfcFileData ReadIfcFile(string path)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            IfcFileData data = IfcWallReader.Read(path);
            FileLogger.Log($"IFC file '{System.IO.Path.GetFileName(path)}': {data.Walls.Count} walls, " +
                $"{new System.IO.FileInfo(path).Length / 1048576.0:F0} MB read in {watch.Elapsed.TotalSeconds:F1} s");
            return data;
        }

        /// <summary>
        /// Looks for the original files of the IFC links that have walls and reads those of the used ones in the background,
        /// so Detect walls finds them ready. Each on its own: they can be on slow or missing network drives.
        /// </summary>
        private void PreloadIfcFiles()
        {
            if (_loading) return;
            foreach (WallModelRowViewModel row in WallModels.Where(m => m.NeedsIfcFile))
            {
                string path = _detection.IfcFileOf(row.Link);
                bool used = row.IsUsed;
                System.Threading.Tasks.Task.Run(() =>
                {
                    bool exists = path.Length > 0 && System.IO.File.Exists(path);
                    _uiDispatcher?.BeginInvoke(new Action(() =>
                    {
                        // Unless another file was chosen meanwhile
                        if (WallModels.Contains(row) && _detection.IfcFileOf(row.Link) == path)
                            row.ShowIfcFile(path, _detection.ChosenIfcFile(row.Id).Length > 0, exists);
                        OnPropertyChanged(nameof(ModelsText));
                    }));
                    if (used && exists) LoadIfcFile(path, out _);
                });
            }
        }

        /// <summary>"2 of 3 ticked", for the folded list of models.</summary>
        public string ModelsText => PageSummaries.Models(WallModels.Count(m => m.IsUsed), WallModels.Count, WallModels.Count(m => m.IsFileMissing));

        private bool _isModelsOpen, _isWallOpen;

        /// <summary>The list of models: opens when none is ticked.</summary>
        public bool IsModelsOpen { get => _isModelsOpen; set { _isModelsOpen = value; OnPropertyChanged(nameof(IsModelsOpen)); } }

        /// <summary>The selected walls' height and sound insulation.</summary>
        public bool IsWallOpen { get => _isWallOpen; set { _isWallOpen = value; OnPropertyChanged(nameof(IsWallOpen)); } }

        // ========================= WALL TYPES =========================

        /// <summary>Where the walls came from and how much there is, for the first row of the page.</summary>
        public PageSummaries.Row WallsSummary => PageSummaries.Walls(WallLineGroups.Select(w => w.GetGroup()),
            DetectedRooms.Sum(r => r.Area), RoomRows.Count, _wallsDetected, _detection.LevelName, insideLines: _boundaryLineIds.Count > 0);

        /// <summary>How the walls were read, for whoever wants to know: the tooltip of that row. Null until they are read in this window.</summary>
        public string WallsDetails { get => _wallsDetails; private set { _wallsDetails = value; OnPropertyChanged(nameof(WallsDetails)); } }
        private string _wallsDetails;

        /// <summary>The walls were read from the models, so they can be read again; else that is still to do.</summary>
        public bool WallsDetected => _wallsDetected;
        public bool WallsToDetect => !_wallsDetected;

        public bool HasWalls => WallLineGroups.Count > 0;

        public bool HasWallsOrBoundary => WallLineGroups.Count > 0 || DetectedRooms.Count > 0;

        private List<WallLineGroupViewModel> _wallRows = new List<WallLineGroupViewModel>();

        /// <summary>
        /// The table: the wall types to check, or all of them, the longest first. A row that was checked stays until the page is
        /// opened again, so the table does not move under the hand.
        /// </summary>
        public List<WallLineGroupViewModel> WallRows
        {
            get => _wallRows;
            private set { _wallRows = value; OnPropertyChanged(nameof(WallRows)); }
        }

        // What the user wants to see, and what is shown (all of them once nothing is left to check)
        private bool _wantsAllWalls, _showsAllWalls = true;

        public bool ShowsWallsToCheck { get => !_showsAllWalls; set { if (value) ShowWalls(all: false); } }

        public bool ShowsAllWalls { get => _showsAllWalls; set { if (value) ShowWalls(all: true); } }

        private int WallsToCheck => WallLineGroups.Count(w => w.NeedsCheck);

        public string WallsToCheckText => $"To check  {WallsToCheck}";
        public string AllWallsText => $"All  {WallLineGroups.Count}";

        /// <summary>Whether there is anything to choose between: some wall types are a guess, or were until now.</summary>
        public bool HasWallsToCheck => !_showsAllWalls || WallsToCheck > 0;

        public string WallsNote => PageSummaries.WallTypesToCheck(WallLineGroups.Select(w => w.GetGroup()), _wallsDetected);

        private bool _fillingWalls;

        /// <summary>
        /// Replaces the area's walls. The same walls stay selected in the table, else its first row is: the longest one to check.
        /// </summary>
        private void SetWalls(IEnumerable<WallLineGroupViewModel> walls)
        {
            List<WallLineGroupViewModel> list = walls.ToList();
            string selected = SelectedWallGroup?.LineStyleName;
            _fillingWalls = true;
            try
            {
                WallLineGroups.Clear();
                foreach (WallLineGroupViewModel w in list) WallLineGroups.Add(w);
            }
            finally { _fillingWalls = false; }
            _selectedWallGroup = list.FirstOrDefault(w => w.LineStyleName == selected);
            RefreshWallRows();
            OnPropertyChanged(nameof(SelectedWallGroup));
        }

        /// <summary>Fills the table again.</summary>
        public void RefreshWallRows() => ShowWalls(_wantsAllWalls);

        private void ShowWalls(bool all)
        {
            _wantsAllWalls = all;
            _showsAllWalls = all || WallsToCheck == 0;
            WallLineGroupViewModel selected = SelectedWallGroup;
            WallRows = WallLineGroups.Where(w => _showsAllWalls || w.NeedsCheck).OrderByDescending(w => w.GetGroup().TotalLengthM).ToList();
            SelectedWallGroup = WallRows.Contains(selected) ? selected : WallRows.FirstOrDefault();
            RaiseWallTexts();
        }

        private void RaiseWallTexts()
        {
            foreach (string name in new[] { nameof(ShowsWallsToCheck), nameof(ShowsAllWalls), nameof(HasWallsToCheck), nameof(WallsToCheckText), nameof(AllWallsText),
                nameof(WallsNote), nameof(HasWalls), nameof(HasWallsOrBoundary), nameof(WallsSummary), nameof(WallsDetected), nameof(WallsToDetect) })
                OnPropertyChanged(name);
        }

        /// <summary>Selects walls clicked on the plan in the table.</summary>
        public void ShowWall(WallLineGroupViewModel wall)
        {
            if (!WallLineGroups.Contains(wall)) return;
            if (!WallRows.Contains(wall)) ShowWalls(all: true);
            SelectedWallGroup = wall;
        }

        /// <summary>The user looked at the guesses and they are right.</summary>
        public void ConfirmWallTypes()
        {
            var open = WallLineGroups.Where(w => w.NeedsCheck).ToList();
            if (open.Count == 0) return;
            foreach (WallLineGroupViewModel w in open) w.Confirm(true);
            RefreshWallRows();
            OfferUndo(open.Count == 1 ? "1 wall type is kept as it is." : $"{open.Count} wall types are kept as they are.", "Undo", () =>
            {
                foreach (WallLineGroupViewModel w in open) w.Confirm(false);
                RefreshWallRows();
                StatusMessage = "The wall types are to be checked again.";
            });
        }

        // ========================= WALL DETECTION =========================

        /// <summary>
        /// Reads the walls, doors, windows and columns of the open model and every used link on the active plan's floor,
        /// each wall once however many models have it, and makes them the area's walls, one row per wall type with a wall
        /// type guessed from its name, rating and thickness. Without boundary lines their outline is the boundary.
        /// </summary>
        public void AutoDetectWalls()
        {
            Document doc = _uiApp.ActiveUIDocument?.Document;
            if (doc == null) { SayProblem(NoModel); return; }
            if (_links == null) UpdateLinksFrom(doc);
            if (!WallModels.Any(m => m.IsUsed))
            {
                IsModelsOpen = true;
                SayProblem("Tick at least one model to read the walls from.");
                return;
            }
            if (!ResolveWallFloor(doc))
            {
                SayProblem("Open the floor's plan view in Revit, then detect the walls: they are read where that plan is cut.");
                return;
            }

            List<WallLineGroup> groups = DetectWallGroups(doc, sameFloor: false);
            if (groups.Count == 0)
            {
                SayProblem($"No walls found{WallFloorNote()} in the ticked models. Check the plan view's floor, or draw them as lines (under Details).");
                return;
            }

            // Wall types detected before keep the rating and height set for them
            ModelSync.KeepWallSettings(WallLineGroups.Select(w => w.GetGroup()), groups);
            SetWalls(groups.Select(g => new WallLineGroupViewModel(g)));
            _wallsDetected = true;
            ApplyWallBoundary(groups);
            RaiseWallTexts();
            MarkLayoutFromCurrentProject();
            string roomNote = RefreshSelectedRoom(doc, wallsChangedOnly: true);

            // Auto-persist so walls survive window close/reopen
            SaveSettingsCore();
            RefreshPreflight();
            ReadRoomsFromModel(quiet: true);
            StatusMessage = WallsFound(groups) + (roomNote != null ? " " + roomNote + "." : "");
            if (_boundaryLineIds.Count > 0 && DetectedRooms.Count > 0 && !JobInputBuilder.HasWalls(DetectedRooms[0], groups))
                SayProblem("None of these walls is inside the lines you drew before. Clear the walls and detect them again to use the whole floor.");
        }

        // What the last detection found per model
        private ModelWallBuildResult _lastDetection;

        /// <summary>
        /// The walls of the used models on the detection floor. With <paramref name="sameFloor"/> it is the floor they
        /// were detected on before, whatever view is open now.
        /// </summary>
        private List<WallLineGroup> DetectWallGroups(Document doc, bool sameFloor)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            if (sameFloor) ResolveStoredFloor(doc);
            // The phase counts as in the plan the walls were detected in (else as in the model's last phase)
            var plan = _detection.PlanViewId != 0 ? doc.GetElement(RevitCompat.ToElementId(_detection.PlanViewId)) as View : null;
            var options = new ModelWallBuildOptions();
            FloorCut floor = null;
            if (_detection.CutElevationM is double cut)
                floor = new FloorCut(_detection.LevelElevationM ?? cut - options.ProbeHeightM, cut);
            var reader = new ModelWallReader(doc, plan, floor);

            var sources = new List<WallSource>();
            List<WallModelRowViewModel> used = WallModels.Where(m => m.IsUsed).ToList();
            reader.FindHigherFloors(used.Any(m => m.Link == null), used.Where(m => m.Link != null).Select(m => m.Link));
            foreach (WallModelRowViewModel model in used)
            {
                if (model.Link == null) sources.Add(reader.ReadHost(model.Name));
                else sources.AddRange(reader.ReadLink(model.Link));
            }
            double readS = watch.Elapsed.TotalSeconds;

            List<string> fileNotes = LoadIfcFiles(sources);

            options.Floor = reader.Floor;
            _lastDetection = ModelWallBuilder.Build(sources, options);
            foreach (WallModelRowViewModel model in WallModels)
                model.ShowFound(!model.IsUsed ? "" : string.Join("\n", _lastDetection.Sources.Where(s => s.LinkInstanceId == model.Id)
                    .Select(s => s.IsAttached ? $"{s.Name}: {s.Caption()}" : s.Caption())));

            FileLogger.Log($"Walls{WallFloorNote()}: {_lastDetection.Groups.Count} types, {_lastDetection.Groups.Sum(g => g.SegmentCount)} segments, " +
                $"read in {readS:F1} s, {watch.Elapsed.TotalSeconds:F1} s in all. {_lastDetection.Summary()}" +
                (fileNotes.Count > 0 ? ". " + string.Join("; ", fileNotes) : ""));
            return _lastDetection.Groups;
        }

        /// <summary>Gives the IFC sources that have walls their original files, read at the same time; returns what failed.</summary>
        private List<string> LoadIfcFiles(List<WallSource> sources)
        {
            var files = new List<(WallSource Source, string Path)>();
            foreach (WallSource source in sources.Where(s => s.IsIfc && s.Walls.Count > 0))
            {
                string path = source.IsAttached ? source.IfcFilePath
                    : _detection.IfcFileOf(WallModels.First(m => m.Id == source.LinkInstanceId).Link);
                if (!string.IsNullOrEmpty(path)) files.Add((source, path));
            }
            var notes = new string[files.Count];
            System.Threading.Tasks.Parallel.For(0, files.Count, i =>
            {
                if (!System.IO.File.Exists(files[i].Path)) return;
                files[i].Source.File = LoadIfcFile(files[i].Path, out string error);
                if (error != null) notes[i] = $"{System.IO.Path.GetFileName(files[i].Path)} could not be read ({error})";
            });
            return notes.Where(n => n != null).ToList();
        }

        /// <summary>What was found, for the status line; the rest goes into <see cref="WallsDetails"/>.</summary>
        private string WallsFound(List<WallLineGroup> groups)
        {
            int models = _lastDetection.Sources.Count(s => s.HasWalls);
            FloorCut floor = _lastDetection.Floor;
            WallsDetails = $"{PageSummaries.Count(_lastDetection.WallCount, "wall")} of {PageSummaries.Count(groups.Count, "type")}, read from {PageSummaries.Count(models, "model")}{WallFloorNote()}." +
                (floor != null && floor.RaisedM.Count > 0
                    ? $"\nPart of the floor is {string.Join(" and ", floor.RaisedM.Select(z => (z - floor.LevelM).ToString("F1", CultureInfo.InvariantCulture)))} m higher." : "") +
                (_lastDetection.Duplicates > 0 ? $"\n{PageSummaries.Count(_lastDetection.Duplicates, "wall")} found in two models {(_lastDetection.Duplicates == 1 ? "counts" : "count")} once." : "");
            return PageSummaries.WallsFound(_lastDetection.WallCount, groups.Count, WallsToCheck, _detection.LevelName);
        }

        /// <summary>
        /// Sets the floor walls are detected on: the active plan view's level and view-range cut plane, else
        /// <see cref="AnalysisLevelElevation"/> cut at listener height. False when neither says which floor.
        /// </summary>
        private bool ResolveWallFloor(Document doc)
        {
            if (SetFloorFrom(_uiApp.ActiveUIDocument?.ActiveView)) return true;
            if (!(AnalysisLevelElevation() is double level)) return false;
            _detection.PlanViewId = 0;
            _detection.LevelName = "";
            _detection.LevelElevationM = level;
            _detection.CutElevationM = level + 1.2;
            return true;
        }

        private bool SetFloorFrom(View view)
        {
            if (!RevitDataCollector.TryGetPlanCut(view, out string name, out double levelM, out double cutM)) return false;
            _detection.PlanViewId = RevitCompat.GetIdValue(view.Id);
            _detection.LevelName = name;
            _detection.LevelElevationM = levelM;
            _detection.CutElevationM = cutM;
            return true;
        }

        /// <summary>
        /// The floor of the last detection, from its plan as it is now (its cut plane may have been moved), else as stored.
        /// An area detected before the floor was stored takes the active plan's.
        /// </summary>
        private void ResolveStoredFloor(Document doc)
        {
            if (_detection.PlanViewId != 0 && SetFloorFrom(doc.GetElement(RevitCompat.ToElementId(_detection.PlanViewId)) as View)) return;
            if (_detection.CutElevationM == null) ResolveWallFloor(doc);
        }

        /// <summary>" on 10. korrus (cut at 31.20 m)" for messages; empty when the floor is not known.</summary>
        private string WallFloorNote() =>
            _detection.CutElevationM is double cut
                ? FormattableString.Invariant($" on {(!string.IsNullOrEmpty(_detection.LevelName) ? _detection.LevelName : FormattableString.Invariant($"the floor at {_detection.LevelElevationM:F2} m"))} (cut at {cut:F2} m)")
                : "";

        /// <summary>
        /// Without picked boundary lines, the boundary is the outline of the detected walls, on their floor.
        /// </summary>
        private bool ApplyWallBoundary(List<WallLineGroup> groups)
        {
            if (_boundaryLineIds.Count > 0) return false;
            double floor = _detection.LevelElevationM
                ?? groups.SelectMany(g => g.Segments).Select(s => s.BaseElevationM).DefaultIfEmpty(0).Min();
            RoomPolygon boundary = JobInputBuilder.BoundaryFromWallGroups(groups, floor);
            if (boundary == null) return false;
            DetectedRooms.Clear();
            DetectedRooms.Add(boundary);
            FileLogger.Log($"Boundary from walls: {boundary.Vertices.Count} pts, area={boundary.Area:F1}m², floorElev={floor:F3}m");
            return true;
        }

        /// <summary>The boundary's floor, else the speakers' most common level, else none.</summary>
        private double? AnalysisLevelElevation()
        {
            if (DetectedRooms.Count > 0) return DetectedRooms[0].FloorElevationM;
            var levels = SpeakerGroups.SelectMany(g => g.GetGroup().Instances)
                .Where(i => !string.IsNullOrEmpty(i.LevelName)).Select(i => i.LevelElevationM).ToList();
            if (levels.Count == 0) return null;
            return levels.GroupBy(e => e).OrderByDescending(g => g.Count()).First().Key;
        }
    }
}
