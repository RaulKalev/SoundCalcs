using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using SoundCalcs.Compute;
using SoundCalcs.Domain;
using SoundCalcs.UI.Language;
using SoundCalcs.Report;

namespace SoundCalcs.UI.ViewModels
{
    /// <summary>A speaker the layout can be made with: a type in the list, or a product of the library.</summary>
    public class SpeakerChoice
    {
        public string Name { get; set; } = "";

        /// <summary>What the calculation takes it for, or a warning that nobody entered its data.</summary>
        public string Detail { get; set; } = "";
        public SpeakerTypeGroup Speaker { get; set; }

        /// <summary>A product that comes with SoundCalcs, not one the user has in the model or saved.</summary>
        public bool IsBuiltIn { get; set; }

        /// <summary>The speaker's name in the library; null for a type of the model that has no data from there.</summary>
        public string LibraryName { get; set; }

        public override string ToString() => Name;
    }

    /// <summary>One room in the list of rooms to lay out.</summary>
    public class LayoutRoomItem : INotifyPropertyChanged
    {
        private readonly Action<LayoutRoomItem> _ticked;
        private bool _isChecked;
        private string _facts = "";

        public LayoutRoomItem(RoomSettings room, bool isChecked, Action<LayoutRoomItem> ticked)
        {
            Room = room;
            _isChecked = isChecked;
            _ticked = ticked;
        }

        /// <summary>The room's settings hold a point inside it, which is how the room is told apart.</summary>
        public RoomSettings Room { get; }
        public string Name { get; private set; } = "";

        public string Facts
        {
            get => _facts;
            private set { _facts = value; Raise(nameof(Facts)); }
        }

        public bool IsChecked
        {
            get => _isChecked;
            set { if (_isChecked == value) return; _isChecked = value; Raise(nameof(IsChecked)); _ticked(this); }
        }

        internal void Show(string name, string facts, bool isChecked)
        {
            Name = name;
            Raise(nameof(Name));
            Facts = facts;
            _isChecked = isChecked;
            Raise(nameof(IsChecked));
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>
    /// "Suggest a speaker layout" on the Run page: which speaker, which targets, which rooms. The targets are the project's
    /// criteria, so Results and the report judge the layout by the same values. Revit-free.
    /// </summary>
    public class LayoutOptionsViewModel : INotifyPropertyChanged
    {
        /// <summary>Rooms under this size (shafts, cupboards) are not ticked by themselves.</summary>
        public const double SmallRoomM2 = 4;

        public const string LibraryFamily = SpeakerLibrary.FamilyName;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private readonly Action _criteriaChanged;
        private ReportCriteria _criteria = new ReportCriteria();
        private bool _hasBoundary;

        // What the user ticked or cleared; the other rooms follow the speakers
        private readonly Dictionary<RoomSettings, bool> _ticks = new Dictionary<RoomSettings, bool>();

        // The products that come with SoundCalcs are hundreds: only those chosen in the library window are in the list
        private readonly Dictionary<string, SpeakerMounting> _chosen = new Dictionary<string, SpeakerMounting>(StringComparer.OrdinalIgnoreCase);
        private List<SpeakerTypeGroup> _types = new List<SpeakerTypeGroup>();
        private List<SpeakerLibraryEntry> _library = new List<SpeakerLibraryEntry>();

        /// <param name="criteriaChanged">Called when a target was edited here: the project is saved and Results judged again.</param>
        public LayoutOptionsViewModel(Action criteriaChanged) { _criteriaChanged = criteriaChanged; }

        public ObservableCollection<SpeakerChoice> Speakers { get; } = new ObservableCollection<SpeakerChoice>();
        public ObservableCollection<LayoutRoomItem> Rooms { get; } = new ObservableCollection<LayoutRoomItem>();

        private SpeakerChoice _speaker;
        public SpeakerChoice Speaker
        {
            get => _speaker;
            set { _speaker = value; Raise(nameof(Speaker)); Raise(nameof(SpeakerDetail)); Raise(nameof(HeightHint)); RaiseReady(); }
        }

        public string SpeakerDetail => _speaker?.Detail ?? "Choose a type of the model or a speaker of the library";

        /// <summary>Takes a speaker chosen in the library window.</summary>
        /// <param name="mounting">Ceiling or wall, for a speaker that hangs either way; otherwise Unknown.</param>
        public void Choose(SpeakerLibraryEntry entry, SpeakerMounting mounting)
        {
            if (entry == null) return;
            _chosen[entry.Name] = mounting;
            UpdateSpeakers();
            Speaker = Speakers.FirstOrDefault(c => c.LibraryName == entry.Name) ?? Speaker;
        }

        // ---- Targets ----

        public bool CheckLevel
        {
            get => _criteria.CheckSplMinA;
            set { if (_criteria.CheckSplMinA == value) return; _criteria.CheckSplMinA = value; CriteriaEdited(); }
        }

        public double LevelDbA
        {
            get => _criteria.SplMinDbA;
            set { InRange(value, 30, 120, "dBA"); if (_criteria.SplMinDbA == value) return; _criteria.SplMinDbA = value; CriteriaEdited(); }
        }

        public bool CheckSti
        {
            get => _criteria.CheckStiMin;
            set { if (_criteria.CheckStiMin == value) return; _criteria.CheckStiMin = value; CriteriaEdited(); }
        }

        public double Sti
        {
            get => _criteria.StiMin;
            set { InRange(value, 0.2, 0.9, ""); if (_criteria.StiMin == value) return; _criteria.StiMin = value; CriteriaEdited(); }
        }

        /// <summary>The other criteria that are switched on: they have to be met too.</summary>
        public string OtherTargets
        {
            get
            {
                var t = new ReportText(ReportLanguage.English);
                var others = CriteriaEvaluator.Targets(_criteria, t).Where(x => x.Name != t.CritSplMinA && x.Name != t.CritStiMin)
                    .Select(x => char.ToLowerInvariant(x.ShortName[0]) + x.ShortName.Substring(1) + " " + x.Target).ToList();
                string points = _criteria.PointCoverage < 1
                    ? $"at {(_criteria.PointCoverage * 100).ToString("0.#", Inv)} % of the listening points" : "at every listening point";
                return others.Count == 0 ? $"Has to be met {points}." : $"Has to be met {points}, and so do {string.Join(" and ", others)}.";
            }
        }

        private void CriteriaEdited()
        {
            RaiseTargets();
            _criteriaChanged?.Invoke();
        }

        private void RaiseTargets()
        {
            foreach (string p in new[] { nameof(CheckLevel), nameof(LevelDbA), nameof(CheckSti), nameof(Sti), nameof(OtherTargets) }) Raise(p);
            RaiseReady();
        }

        // ---- Mounting height ----

        private double? _height;
        /// <summary>Height above the floor; empty = automatic (<see cref="HeightHint"/>).</summary>
        public string Height
        {
            get => _height?.ToString("0.##", Inv) ?? "";
            set
            {
                string text = (value ?? "").Trim().Replace(',', '.');
                if (text.Length == 0) _height = null;
                else
                {
                    if (!double.TryParse(text, NumberStyles.Float, Inv, out double v)) throw new ArgumentException("Enter a number, or leave the field empty.");
                    InRange(v, 1, 30, "m");
                    _height = v;
                }
                Raise(nameof(Height));
            }
        }

        public string HeightHint => _speaker?.Speaker.Mapping.ProfileSource == ProfileSourceType.WallMounted
            ? $"Above the floor. Empty = {LayoutSuggester.WallMountHeightM.ToString("0.0", Inv)} m on the wall"
            : "Above the floor. Empty = at each room's ceiling";

        // ---- Rooms ----

        public string RoomsSummary => Rooms.Count == 0 ? "The rooms appear here once the walls are detected"
            : $"{Rooms.Count(r => r.IsChecked)} of {Rooms.Count} ticked. The other rooms keep the speakers they have.";

        public void TickAll(bool ticked)
        {
            foreach (LayoutRoomItem r in Rooms) r.IsChecked = ticked;
        }

        private void RoomTicked(LayoutRoomItem item)
        {
            _ticks[item.Room] = item.IsChecked;
            Raise(nameof(RoomsSummary));
            RaiseReady();
        }

        // ---- Ready to go ----

        /// <summary>Why no layout can be suggested now, or null.</summary>
        public string BlockedReason =>
            !_hasBoundary ? "Detect the walls on the Model page first."
            : _speaker == null ? "Choose a speaker."
            : !Rooms.Any(r => r.IsChecked) ? "Tick at least one room."
            : CriteriaEvaluator.Targets(_criteria, new ReportText(ReportLanguage.English)).Count == 0 ? "Switch on at least one target."
            : null;

        public bool IsReady => BlockedReason == null;

        private void RaiseReady() { Raise(nameof(BlockedReason)); Raise(nameof(IsReady)); }

        public LayoutRequest Request(AnalysisArea area, string name) => new LayoutRequest
        {
            Area = area,
            RoomPoints = Rooms.Where(r => r.IsChecked).Select(r => r.Room.Anchor).ToList(),
            Speaker = _speaker.Speaker.Clone(),
            Criteria = _criteria.Clone(),
            MountingHeightM = _height,
            Name = name
        };

        // ---- Following the other pages ----

        /// <summary>Shows what the pages hold now. Choices and ticks made here stay.</summary>
        public void Update(IEnumerable<RoomRowViewModel> rooms, IEnumerable<SpeakerTypeGroup> groups,
            IEnumerable<SpeakerLibraryEntry> library, ReportCriteria criteria, RoomSelection onlyIn)
        {
            _criteria = criteria ?? new ReportCriteria();
            var types = groups.ToList();
            _types = types;
            _library = (library ?? Enumerable.Empty<SpeakerLibraryEntry>()).ToList();
            UpdateSpeakers();

            var rows = rooms.Where(r => !double.IsNaN(r.Settings.AnchorX)).ToList();
            _hasBoundary = rows.Count > 0;
            var speakers = types.SelectMany(g => g.Instances).ToList();
            // A room lies in the open area's outline too, but not on its floor: ContainsPoint leaves the holes out
            var counts = rows.Select(r => speakers.Count(s => r.Room.ContainsSpeakerPosition(s.Position) && JobInputBuilder.IsOnFloorOf(s, r.Room))).ToList();
            bool Default(int i) =>
                onlyIn != null && onlyIn.IsValid ? onlyIn.Polygon.ContainsPoint(rows[i].Settings.Anchor)
                : counts.Any(n => n > 0) ? counts[i] > 0 : rows[i].Room.EffectiveAreaM2 >= SmallRoomM2;

            if (!rows.Select(r => r.Settings).SequenceEqual(Rooms.Select(r => r.Room)))
            {
                Rooms.Clear();
                foreach (RoomRowViewModel r in rows) Rooms.Add(new LayoutRoomItem(r.Settings, false, RoomTicked));
            }
            for (int i = 0; i < rows.Count; i++)
                Rooms[i].Show(rows[i].RoomName, rows[i].FloorAreaText + " · " + (counts[i] == 0 ? "no speakers" : counts[i] == 1 ? "1 speaker" : counts[i] + " speakers"),
                    _ticks.TryGetValue(rows[i].Settings, out bool ticked) ? ticked : Default(i));

            Raise(nameof(RoomsSummary));
            RaiseTargets();
        }

        private void UpdateSpeakers()
        {
            var choices = _types.Select(g => new SpeakerChoice
            {
                Name = string.IsNullOrWhiteSpace(g.TypeName) ? g.FamilyName : g.TypeName, Detail = Describe(g.Mapping), Speaker = g,
                LibraryName = g.FamilyName == LibraryFamily ? g.TypeName : null
            }).ToList();
            foreach (SpeakerLibraryEntry e in _library)
            {
                string key = LibraryFamily + " : " + e.Name;
                bool chosen = _chosen.TryGetValue(e.Name, out SpeakerMounting mounting);
                if (e.IsBuiltIn && !chosen || _types.Any(g => g.TypeKey == key)) continue;
                SpeakerProfileMapping data = SpeakerLibrary.Apply(e, null, mounting);
                data.TypeKey = key;
                choices.Add(new SpeakerChoice
                {
                    Name = e.Name + UiText.T(" (library)"), Detail = Describe(data), IsBuiltIn = e.IsBuiltIn, LibraryName = e.Name,
                    Speaker = new SpeakerTypeGroup { TypeKey = key, FamilyName = LibraryFamily, TypeName = e.Name, Mapping = data }
                });
            }
            if (choices.Select(Key).SequenceEqual(Speakers.Select(Key)))
            {
                // The same speakers: only their data may have changed
                for (int i = 0; i < choices.Count; i++) { Speakers[i].Speaker = choices[i].Speaker; Speakers[i].Detail = choices[i].Detail; }
                Raise(nameof(SpeakerDetail));
                Raise(nameof(HeightHint));
                return;
            }
            string selected = _speaker?.Speaker.TypeKey;
            Speakers.Clear();
            foreach (SpeakerChoice c in choices) Speakers.Add(c);
            // Never one of the products that come with SoundCalcs by itself: which product to buy is the user's choice
            Speaker = Speakers.FirstOrDefault(c => c.Speaker.TypeKey == selected) ?? Speakers.FirstOrDefault(c => !c.IsBuiltIn);
        }

        static string Key(SpeakerChoice c) => c.Speaker.TypeKey + "|" + c.Name;

        static string Describe(SpeakerProfileMapping m)
        {
            string kind = m.ProfileSource == ProfileSourceType.SimpleOmni ? "Omnidirectional"
                : (m.ProfileSource == ProfileSourceType.WallMounted ? "Wall-mounted" : "Ceiling cone")
                    + (!string.IsNullOrEmpty(m.DirectivityFilePath) || m.CoverageAngleByBandDeg != null ? ", measured coverage"
                        : ", " + (2 * m.ConeHalfAngleDeg).ToString("0.#", Inv) + "°");
            string text = $"{kind}, {m.OnAxisSplDb.ToString("0.#", Inv)} dB at 1 m";
            if (m.LevelIsCalculated) text += $" ({m.TapPowerW.Value.ToString("0.##", Inv)} W)";
            return m.IsDefault ? text + ". These are the starting values: enter the speaker's own on the Speakers page first." : text;
        }

        static void InRange(double value, double min, double max, string unit)
        {
            if (!(value >= min && value <= max))
                throw new ArgumentException($"Enter a value from {min.ToString("0.##", Inv)} to {max.ToString("0.##", Inv)} {unit}".TrimEnd() + ".");
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
