using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SoundCalcs.Domain;
using SoundCalcs.UI.Language;
using SoundCalcs.IO;
using SoundCalcs.Report;

namespace SoundCalcs.UI.ViewModels
{
    /// <summary>
    /// The speaker library window: a search over the speakers, the data sheet of the chosen one, entering or changing one's own,
    /// and the folder a team shares them in. The products that come with SoundCalcs are never changed; a copy of one takes its
    /// place in the list.
    /// </summary>
    public class SpeakerLibraryViewModel : INotifyPropertyChanged
    {
        private const string AllMakers = "All manufacturers", AllKinds = "All kinds", AnyClass = "Any IP class", OrHigher = " or higher";
        private readonly MainViewModel _main;
        private readonly SpeakerGroupViewModel _target;
        private readonly LayoutOptionsViewModel _layout;
        private List<SpeakerLibraryItem> _all = new List<SpeakerLibraryItem>();
        private string _search = "", _manufacturer = AllMakers, _kind = AllKinds, _protection = AnyClass;
        private SpeakerLibraryItem _selected;
        private SpeakerDraft _draft;
        private Action _action;
        private bool _onWall, _onlyEn54;

        /// <param name="target">The speaker type that gets the chosen speaker, or null.</param>
        /// <param name="layout">The suggested layout that gets it, or null. Without either the window is only to look.</param>
        public SpeakerLibraryViewModel(MainViewModel main, SpeakerGroupViewModel target, LayoutOptionsViewModel layout = null)
        {
            _main = main;
            _target = target;
            _layout = layout;
            _onWall = target?.ProfileSource == ProfileSourceType.WallMounted;
            main.ReadLibrary();
            // The speaker the type (or the layout) has now, else the one its family names
            string used = layout != null ? layout.Speaker?.Speaker.Mapping.Product : target?.GetMapping().Product;
            Show(!string.IsNullOrEmpty(used) ? used : SpeakerLibrary.FindForFamily(main.SpeakerLibraryEntries, target?.GetGroup().FamilyData)?.Name);
        }

        public bool HasTarget => _target != null || _layout != null;
        public string Subtitle => _layout != null ? "For the speaker layout to suggest" : HasTarget ? "For the type " + _target.DisplayName : "Speakers with their acoustic data, for every project";
        public string OwnText
        {
            get
            {
                int n = _main.OwnSpeakers.Count;
                return n == 0 ? "None yet. Add a speaker from its data sheet, or save a speaker type from the Speakers page"
                    : PageSummaries.Count(n, "speaker") + (IsShared ? ", the same for everyone who uses the folder" : ", kept on this computer for every project");
            }
        }
        public bool HasOwn => _main.OwnSpeakers.Count > 0;

        // ------------------------------------------------------------------ the folder a team shares

        /// <summary>The first time: the user has not said yet where the library is to be.</summary>
        public bool AsksForFolder => _main.LibraryFolder == null;
        public bool HasChosenFolder => !AsksForFolder;
        public bool IsShared => !string.IsNullOrEmpty(_main.LibraryFolder);
        public bool CanLeaveFolder => AsksForFolder || IsShared;
        /// <summary>The shared folder, or "".</summary>
        public string Folder => _main.LibraryFolder ?? "";
        public string FolderTitle => AsksForFolder ? "Does your team share a library folder?" : "Library folder";
        public string FolderText => IsShared ? Folder
            : AsksForFolder ? "Choose it (in Dropbox or on a server) and everyone has the same speakers and pictures. You can change this later"
            : "On this computer only. In a folder your team shares, everyone has the same speakers and pictures";
        public string FolderButton => IsShared ? "Change…" : "Choose folder…";
        /// <summary>Why the folder, or a file in it, can't be read; "" when all is well.</summary>
        public string FolderProblem => _main.LibraryProblem;

        /// <summary>Uses the library in <paramref name="folder"/>; "" for this computer's. The speakers of the other place stay there.</summary>
        public void SetFolder(string folder)
        {
            bool asked = AsksForFolder;
            string chosen = Selected?.Name;
            _main.SetLibraryFolder(folder);
            Show(chosen);
            LoadPicture();
            if (!IsShared)
            {
                if (asked) CloseNews();
                else Say("The library is on this computer", "The speakers in the folder stay there. Choose the folder again to use them.");
                return;
            }
            SpeakerLibraryStore.TryReadComputer(out List<SpeakerLibraryEntry> mine, out _);
            List<SpeakerLibraryEntry> missing = mine.Where(m => !_main.OwnSpeakers.Any(o => SameName(o, m))).ToList();
            if (missing.Count == 0) Say("The library is in the folder", "Your colleagues choose the same folder once on their computers.");
            else Say(missing.Count == 1 ? $"{missing[0].Name} is only on this computer" : $"{missing.Count} of your speakers are only on this computer",
                "Add " + (missing.Count == 1 ? "it" : "them") + " to the folder so that your colleagues have " + (missing.Count == 1 ? "it" : "them") + " too.", "Add to the folder",
                () => Change(own => SpeakerLibrary.Import(own, missing, out int _), missing[0].Name,
                    missing.Count == 1 ? $"{missing[0].Name} added to the folder" : $"{missing.Count} speakers added to the folder", ""));
        }

        private static bool SameName(SpeakerLibraryEntry a, SpeakerLibraryEntry b) => string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);

        // ------------------------------------------------------------------ list

        /// <summary>The speakers the search leaves, in the order the user sorted them.</summary>
        public ListCollectionView Speakers { get; private set; }
        public List<string> Manufacturers { get; private set; }
        /// <summary>The kinds the library has speakers of.</summary>
        public List<string> Kinds { get; private set; }
        /// <summary>"Any IP class", "IP21 or higher" ….</summary>
        public List<string> ProtectionSteps { get; } = new[] { AnyClass }.Concat(ProtectionClass.Steps.Select(s => s + OrHigher)).ToList();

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

        public string SelectedKind
        {
            get => _kind;
            set
            {
                _kind = value ?? AllKinds;
                OnPropertyChanged(nameof(SelectedKind));
                Filter();
            }
        }

        public string SelectedProtection
        {
            get => _protection;
            set
            {
                _protection = value ?? AnyClass;
                OnPropertyChanged(nameof(SelectedProtection));
                Filter();
            }
        }

        /// <summary>Only speakers certified to EN 54-24, for voice alarm systems.</summary>
        public bool OnlyEn54
        {
            get => _onlyEn54;
            set
            {
                _onlyEn54 = value;
                OnPropertyChanged(nameof(OnlyEn54));
                Filter();
            }
        }

        public string StatusText => Speakers.Count == _all.Count ? $"{_all.Count} speakers" : $"{Speakers.Count} of {_all.Count} speakers";
        public bool IsEmpty => Speakers.Count == 0;

        public string EmptyText => _search.Trim().Length == 0 ? "No speaker has all you chose above."
            : "Search with fewer words, or find the speaker's data sheet and add it as a new speaker.";

        private bool IsShown(object o)
        {
            var i = (SpeakerLibraryItem)o;
            return (_kind == AllKinds || i.KindText == _kind)
                && i.Matches(_search, _manufacturer == AllMakers ? "" : _manufacturer, protection: _protection == AnyClass ? "" : _protection.Replace(OrHigher, ""), en54: _onlyEn54);
        }

        private void Filter()
        {
            Speakers.Refresh();
            foreach (string p in new[] { nameof(StatusText), nameof(IsEmpty), nameof(EmptyText), nameof(WebName), nameof(CanSearchWeb) }) OnPropertyChanged(p);
        }

        /// <summary>Takes back the search and everything chosen beside it.</summary>
        public void ShowAll()
        {
            ClearFilters();
            Filter();
        }

        private void ClearFilters()
        {
            _search = "";
            _manufacturer = AllMakers;
            _kind = AllKinds;
            _protection = AnyClass;
            _onlyEn54 = false;
            foreach (string p in new[] { nameof(Search), nameof(SelectedManufacturer), nameof(SelectedKind), nameof(SelectedProtection), nameof(OnlyEn54) }) OnPropertyChanged(p);
        }

        /// <summary>Lists the library again with <paramref name="choose"/> chosen, whatever was searched for.</summary>
        private void Show(string choose)
        {
            _all = _main.SpeakerLibraryEntries.Select(e => new SpeakerLibraryItem(e, UiText.T)).OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            Manufacturers = new[] { AllMakers }.Concat(_all.Select(i => i.Manufacturer).Where(m => m.Length > 0)
                .GroupBy(m => m, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).OrderBy(m => m, StringComparer.CurrentCultureIgnoreCase)).ToList();
            Kinds = new[] { AllKinds }.Concat(_all.Where(i => i.Kind != SpeakerKind.Unknown).OrderBy(i => i.Kind).Select(i => i.KindText).Distinct()).ToList();
            _manufacturer = Manufacturers.FirstOrDefault(m => string.Equals(m, _manufacturer, StringComparison.OrdinalIgnoreCase)) ?? AllMakers;
            if (!Kinds.Contains(_kind)) _kind = AllKinds;
            SpeakerLibraryItem chosen = _all.FirstOrDefault(i => string.Equals(i.Name, choose, StringComparison.OrdinalIgnoreCase));
            foreach (string p in new[] { nameof(Manufacturers), nameof(Kinds) }) OnPropertyChanged(p);
            if (chosen != null && !IsShown(chosen)) ClearFilters();
            Speakers = new ListCollectionView(_all) { Filter = IsShown };
            foreach (string p in new[] { nameof(SelectedManufacturer), nameof(SelectedKind), nameof(Speakers), nameof(StatusText), nameof(IsEmpty), nameof(EmptyText), nameof(OwnText),
                nameof(HasOwn), nameof(AsksForFolder), nameof(HasChosenFolder), nameof(IsShared), nameof(CanLeaveFolder), nameof(FolderTitle), nameof(FolderText), nameof(FolderButton), nameof(FolderProblem) })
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
                foreach (string p in new[] { nameof(Selected), nameof(HasSelection), nameof(Polar), nameof(CanUse), nameof(ChoosesMounting), nameof(WebName), nameof(CanSearchWeb) }) OnPropertyChanged(p);
                LoadPicture();
            }
        }

        public bool HasSelection => Selected != null;
        public SpeakerPolar Polar { get; private set; }

        // ------------------------------------------------------------------ its picture

        private int _pictureAsked;

        /// <summary>The chosen speaker's picture; null when the library has none, or while it is read.</summary>
        public ImageSource Picture { get; private set; }
        public bool HasPicture => Picture != null;
        public string PictureButton => HasPicture ? "Change the picture…" : "Add a picture…";

        /// <summary>Read in the background, so that the list never waits for a picture (Dropbox may have to fetch it first).</summary>
        private void LoadPicture()
        {
            int asked = ++_pictureAsked;
            SpeakerLibraryEntry entry = Selected?.Entry;
            ShowPicture(null);
            if (entry == null) return;
            Dispatcher ui = Dispatcher.CurrentDispatcher;
            Task.Run(() =>
            {
                string file = SpeakerPictures.Find(entry);
                ImageSource picture = file == null ? null : Decode(SpeakerPictures.Read(file));
                if (picture != null) ui.BeginInvoke(new Action(() => { if (asked == _pictureAsked) ShowPicture(picture); }));
            });
        }

        private void ShowPicture(ImageSource picture)
        {
            Picture = picture;
            foreach (string p in new[] { nameof(Picture), nameof(HasPicture), nameof(PictureButton) }) OnPropertyChanged(p);
        }

        /// <summary>Small enough for the card; null when the file is no picture.</summary>
        private static ImageSource Decode(byte[] file)
        {
            if (file == null) return null;
            try
            {
                using (var stream = new MemoryStream(file))
                {
                    var picture = new BitmapImage();
                    picture.BeginInit();
                    picture.CacheOption = BitmapCacheOption.OnLoad;
                    picture.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    picture.DecodePixelWidth = 240;
                    picture.StreamSource = stream;
                    picture.EndInit();
                    picture.Freeze();
                    return picture;
                }
            }
            catch (Exception ex)
            {
                FileLogger.Log("Speaker library: the picture could not be shown: " + ex.Message);
                return null;
            }
        }

        /// <summary>Puts a picture of the chosen speaker into the library.</summary>
        public void SetPicture(string from)
        {
            if (Selected == null) return;
            string error = null;
            if (Decode(SpeakerPictures.Read(from)) == null) error = "SoundCalcs can't show this file as a picture.";
            if (error != null || !SpeakerPictures.Set(Selected.Entry, from, out error)) { Say("The picture was not added", error); return; }
            LoadPicture();
        }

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
            Say(done, more, "Undo", () => { string said = undo(); Show(before); Say(said, ""); });
            return true;
        }

        // ------------------------------------------------------------------ messages

        public string NewsTitle { get; private set; } = "";
        public string NewsText { get; private set; } = "";
        /// <summary>What the button beside the message does: "Undo"; "" without one.</summary>
        public string NewsAction { get; private set; } = "";

        public void DoNewsAction() => _action?.Invoke();

        public void CloseNews() => Say("", "");

        private void Say(string title, string text, string button = "", Action action = null)
        {
            NewsTitle = title;
            NewsText = text;
            NewsAction = button;
            _action = action;
            foreach (string p in new[] { nameof(NewsTitle), nameof(NewsText), nameof(NewsAction) }) OnPropertyChanged(p);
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

        public string UseHint => _layout != null ? "Find a layout with this speaker" : "Give this speaker's data to the type. The tap power and tilt set there stay";

        /// <summary>Gives the chosen speaker's data to the type, or the layout, the window was opened for.</summary>
        public void Use()
        {
            if (!CanUse) return;
            SpeakerMounting mounting = !ChoosesMounting ? SpeakerMounting.Unknown : OnWall ? SpeakerMounting.Wall : SpeakerMounting.Ceiling;
            if (_layout != null) _layout.Choose(Selected.Entry, mounting);
            else _main.UseLibrarySpeaker(_target, Selected.Entry, mounting);
        }

        /// <summary>What the web is searched for: the chosen speaker, what was typed when nothing matches it, or the product the family names.</summary>
        public string WebName => Selected?.Name ?? (IsEmpty ? _search.Trim() : _target?.GetGroup().FamilyData?.ProductName ?? "");
        public bool CanSearchWeb => WebName.Length > 0;

        /// <summary>A Google search for the speaker's name and nothing more: makers move their data sheets, the name finds them again.</summary>
        public string SearchPage() => "https://www.google.com/search?q=" + Uri.EscapeDataString(WebName);

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
