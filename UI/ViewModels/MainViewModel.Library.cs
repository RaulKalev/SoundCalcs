using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.IO;

namespace SoundCalcs.UI.ViewModels
{
    // The speaker library: the speakers the user or the team added (on this computer or in a folder the team shares) and the
    // products that come with SoundCalcs. Free of Revit. The window that shows it is SpeakerLibraryWindow.
    public partial class MainViewModel
    {
        private List<SpeakerLibraryEntry> _ownSpeakers = new List<SpeakerLibraryEntry>();

        /// <summary>All library speakers: the user's own first, then the built-in ones they have no version of.</summary>
        public ObservableCollection<SpeakerLibraryEntry> SpeakerLibraryEntries { get; } = new ObservableCollection<SpeakerLibraryEntry>();

        /// <summary>The user's own speakers, as stored.</summary>
        public IReadOnlyList<SpeakerLibraryEntry> OwnSpeakers => _ownSpeakers;

        /// <summary>"85 speakers with their data sheet, 2 of your own".</summary>
        public string LibrarySummary
        {
            get
            {
                int builtIn = SpeakerLibraryEntries.Count(e => e.IsBuiltIn), own = _ownSpeakers.Count;
                return $"{builtIn} speakers with their data sheet" + (own == 0 ? "" : $", {own} of your own");
            }
        }

        /// <summary>The folder the team shares; "" for this computer only, null until the user has chosen.</summary>
        public string LibraryFolder => _userSettings.SpeakerLibraryFolder;

        /// <summary>Why the library, or some of its speakers, could not be read the last time; "" when all is well.</summary>
        public string LibraryProblem { get; private set; } = "";

        /// <summary>Keeps the library in <paramref name="folder"/> from now on; "" for this computer. Nothing is moved or deleted.</summary>
        public void SetLibraryFolder(string folder)
        {
            _userSettings.SpeakerLibraryFolder = SpeakerLibraryStore.Folder = folder;
            SettingsStore.Save(_userSettings);
            _ownSpeakers = new List<SpeakerLibraryEntry>();       // the other place's
            ReadLibrary();
        }

        /// <summary>
        /// Reads the stored speakers again: a colleague or another Revit may have changed them. When the shared folder can't be
        /// reached, those read before stay in the list and <see cref="LibraryProblem"/> says why.
        /// </summary>
        public void ReadLibrary()
        {
            bool read = SpeakerLibraryStore.TryRead(out List<SpeakerLibraryEntry> own, out string problem);
            LibraryProblem = problem ?? "";
            ShowLibrary(read ? own : _ownSpeakers);
        }

        private void ShowLibrary(List<SpeakerLibraryEntry> own)
        {
            _ownSpeakers = own;
            SpeakerLibraryEntries.Clear();
            foreach (SpeakerLibraryEntry e in SpeakerLibrary.WithCatalogue(own)) SpeakerLibraryEntries.Add(e);
            OnPropertyChanged(nameof(LibrarySummary));
            RefreshLayoutOptions();
            RefreshPlaceOptions();
        }

        /// <summary>
        /// Changes the own speakers as they are stored now. False (with the reason) when they can't be read or written.
        /// <paramref name="undo"/> puts back those that were changed; what others changed meanwhile stays.
        /// </summary>
        public bool ChangeLibrary(Func<List<SpeakerLibraryEntry>, List<SpeakerLibraryEntry>> change, out Func<string> undo, out string error)
        {
            undo = null;
            if (!SpeakerLibraryStore.TryRead(out List<SpeakerLibraryEntry> before, out error)) return false;
            List<SpeakerLibraryEntry> after = change(before.ToList());
            if (!SpeakerLibraryStore.Save(before, after, out error)) return false;
            ReadLibrary();
            undo = () =>
            {
                if (!SpeakerLibraryStore.Save(after, before, out string problem)) return $"The speaker library could not be saved: {problem}";
                ReadLibrary();
                return "Speaker library restored.";
            };
            return true;
        }

        /// <summary>Gives a speaker type a library speaker's data.</summary>
        /// <param name="mounting">Ceiling or wall, for a speaker that hangs either way; otherwise Unknown.</param>
        public void UseLibrarySpeaker(SpeakerGroupViewModel type, SpeakerLibraryEntry entry, SpeakerMounting mounting = SpeakerMounting.Unknown)
        {
            if (type == null || entry == null) return;
            SpeakerProfileMapping before = type.GetMapping();
            SpeakerProfileMapping after = SpeakerLibrary.Apply(entry, before, mounting);
            type.ApplyMapping(after);
            string message = $"{type.TypeName} now uses {entry.Name}.";
            if (before.TapPowerW == null && after.TapPowerW != null)
                message += $" Its power is set to {after.TapPowerW.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} W, the speaker's full power.";
            OfferUndo(message, "Undo", () =>
            {
                type.ApplyMapping(before);
                StatusMessage = "Speaker data restored.";
            });
        }

        /// <summary>Stores the selected type's data as one of the user's own speakers.</summary>
        public void SaveToLibrary()
        {
            if (SelectedSpeakerGroup == null) return;
            SelectedSpeakerGroup.GetMapping();
            SpeakerLibraryEntry entry = SpeakerLibrary.FromType(SelectedSpeakerGroup.GetGroup(), SpeakerLibraryEntries);
            bool replaces = false;
            bool saved = ChangeLibrary(own =>
            {
                replaces = own.Any(e => string.Equals(e.Name, entry.Name, StringComparison.OrdinalIgnoreCase));
                return SpeakerLibrary.With(own, entry);
            }, out Func<string> undo, out string error);
            if (!saved)
            {
                SayProblem($"The speaker library could not be saved: {error}");
                return;
            }
            string message = replaces ? $"{entry.Name} updated in your library." : $"{entry.Name} saved to your library.";
            if (entry.Model.Length > 0) message += " New speaker types of this model get its data by themselves.";
            OfferUndo(message, "Undo", () => StatusMessage = undo());
        }
    }
}
