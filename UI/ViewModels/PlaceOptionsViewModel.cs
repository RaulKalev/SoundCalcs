using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using SoundCalcs.Domain;

namespace SoundCalcs.UI.ViewModels
{
    /// <summary>A family type in the list "Place as".</summary>
    public class PlaceTypeChoice
    {
        public string Name { get; set; } = "";
        public PlaceableType Type { get; set; }
        public override string ToString() => Name;
    }

    /// <summary>One suggested speaker type and the family type of the model it is placed as.</summary>
    public class PlaceTypeRow : INotifyPropertyChanged
    {
        private readonly Action<PlaceTypeRow> _chosen;
        private PlaceTypeChoice _choice;
        private string _label = "", _detail = "";
        private bool _needsCare;

        public PlaceTypeRow(string suggestedKey, Action<PlaceTypeRow> chosen)
        {
            SuggestedKey = suggestedKey;
            _chosen = chosen;
        }

        public string SuggestedKey { get; }
        public ObservableCollection<PlaceTypeChoice> Choices { get; } = new ObservableCollection<PlaceTypeChoice>();

        public PlaceTypeChoice Choice
        {
            get => _choice;
            set { if (_choice == value) return; _choice = value; Raise(nameof(Choice)); _chosen(this); }
        }

        public string Label { get => _label; internal set { _label = value; Raise(nameof(Label)); } }

        /// <summary>The family's name, or what there is to know before placing the layout as this type.</summary>
        public string Detail { get => _detail; internal set { _detail = value; Raise(nameof(Detail)); } }
        public bool NeedsCare { get => _needsCare; internal set { _needsCare = value; Raise(nameof(NeedsCare)); } }

        /// <summary>Shows another list or choice that the user did not make.</summary>
        internal void Show(List<PlaceTypeChoice> choices, PlaceTypeChoice choice)
        {
            if (!choices.Select(c => (c.Name, c.Type.TypeId)).SequenceEqual(Choices.Select(c => (c.Name, c.Type.TypeId))))
            {
                Choices.Clear();                    // the drop-down list clears the choice with it
                foreach (PlaceTypeChoice c in choices) Choices.Add(c);
            }
            else for (int i = 0; i < choices.Count; i++) Choices[i].Type = choices[i].Type;
            _choice = choice == null ? null : Choices.First(c => c.Type.TypeId == choice.Type.TypeId);
            Raise(nameof(Choice));
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>
    /// "Place in Revit" on the Results page: the suggested speakers of the shown area become real ones of the model. Which family
    /// types they become, whether they go into the ceiling's tiles, and what happens to the speakers that are there. Revit-free.
    /// </summary>
    public class PlaceOptionsViewModel : INotifyPropertyChanged
    {
        private readonly bool _readsTiles;
        private readonly Dictionary<string, string> _chosenKeys = new Dictionary<string, string>();     // suggested type → chosen type
        private readonly List<ShownTiles> _shownTiles = new List<ShownTiles>();
        private List<SpeakerTypeGroup> _groups = new List<SpeakerTypeGroup>();
        private List<RoomPolygon> _rooms = new List<RoomPolygon>();
        private List<SpeakerLibraryEntry> _library = new List<SpeakerLibraryEntry>();
        private List<PlaceableType> _types;         // null = not read yet
        private string _category = "";
        private List<int> _there = new List<int>();
        private bool _showing;

        /// <param name="readsTiles">Whether this Revit tells the tiles of its ceilings.</param>
        public PlaceOptionsViewModel(bool readsTiles) { _readsTiles = readsTiles; }

        // ---- What there is to place ----

        public ObservableCollection<PlaceTypeRow> Types { get; } = new ObservableCollection<PlaceTypeRow>();

        public int SuggestedCount => _groups.Sum(g => g.Instances.Count(i => i.IsSuggested));
        public bool HasSuggested => SuggestedCount > 0;

        /// <summary>Said beside the button.</summary>
        public string Line => SuggestedCount == 1 ? "1 speaker is suggested and is not in the Revit model."
            : $"{SuggestedCount} speakers are suggested and are not in the Revit model.";

        /// <summary>The choices in one line, for the folded row.</summary>
        public string Summary
        {
            get
            {
                if (_types == null || _types.Count == 0 || Types.Any(t => t.Choice == null)) return "Choose the family type first";
                if (BlockedReason != null) return "Choose another family type";
                return "As " + string.Join(" and ", Types.Select(t => t.Choice.Name).Distinct())
                    + (InTiles && HasCeilingSpeakers ? ", in ceiling tiles" : "") + (ReplacesOld ? $", {PageSummaries.Count(OldCount, "old one")} deleted" : "");
            }
        }

        private bool _isOpen;
        /// <summary>The choices are unfolded.</summary>
        public bool IsOpen { get => _isOpen; set { _isOpen = value; Raise(nameof(IsOpen)); } }

        // ---- Tiles ----

        /// <summary>Speakers on walls have nothing to do with tiles.</summary>
        public bool HasCeilingSpeakers => _groups.Any(g => g.Instances.Any(i => i.IsSuggested) && g.Mapping?.ProfileSource != ProfileSourceType.WallMounted);

        private bool _inTiles;
        public bool InTiles { get => _inTiles; set { _inTiles = value; Raise(nameof(InTiles)); Raise(nameof(Summary)); } }

        public IReadOnlyList<ShownTiles> ShownTiles => _shownTiles;

        public string TilesHint
        {
            get
            {
                string where = _readsTiles
                    ? "Each speaker moves to the middle of the nearest free tile. The tiles come from the ceilings of the model. Where they have none (IFC), show one tile."
                    : "Each speaker moves to the middle of the nearest free tile. This Revit does not tell the tiles of a ceiling, so show one tile in each room.";
                List<ShownTiles> here = _shownTiles.Where(t => _rooms.Any(t.IsIn)).ToList();
                return here.Count == 0 ? where
                    : where + $" Shown in {PageSummaries.Count(here.Count, "room")}: {string.Join(", ", here.Select(t => t.Tiles.SizeText).Distinct())}.";
            }
        }

        /// <summary>Takes the tiles the user showed in a room, in place of the ones shown there before.</summary>
        public void Show(TileGrid tiles, RoomPolygon room, Vec2 at)
        {
            _shownTiles.RemoveAll(t => t.IsIn(room));
            _shownTiles.Add(new ShownTiles { At = at, FloorM = room.FloorElevationM, Tiles = tiles });
            InTiles = true;
            Raise(nameof(TilesHint));
        }

        // ---- The speakers that are there ----

        /// <summary>Speakers of the model in the rooms of the layout, which was made without them.</summary>
        public int OldCount => _there.Count;
        public bool HasOld => OldCount > 0;

        private bool _replacesOld;
        public bool ReplacesOld { get => _replacesOld && HasOld; set { _replacesOld = value; Raise(nameof(ReplacesOld)); Raise(nameof(Summary)); } }

        public string OldHint => OldCount == 1
            ? "1 speaker stands in these rooms now. The layout was made without it. If not ticked, it stays in the model."
            : $"{OldCount} speakers stand in these rooms now. The layout was made without them. If not ticked, they stay in the model.";

        /// <summary>Element ids of the speakers to delete.</summary>
        public List<int> ToDelete => ReplacesOld ? _there.ToList() : new List<int>();

        // ---- Ready to go ----

        /// <summary>Why the speakers cannot be placed now, or null.</summary>
        public string BlockedReason =>
            !HasSuggested ? "There are no suggested speakers in this area."
            : _types == null || _types.Count == 0 ? NoTypes
            : Types.Any(t => t.Choice == null) ? "Choose the family type the speakers are placed as."
            : Types.Select(t => t.Choice.Type.Problem).FirstOrDefault(p => p != null);

        private string NoTypes => $"No speaker family of the category {_category} is loaded in this model. Load one in Revit first.";

        /// <summary>The suggestion's type key → element id of the chosen type.</summary>
        public Dictionary<string, int> TypeIds() => Types.ToDictionary(t => t.SuggestedKey, t => t.Choice.Type.TypeId);

        // ---- Following the area and the model ----

        /// <summary>
        /// Another area is shown: what was read for the last one says nothing about it. The tiles shown in its rooms stay, for the next
        /// layout of the same floor, unless it is <paramref name="anotherProject"/>.
        /// </summary>
        public void ForgetModel(bool anotherProject)
        {
            _types = null;
            _there = new List<int>();
            _replacesOld = false;
            if (anotherProject) _shownTiles.Clear();
        }

        /// <summary>Shows what the area holds now. The choices stay.</summary>
        public void Update(IEnumerable<SpeakerTypeGroup> groups, IEnumerable<RoomPolygon> rooms, IEnumerable<SpeakerLibraryEntry> library, string category)
        {
            _groups = groups.ToList();
            _rooms = rooms.ToList();
            _library = library?.ToList() ?? new List<SpeakerLibraryEntry>();
            _category = category;
            Refresh();
        }

        /// <param name="types">The model's speaker types.</param>
        /// <param name="there">Element ids of its speakers in the rooms of the layout.</param>
        public void SetModel(List<PlaceableType> types, List<int> there)
        {
            _types = types;
            _there = there;
            Refresh();
        }

        private void Refresh()
        {
            _showing = true;
            try
            {
                List<SpeakerTypeGroup> suggested = _groups.Where(g => g.Instances.Any(i => i.IsSuggested)).ToList();
                if (!suggested.Select(g => g.TypeKey).SequenceEqual(Types.Select(t => t.SuggestedKey)))
                {
                    Types.Clear();
                    foreach (SpeakerTypeGroup g in suggested) Types.Add(new PlaceTypeRow(g.TypeKey, Chosen));
                }
                var types = _types ?? new List<PlaceableType>();
                // The same name in two families is told apart by the family
                var twice = new HashSet<string>(types.GroupBy(t => t.TypeName).Where(g => g.Count() > 1).Select(g => g.Key));
                for (int i = 0; i < suggested.Count; i++)
                {
                    var choices = types.Select(t => new PlaceTypeChoice
                        { Type = t, Name = string.IsNullOrWhiteSpace(t.TypeName) ? t.FamilyName : twice.Contains(t.TypeName) ? $"{t.TypeName} ({t.FamilyName})" : t.TypeName }).ToList();
                    PlaceableType type = _chosenKeys.TryGetValue(suggested[i].TypeKey, out string key) ? types.FirstOrDefault(t => t.TypeKey == key) : null;
                    type = type ?? SpeakerPlacement.TypeFor(suggested[i], types, _library);
                    Types[i].Show(choices, choices.FirstOrDefault(c => c.Type == type));
                    int count = suggested[i].Instances.Count(s => s.IsSuggested);
                    Types[i].Label = suggested.Count == 1 ? "Place as" : $"Place {count} {(suggested[i].TypeName.Length > 0 ? suggested[i].TypeName : suggested[i].FamilyName)} as";
                    Describe(Types[i]);
                }
            }
            finally { _showing = false; }
            foreach (string p in new[]
            {
                nameof(SuggestedCount), nameof(HasSuggested), nameof(Line), nameof(HasCeilingSpeakers), nameof(TilesHint), nameof(OldCount), nameof(HasOld),
                nameof(OldHint), nameof(ReplacesOld), nameof(Summary), nameof(BlockedReason)
            }) Raise(p);
        }

        private void Chosen(PlaceTypeRow row)
        {
            if (_showing) return;
            if (row.Choice != null) _chosenKeys[row.SuggestedKey] = row.Choice.Type.TypeKey;
            Describe(row);
            Raise(nameof(Summary));
            Raise(nameof(BlockedReason));
        }

        private void Describe(PlaceTypeRow row)
        {
            PlaceableType type = row.Choice?.Type;
            string note = type == null ? "" : type.Problem ?? SpeakerPlacement.DataNote(_groups.First(g => g.TypeKey == row.SuggestedKey), type, _groups, _library);
            row.NeedsCare = note.Length > 0;
            row.Detail = note.Length > 0 ? note : type != null ? type.FamilyName
                : _types == null || _types.Count == 0 ? NoTypes : "The speaker family type of the model that these speakers become";
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
