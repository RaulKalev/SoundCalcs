using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Autodesk.Revit.DB;
using SoundCalcs.Domain;
using SoundCalcs.IO;
using SoundCalcs.Revit;

namespace SoundCalcs.UI.ViewModels
{
    /// <summary>The Room page's table of rooms: ceiling height and background noise per room.</summary>
    public partial class MainViewModel
    {
        // Every room's values, including rooms that are gone for now (walls cleared, then detected again)
        private List<RoomSettings> _roomSettings = new List<RoomSettings>();

        /// <summary>The rooms the calculation splits the boundary into.</summary>
        public ObservableCollection<RoomRowViewModel> RoomRows { get; } = new ObservableCollection<RoomRowViewModel>();

        private RoomRowViewModel _selectedRoomRow;
        /// <summary>The room whose noise is shown per band under the table.</summary>
        public RoomRowViewModel SelectedRoomRow
        {
            get => _selectedRoomRow;
            set
            {
                if (ReferenceEquals(_selectedRoomRow, value)) return;
                _selectedRoomRow = value;
                OnPropertyChanged(nameof(SelectedRoomRow));
                OnPropertyChanged(nameof(HasSelectedRoomRow));
            }
        }

        public bool HasSelectedRoomRow => _selectedRoomRow != null;

        // ---- Area noise preset ----

        /// <summary>"Custom" and the NC / NR curves, for the area's noise.</summary>
        public List<string> AreaNoiseChoices { get; } =
            new[] { RoomRowViewModel.CustomNoise }.Concat(NoisePresets.All.Select(p => p.Name)).ToList();

        private bool _settingAreaNoise;

        /// <summary>The curve the area's noise values are, else "Custom"; choosing a curve fills them in.</summary>
        public string AreaNoiseChoice
        {
            get => NoisePresets.Match(GetNoiseArray())?.Name ?? RoomRowViewModel.CustomNoise;
            set
            {
                double[] n = NoisePresets.Find(value)?.Bands;
                if (n == null) return;   // "Custom": the values stay, edit them in the table
                _settingAreaNoise = true;
                try
                {
                    Noise_125 = n[0]; Noise_250 = n[1]; Noise_500 = n[2]; Noise_1k = n[3];
                    Noise_2k = n[4]; Noise_4k = n[5]; Noise_8k = n[6];
                }
                finally { _settingAreaNoise = false; }
                OnPropertyChanged(nameof(AreaNoiseChoice));
            }
        }

        // ---- Keeping the table in step with the walls ----

        private System.Windows.Threading.DispatcherTimer _roomRowsTimer;

        /// <summary>Rebuilds the table shortly: clearing and adding walls one by one would otherwise find the rooms every time.</summary>
        private void ScheduleRoomRows()
        {
            if (_loading) return;
            if (_roomRowsTimer == null)
            {
                _roomRowsTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                _roomRowsTimer.Tick += (s, e) => { UpdateRoomRows(); RefreshPreflightItems(); };
            }
            _roomRowsTimer.Stop();
            _roomRowsTimer.Start();
        }

        /// <summary>Speakers that show where the ceiling is.</summary>
        private IEnumerable<SpeakerInstance> CeilingSpeakers()
        {
            foreach (SpeakerGroupViewModel g in SpeakerGroups) g.GetMapping();
            return JobInputBuilder.CeilingSpeakers(SpeakerGroups.Select(g => g.GetGroup()));
        }

        /// <summary>The rooms of the layout with their heights and noise, as a run would use them.</summary>
        private List<RoomPolygon> RoomsWithSettings()
        {
            List<RoomPolygon> rooms = JobInputBuilder.BuildRooms(DetectedRooms, EnclosingSegments());
            JobInputBuilder.ApplyRoomSettings(rooms, CeilingSpeakers(), _roomSettings);
            return rooms;
        }

        private void UpdateRoomRows()
        {
            _roomRowsTimer?.Stop();
            List<RoomPolygon> rooms;
            try { rooms = RoomsWithSettings().OrderByDescending(r => r.EffectiveAreaM2).ToList(); }   // the main rooms first, not the shafts
            catch (Exception ex)
            {
                FileLogger.Log($"Rooms could not be listed: {ex.Message}");
                return;
            }

            var settings = new List<RoomSettings>();
            foreach (RoomPolygon room in rooms)
            {
                RoomSettings s = RoomSettings.For(room, _roomSettings);
                if (s == null)
                {
                    Vec2? inside = room.InteriorPoints(1).Cast<Vec2?>().FirstOrDefault();
                    s = new RoomSettings { AnchorX = inside?.X ?? double.NaN, AnchorY = inside?.Y ?? double.NaN };
                    if (inside != null) _roomSettings.Add(s);
                }
                settings.Add(s);
            }

            // The same rooms: keep the rows, so a cell being edited stays open
            if (settings.SequenceEqual(RoomRows.Select(r => r.Settings)))
            {
                for (int i = 0; i < rooms.Count; i++) RoomRows[i].Update(rooms[i]);
                return;
            }
            RoomSettings selected = _selectedRoomRow?.Settings;
            RoomRows.Clear();
            for (int i = 0; i < rooms.Count; i++)
                RoomRows.Add(new RoomRowViewModel(settings[i], rooms[i], GetNoiseArray, MinNoise, MaxNoise, OnRoomRowEdited));
            SelectedRoomRow = RoomRows.FirstOrDefault(r => ReferenceEquals(r.Settings, selected)) ?? RoomRows.FirstOrDefault();
        }

        private void OnRoomRowEdited()
        {
            UpdateRoomRows();
            RefreshPreflightItems();
            ScheduleSave();
        }

        /// <summary>The values worth storing with the area (rooms nothing is known about are found again from the walls).</summary>
        private List<RoomSettings> CaptureRoomSettings() =>
            _roomSettings.Where(s => s.AffectsResults || !string.IsNullOrEmpty(s.Name)).Select(s => s.Clone()).ToList();

        // ---- Reading the model ----

        /// <summary>
        /// Reads each room's ceiling height (and Revit room name) from the model. Typed heights stay. With
        /// <paramref name="quiet"/> (after the boundary or walls were read) the status line is left alone.
        /// </summary>
        public void ReadRoomsFromModel(bool quiet = false)
        {
            if (DetectedRooms.Count == 0)
            {
                if (!quiet) SayProblem("No boundary yet. Detect the walls on the Model page first.");
                return;
            }
            if (!FromCurrentProject(_layoutProjectKey, _layoutProjectName, "boundary", out string why))
            {
                if (!quiet) SayProblem(why);
                return;
            }

            UpdateRoomRows();
            var rows = RoomRows.ToList();
            var rooms = rows.Select(r => r.Room.Clone()).ToList();
            string areaId = _project?.ActiveArea?.Id;
            CurrentProject(out string projectKey, out _);
            List<int> links = RoomLinkIds();
            if (!quiet) StatusMessage = "Reading the rooms from the model...";

            _dispatcher.Enqueue(uiApp =>
            {
                List<ModelRoomInfo> found;
                try
                {
                    Document doc = uiApp.ActiveUIDocument?.Document;
                    if (doc == null) { if (!quiet) SetStatusFromRevitThread("No active document.", problem: true); return; }
                    CurrentProject(out string keyNow, out _);
                    if (!string.Equals(keyNow, projectKey, StringComparison.OrdinalIgnoreCase)) return;
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    found = new RevitDataCollector(doc).ReadRoomsFromModel(rooms, links);
                    FileLogger.Log($"Ceiling heights and names of {rooms.Count} room(s) read in {watch.Elapsed.TotalSeconds:F1} s");
                }
                catch (Exception ex)
                {
                    FileLogger.Log($"Reading the rooms from the model failed: {ex}");
                    if (!quiet) SetStatusFromRevitThread($"The ceiling heights could not be read: {ex.Message}", problem: true);
                    return;
                }
                _uiDispatcher?.Invoke(() => ApplyModelRooms(rows, found, areaId, quiet));
            });
        }

        private void ApplyModelRooms(List<RoomRowViewModel> rows, List<ModelRoomInfo> found, string areaId, bool quiet)
        {
            // Another area was opened, or the user started a calculation with the old values, in the meantime
            if (_project?.ActiveArea?.Id != areaId || IsUserRun)
            {
                if (!quiet) SayProblem("The ceiling heights were not taken over: the area changed or a calculation is running. Read them again.");
                return;
            }
            for (int i = 0; i < rows.Count; i++)
            {
                found[i].ApplyTo(rows[i].Settings, rows[i].Room);
                FileLogger.Log($"Model height of '{rows[i].RoomName}': {rows[i].Settings.ModelHeightM?.ToString("F2") ?? "-"} m " +
                    $"({rows[i].Settings.ModelHeightSource}), {found[i].Hits.Count}/{found[i].RayCount} rays, Revit room '{found[i].RevitRoomName}'");
            }
            UpdateRoomRows();
            RefreshPreflightItems();
            SaveSettingsCore();
            if (quiet) return;
            int read = rows.Count(r => r.Settings.ModelHeightM.HasValue), typed = rows.Count(r => r.Settings.CeilingHeightM.HasValue);
            StatusMessage = $"Height found in the model for {read} of {rows.Count} room(s)" +
                (typed > 0 ? $"; {typed} typed height(s) kept" : "") + ".";
        }
    }
}
