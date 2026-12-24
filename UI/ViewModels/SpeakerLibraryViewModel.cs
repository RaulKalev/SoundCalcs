using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Data;
using SoundCalcs.Domain;
using SoundCalcs.IO;
using SoundCalcs.Report;

namespace SoundCalcs.UI.ViewModels
{
    /// <summary>
    /// The speaker library window: a search over the speakers, the data sheet of the chosen one, and entering or changing one's
    /// own. The products that come with SoundCalcs are never changed; a copy of one takes its place in the list.
    /// </summary>
    public class SpeakerLibraryViewModel : INotifyPropertyChanged
    {
        private const string AllMakers = "All manufacturers";
        private readonly MainViewModel _main;
        private readonly SpeakerGroupViewModel _target;
        private List<SpeakerLibraryItem> _all = new List<SpeakerLibraryItem>();
        private string _search = "", _manufacturer = AllMakers;
        private SpeakerLibraryItem _selected;
        private SpeakerDraft _draft;
        private Func<string> _undo;
        private bool _onWall;

        /// <param name="target">The speaker type that gets the chosen speaker; null to only look.</param>
        public SpeakerLibraryViewModel(MainViewModel main, SpeakerGroupViewModel target)
        {
            _main = main;
            _target = target;
            _onWall = target?.ProfileSource == ProfileSourceType.WallMounted;
            main.ReadLibrary();
            // The speaker the type has now, else the one its family names
            string used = target?.GetMapping().Product;
            Show(!string.IsNullOrEmpty(used) ? used : SpeakerLibrary.FindForFamily(main.SpeakerLibraryEntries, target?.GetGroup().FamilyData)?.Name);
        }

        public bool HasTarget => _target != null;
        public string Subtitle => HasTarget ? "For the type " + _target.DisplayName : "Speakers with their acoustic data, for every project";
        public string OwnText
        {
            get
            {
                int n = _main.OwnSpeakers.Count;
                return n == 0 ? "None yet. Add a speaker from its data sheet, or save a speaker type from the Speakers page"
                    : $"{n} {(n == 1 ? "speaker" : "speakers")}, kept on this computer for every project";
            }
        }
        public bool HasOwn => _main.OwnSpeakers.Count > 0;

        // ------------------------------------------------------------------ list

        /// <summary>The speakers the search leaves, in the order the user sorted them.</summary>
        public ListCollectionView Speakers { get; private set; }
        public List<string> Manufacturers { get; private set; }

        public string Search
        {
            get => _search;
            set { _search = value ?? ""; Filter(); }
        }

        public string SelectedManufacturer
        {
            get => _manufacturer;
            set
            {
                _manufacturer = value ?? AllMakers;
                OnPropertyChanged(nameof(SelectedManufacturer));
                Filter();
            }
        }

        public string StatusText => Speakers.Count == _all.Count ? $"{_all.Count} speakers" : $"{Speakers.Count} of {_all.Count} speakers";
        public bool IsEmpty => Speakers.Count == 0;

        private bool IsShown(object o) => ((SpeakerLibraryItem)o).Matches(_search, _manufacturer == AllMakers ? "" : _manufacturer);

        private void Filter()
        {
            Speakers.Refresh();
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(IsEmpty));
        }

        /// <summary>Lists the library again with <paramref name="choose"/> chosen, whatever was searched for.</summary>
        private void Show(string choose)
        {
            _all = _main.SpeakerLibraryEntries.Select(e => new SpeakerLibraryItem(e)).OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            Manufacturers = new[] { AllMakers }.Concat(_all.Select(i => i.Manufacturer).Where(m => m.Length > 0)
                .GroupBy(m => m, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).OrderBy(m => m, StringComparer.CurrentCultureIgnoreCase)).ToList();
            string maker = Manufacturers.FirstOrDefault(m => string.Equals(m, _manufacturer, StringComparison.OrdinalIgnoreCase)) ?? AllMakers;
            SpeakerLibraryItem chosen = _all.FirstOrDefault(i => string.Equals(i.Name, choose, StringComparison.OrdinalIgnoreCase));
            if (chosen != null && !chosen.Matches(_search, maker == AllMakers ? "" : maker))
            {
                _search = "";
                maker = AllMakers;
                OnPropertyChanged(nameof(Search));
            }
            _manufacturer = maker;
            Speakers = new ListCollectionView(_all) { Filter = IsShown };
            foreach (string p in new[] { nameof(Manufacturers), nameof(SelectedManufacturer), nameof(Speakers), nameof(StatusText), nameof(IsEmpty), nameof(OwnText), nameof(HasOwn) })
                OnPropertyChanged(p);
            Selected = chosen;
        }

        // ------------------------------------------------------------------ the chosen speaker

        public SpeakerLibraryItem Selected
        {
            get => _selected;
            set
            {
                if (_selected == value) return;
                _selected = value;
                Polar = value?.Polar();
                foreach (string p in new[] { nameof(Selected), nameof(HasSelection), nameof(Polar), nameof(CanUse), nameof(ChoosesMounting) }) OnPropertyChanged(p);
            }
        }

        public bool HasSelection => Selected != null;
        public SpeakerPolar Polar { get; private set; }

        // ------------------------------------------------------------------ entering and changing

        /// <summary>The speaker being entered or changed; null while looking.</summary>
        public SpeakerDraft Draft
        {
            get => _draft;
            private set
            {
                _draft = value;
                foreach (string p in new[] { nameof(Draft), nameof(IsEditing), nameof(IsLooking), nameof(CanUse), nameof(ChoosesMounting) }) OnPropertyChanged(p);
            }
        }

        public bool IsEditing => Draft != null;
        public bool IsLooking => !IsEditing;
        public string DraftTitle { get; private set; } = "";

        public void New() => Edit(null, "New speaker");

        /// <summary>Changes one's own speaker, or a copy of a built-in one.</summary>
        public void EditSelected()
        {
            if (Selected != null) Edit(Selected.Entry, Selected.IsOwn ? "Edit " + Selected.Name : "Your version of " + Selected.Name);
        }

        private void Edit(SpeakerLibraryEntry from, string title)
        {
            DraftTitle = title;
            OnPropertyChanged(nameof(DraftTitle));
            Draft = new SpeakerDraft(from);
        }

        public void CancelEdit() => Draft = null;

        /// <summary>Stores the speaker being entered; stays in the form when something is wrong.</summary>
        public bool SaveDraft()
        {
            if (Draft == null || !Draft.TryBuild(out SpeakerLibraryEntry entry)) return false;
            string old = Draft.OldName;
            bool renamed = !string.Equals(old, entry.Name, StringComparison.OrdinalIgnoreCase);
            if (renamed && _main.OwnSpeakers.Any(e => string.Equals(e.Name, entry.Name, StringComparison.OrdinalIgnoreCase)))
            {
                Say("Not saved", $"You already have a speaker named {entry.Name}. Give this one another name.");
                return false;
            }
            if (!Change(own => SpeakerLibrary.With(old.Length > 0 ? SpeakerLibrary.Without(own, old) : own, entry), entry.Name,
                $"{entry.Name} saved", old.Length > 0 ? "Speaker types that already use it keep the data they have; choose it again to give them the new." : ""))
                return false;
            Draft = null;
            return true;
        }

        public void DeleteSelected()
        {
            if (Selected == null || !Selected.IsOwn) return;
            string name = Selected.Name;
            bool builtIn = SpeakerCatalogue.All.Any(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
            Change(own => SpeakerLibrary.Without(own, name), builtIn ? name : null, $"{name} deleted",
                builtIn ? "The list shows the one that comes with SoundCalcs again." : "Speaker types that use it keep their data.");
        }

        public void Import(string path)
        {
            if (!SpeakerLibraryStore.TryImport(path, out List<SpeakerLibraryEntry> theirs, out string error))
            {
                Say("Nothing was imported", $"{System.IO.Path.GetFileName(path)}: {error}");
                return;
            }
            int added = 0;
            List<SpeakerLibraryEntry> news = theirs.Where(t => !_main.OwnSpeakers.Any(o => string.Equals(o.Name, t.Name, StringComparison.OrdinalIgnoreCase))).ToList();
            int known = theirs.Count - news.Count;
            string knownText = known == 0 ? "" : known == 1 ? "1 was left out: you have a speaker of that name." : $"{known} were left out: you have speakers of those names.";
            if (news.Count == 0) { Say("Nothing was imported", knownText); return; }
            Change(own => SpeakerLibrary.Import(own, news, out added), news[0].Name, news.Count == 1 ? $"{news[0].Name} imported" : $"{news.Count} speakers imported", knownText);
        }

        public void Export(string path)
        {
            bool saved = SpeakerLibraryStore.Export(path, _main.OwnSpeakers.ToList(), out string error);
            Say(saved ? "Your speakers were exported" : "Nothing was exported", saved ? path : error);
        }

        private bool Change(Func<List<SpeakerLibraryEntry>, List<SpeakerLibraryEntry>> change, string choose, string done, string more)
        {
            if (!_main.ChangeLibrary(change, out Func<string> undo, out string error))
            {
                Say("The speaker library could not be saved", error);
                return false;
            }
            string before = Selected?.Name;
            Show(choose);
            Say(done, more, () => { string said = undo(); Show(before); return said; });
            return true;
        }

        // ------------------------------------------------------------------ messages

        public string NewsTitle { get; private set; } = "";
        public string NewsText { get; private set; } = "";
        public bool CanUndo => _undo != null;

        public void Undo()
        {
            Func<string> undo = _undo;
            if (undo != null) Say(undo(), "");
        }

        public void CloseNews() => Say("", "");

        private void Say(string title, string text, Func<string> undo = null)
        {
            NewsTitle = title;
            NewsText = text;
            _undo = undo;
            foreach (string p in new[] { nameof(NewsTitle), nameof(NewsText), nameof(CanUndo) }) OnPropertyChanged(p);
        }

        // ------------------------------------------------------------------ using it

        public bool CanUse => HasTarget && Selected != null && IsLooking;

        /// <summary>Whether the choice of ceiling or wall matters for the chosen speaker.</summary>
        public bool ChoosesMounting => CanUse && Selected.HangsEitherWay && !(Selected.Entry.Data.ProfileSource == ProfileSourceType.SimpleOmni);

        public bool OnWall
        {
            get => _onWall;
            set { _onWall = value; OnPropertyChanged(nameof(OnWall)); OnPropertyChanged(nameof(OnCeiling)); }
        }
        public bool OnCeiling { get => !OnWall; set => OnWall = !value; }

        /// <summary>Gives the chosen speaker's data to the type the window was opened for.</summary>
        public void Use()
        {
            if (CanUse) _main.UseLibrarySpeaker(_target, Selected.Entry, !ChoosesMounting ? SpeakerMounting.Unknown : OnWall ? SpeakerMounting.Wall : SpeakerMounting.Ceiling);
        }

        /// <summary>A web search for the data sheet of what is in the search field, else of the chosen speaker or the family's product.</summary>
        public string SearchPage()
        {
            string what = _search.Trim();
            if (what.Length == 0) what = Selected?.Name ?? _target?.GetGroup().FamilyData?.ProductName ?? "";
            return "https://www.google.com/search?q=" + Uri.EscapeDataString((what + " loudspeaker data sheet octave SPL opening angle").Trim());
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
