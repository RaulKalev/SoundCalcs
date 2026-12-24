using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.IO;

namespace SoundCalcs.UI.ViewModels
{
    // The speaker library: the user's own speakers (one file for all projects) and the products that come with SoundCalcs.
    // Free of Revit. The window that shows it is SpeakerLibraryWindow.
    public partial class MainViewModel
    {
        private List<SpeakerLibraryEntry> _ownSpeakers = new List<SpeakerLibraryEntry>();

        /// <summary>All library speakers: the user's own first, then the built-in ones they have no version of.</summary>
        public ObservableCollection<SpeakerLibraryEntry> SpeakerLibraryEntries { get; } = new ObservableCollection<SpeakerLibraryEntry>();

        /// <summary>The user's own speakers, as stored.</summary>
        public IReadOnlyList<SpeakerLibraryEntry> OwnSpeakers => _ownSpeakers;

        /// <summary>"19 speakers with their data sheet, 2 of your own".</summary>
        public string LibrarySummary
        {
            get
            {
                int builtIn = SpeakerLibraryEntries.Count(e => e.IsBuiltIn), own = _ownSpeakers.Count;
                return $"{builtIn} speakers with their data sheet" + (own == 0 ? "" : $", {own} of your own");
            }
        }

        /// <summary>Reads the stored speakers again: another Revit may have changed them.</summary>
        public void ReadLibrary()
        {
            if (SpeakerLibraryStore.TryRead(out List<SpeakerLibraryEntry> own, out _)) ShowLibrary(own);
        }

        private void ShowLibrary(List<SpeakerLibraryEntry> own)
        {
            _ownSpeakers = own;
            SpeakerLibraryEntries.Clear();
            foreach (SpeakerLibraryEntry e in SpeakerLibrary.WithCatalogue(own)) SpeakerLibraryEntries.Add(e);
            OnPropertyChanged(nameof(LibrarySummary));
            RefreshLayoutOptions();
        }

        /// <summary>
        /// Changes the user's own speakers in the file as it is now. False (with the reason) when it can't be read or written.
        /// <paramref name="undo"/> puts the speakers back as they were.
        /// </summary>
        public bool ChangeLibrary(Func<List<SpeakerLibraryEntry>, List<SpeakerLibraryEntry>> change, out Func<string> undo, out string error)
        {
            undo = null;
            if (!SpeakerLibraryStore.TryRead(out List<SpeakerLibraryEntry> before, out error)) return false;
            List<SpeakerLibraryEntry> after = change(before.ToList());
            if (!SpeakerLibraryStore.Save(after, out error)) return false;
            ShowLibrary(after);
            undo = () =>
            {
                if (!SpeakerLibraryStore.Save(before, out string problem)) return $"The speaker library could not be saved: {problem}";
                ShowLibrary(before);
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
                StatusMessage = $"The speaker library could not be saved: {error}";
                return;
            }
            string message = replaces ? $"{entry.Name} updated in your library." : $"{entry.Name} saved to your library.";
            if (entry.Model.Length > 0) message += " New speaker types of this model get its data by themselves.";
            OfferUndo(message, "Undo", () => StatusMessage = undo());
        }
    }
}
