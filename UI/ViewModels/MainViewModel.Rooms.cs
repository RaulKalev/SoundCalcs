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
    /// <summary>The Room page's table of rooms: ceiling height, ceiling material and background noise per room.</summary>
    public partial class MainViewModel
    {
        // Every room's values, including rooms that are gone for now (walls cleared, then detected again)
        private List<RoomSettings> _roomSettings = new List<RoomSettings>();

        // What the user chose for the model's ceilings by their name
        private List<CeilingTypeChoice> _ceilingTypes = new List<CeilingTypeChoice>();

        /// <summary>The kinds of ceiling the model has above the rooms.</summary>
        public ObservableCollection<CeilingTypeRowViewModel> CeilingTypeRows { get; } = new ObservableCollection<CeilingTypeRowViewModel>();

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

        /// <summary>The values every area starts with (<see cref="OctaveBands.DefaultBackgroundNoise"/>): up to 3 dB under the NR-35 curve.</summary>
        private const string DefaultNoise = "Default (about NR-35)";

        /// <summary>The starting values, "Custom" and the NC / NR curves, for the area's noise.</summary>
        public List<string> AreaNoiseChoices { get; } =
            new[] { DefaultNoise, RoomRowViewModel.CustomNoise }.Concat(NoisePresets.All.Select(p => p.Name)).ToList();

        private bool _settingAreaNoise;

        /// <summary>The curve the area's noise values are, else "Custom"; choosing a curve fills them in.</summary>
        public string AreaNoiseChoice
        {
            get => NoisePresets.Match(GetNoiseArray())?.Name
                ?? (GetNoiseArray().SequenceEqual(OctaveBands.DefaultBackgroundNoise) ? DefaultNoise : RoomRowViewModel.CustomNoise);
            set
            {
                double[] n = value == DefaultNoise ? OctaveBands.DefaultBackgroundNoise : NoisePresets.Find(value)?.Bands;
                if (n == null)   // "Custom": the values stay, edit them in the table
                {
                    if (value != null) IsBandsOpen = true;
                    return;
                }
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

        // ---- How things stand, without opening anything ----

        /// <summary>Which rooms' ceiling height is known, and what is assumed for the others.</summary>
        public PageSummaries.Ceilings CeilingHeights =>
            PageSummaries.CeilingHeights(RoomRows.Select(r => r.Room), Compute.SPLCalculator.DefaultCeilingHeightM);

        /// <summary>What is known about the ceilings' material.</summary>
        public PageSummaries.Ceilings CeilingMaterials =>
            PageSummaries.CeilingMaterials(RoomRows.Select(r => r.Room), CeilingTypeRows.Select(t => t.Type), _ceilingsWereRead);

        /// <summary>Which rooms the ceiling chosen for the area counts for.</summary>
        public string CeilingSurfaceHint => PageSummaries.CeilingCountsFor(RoomRows.Select(r => r.Room));

        public string CeilingTypesText => PageSummaries.CeilingTypes(CeilingTypeRows.Count, CeilingTypeRows.Count(t => t.Type.IsUnknown));

        public string RoomCountText => RoomRows.Count == 1 ? "1 room" : $"{RoomRows.Count} rooms";

        public string ListeningPointsText => PageSummaries.ListeningPoints(GridSpacing, ReceiverHeight);

        public string HumidityText => Humidity.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " %";

        public string BandsText => PageSummaries.Bands(RT60_1k, Noise_1k, AutoRt60PerRoom);

        public string RoomIntro => AutoRt60PerRoom
            ? "Set what the floor and the ceiling are made of: they decide how long a room echoes, and an echo blurs speech. The rest has good starting values."
            : "The reverberation is the one typed under Details. Automatic works it out from the floor, the ceiling and the walls.";

        public string ReverberationHint => AutoRt60PerRoom
            ? "Estimated for each room from its size and surfaces"
            : "The same for every room, set under Details";

        public string BandsHint => AutoRt60PerRoom
            ? "RT60 is estimated for each room, so the row here is not used."
            : "These count for every room.";

        // ---- Folded rows that open by themselves ----

        private bool _isBandsOpen, _isPointsOpen, _isAirOpen, _isSpeakerSourceOpen, _isCeilingTypesOpen;

        /// <summary>The ceilings in the model: opens when some of them don't say what they are made of.</summary>
        public bool IsCeilingTypesOpen { get => _isCeilingTypesOpen; set { _isCeilingTypesOpen = value; OnPropertyChanged(nameof(IsCeilingTypesOpen)); } }

        /// <summary>The Room page's octave-band table: opens when its values are chosen to count, or one is not valid.</summary>
        public bool IsBandsOpen { get => _isBandsOpen; set { _isBandsOpen = value; OnPropertyChanged(nameof(IsBandsOpen)); } }

        public bool IsPointsOpen { get => _isPointsOpen; set { _isPointsOpen = value; OnPropertyChanged(nameof(IsPointsOpen)); } }

        public bool IsAirOpen { get => _isAirOpen; set { _isAirOpen = value; OnPropertyChanged(nameof(IsAirOpen)); } }

        /// <summary>The Speakers page's category and line parameter: opens when no speaker is found.</summary>
        public bool IsSpeakerSourceOpen { get => _isSpeakerSourceOpen; set { _isSpeakerSourceOpen = value; OnPropertyChanged(nameof(IsSpeakerSourceOpen)); } }

        /// <summary>A value that has to be corrected must not stay folded away.</summary>
        private void OpenFoldWith(string property)
        {
            if (property.StartsWith("RT60_", StringComparison.Ordinal) || property.StartsWith("Noise_", StringComparison.Ordinal)) IsBandsOpen = true;
            else if (property == nameof(Humidity)) IsAirOpen = true;
            else if (property != nameof(MinSplThreshold)) IsPointsOpen = true;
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

        /// <summary>The rooms of the layout with their ceilings and noise, as a run would use them.</summary>
        private List<RoomPolygon> RoomsWithSettings()
        {
            List<RoomPolygon> rooms = JobInputBuilder.BuildRooms(DetectedRooms, EnclosingSegments());
            JobInputBuilder.ApplyRoomSettings(rooms, CeilingSpeakers(), _roomSettings, _ceilingTypes);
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
                UpdateCeilingTypeRows();
                return;
            }
            RoomSettings selected = _selectedRoomRow?.Settings;
            RoomRows.Clear();
            for (int i = 0; i < rooms.Count; i++)
                RoomRows.Add(new RoomRowViewModel(settings[i], rooms[i], GetNoiseArray, MinNoise, MaxNoise, OnRoomRowEdited));
            SelectedRoomRow = RoomRows.FirstOrDefault(r => ReferenceEquals(r.Settings, selected)) ?? RoomRows.FirstOrDefault();
            UpdateCeilingTypeRows();
            OnPropertyChanged(nameof(RoomCountText));
            OnPropertyChanged(nameof(WallsSummary));
        }

        private void UpdateCeilingTypeRows()
        {
            List<CeilingTypeUse> types = CeilingTypeUse.In(RoomRows.Select(r => (r.Room, r.Settings)), _ceilingTypes);
            // The same types: keep the rows, or the list the user is choosing from would close
            if (types.Select(t => t.Name).SequenceEqual(CeilingTypeRows.Select(t => t.Type.Name), StringComparer.OrdinalIgnoreCase))
                for (int i = 0; i < types.Count; i++) CeilingTypeRows[i].Update(types[i]);
            else
            {
                CeilingTypeRows.Clear();
                foreach (CeilingTypeUse t in types) CeilingTypeRows.Add(new CeilingTypeRowViewModel(t, ChooseCeilingType));
            }
            foreach (string name in new[] { nameof(CeilingHeights), nameof(CeilingMaterials), nameof(CeilingSurfaceHint), nameof(CeilingTypesText) }) OnPropertyChanged(name);
        }

        private void ChooseCeilingType(string name, WallAbsorptionPreset? surface, bool isChoice)
        {
            _ceilingTypes.RemoveAll(t => CeilingTypeChoice.SameName(t.Name, name));
            if (isChoice) _ceilingTypes.Add(new CeilingTypeChoice { Name = name, Surface = surface });
            OnRoomRowEdited();
        }

        /// <summary>The names of the ceilings above the area's rooms.</summary>
        private List<string> CeilingNames() => RoomRows.Where(r => r.Settings.ModelCeiling != null)
            .SelectMany(r => r.Settings.ModelCeiling).Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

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
        /// Reads each room's ceiling height and material (and Revit room name) from the model. What was typed or chosen stays. With
        /// <paramref name="quiet"/> (after the boundary or walls were read) the status line is left alone.
        /// </summary>
        public void ReadRoomsFromModel(bool quiet = false)
        {
            if (DetectedRooms.Count == 0)
            {
                if (!quiet) SayProblem("No walls yet. Detect them on the Model page first.");
                return;
            }
            if (!FromCurrentProject(_layoutProjectKey, _layoutProjectName, "floor", out string why))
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
                    if (doc == null) { if (!quiet) SetStatusFromRevitThread(NoModel, problem: true); return; }
                    CurrentProject(out string keyNow, out _);
                    if (!string.Equals(keyNow, projectKey, StringComparison.OrdinalIgnoreCase)) return;
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    found = new RevitDataCollector(doc).ReadRoomsFromModel(rooms, links);
                    FileLogger.Log($"Ceilings and names of {rooms.Count} room(s) read in {watch.Elapsed.TotalSeconds:F1} s");
                }
                catch (Exception ex)
                {
                    FileLogger.Log($"Reading the rooms from the model failed: {ex}");
                    if (!quiet) SetStatusFromRevitThread($"The ceilings could not be read: {ex.Message}", problem: true);
                    return;
                }
                _uiDispatcher?.Invoke(() => ApplyModelRooms(rows, found, areaId, quiet));
            });
        }

        // The model's ceilings were read for the rooms of the active area: what is still missing is not in the model
        private bool _ceilingsWereRead;

        private void ApplyModelRooms(List<RoomRowViewModel> rows, List<ModelRoomInfo> found, string areaId, bool quiet)
        {
            // Another area was opened, or the user started a calculation with the old values, in the meantime
            if (_project?.ActiveArea?.Id != areaId || IsUserRun)
            {
                if (!quiet) SayProblem("The ceilings were not taken over: the area changed or a calculation is running. Read them again.");
                return;
            }
            List<string> before = CeilingNames();
            for (int i = 0; i < rows.Count; i++)
            {
                RoomSettings s = rows[i].Settings;
                found[i].ApplyTo(s, rows[i].Room);
                FileLogger.Log($"Model height of '{rows[i].RoomName}': {s.ModelHeightM?.ToString("F2") ?? "-"} m " +
                    $"({s.ModelHeightSource}), {found[i].Hits.Count}/{found[i].RayCount} rays, Revit room '{found[i].RevitRoomName}'" +
                    (s.ModelCeiling == null ? "" : $"; {s.ModelCeilingSource}: " + string.Join(", ", s.ModelCeiling.Select(p => $"'{p.Name}' {p.Surface?.ToString() ?? "?"} {p.Share:P0}"))));
            }
            // What tells a ceiling's material, or fails to, for the types nobody could read
            foreach (var type in found.SelectMany(f => f.Hits).Where(h => CeilingMaterialEstimator.Estimate(h) == null).GroupBy(h => h.TypeName))
                FileLogger.Log($"Ceiling of unknown material '{type.Key}': layers [{string.Join("; ", type.First().Layers)}], seen '{type.First().FaceMaterial}', notes '{type.First().Notes}'");
            CeilingTypeChoice.TakeOver(_ceilingTypes, CeilingNames().Except(before, StringComparer.OrdinalIgnoreCase),
                _project.Areas.Where(a => a.Id != areaId).SelectMany(a => a.CeilingTypes));
            _ceilingsWereRead = true;
            UpdateRoomRows();
            if (CeilingTypeRows.Any(t => t.Type.IsUnknown)) IsCeilingTypesOpen = true;
            RefreshPreflightItems();
            SaveSettingsCore();
            if (quiet) return;
            int read = rows.Count(r => r.Settings.ModelHeightM.HasValue), typed = rows.Count(r => r.Settings.CeilingHeightM.HasValue);
            int material = rows.Count(r => r.Room.CeilingParts != null && r.Settings.CeilingSurface == null);
            StatusMessage = $"Height found in the model for {read} of {PageSummaries.Count(rows.Count, "room")}, ceiling material for {material}" +
                (typed > 0 ? $"; {PageSummaries.Count(typed, "typed height")} kept" : "") + ".";
        }
    }
}
