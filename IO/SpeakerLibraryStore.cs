using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using SoundCalcs.Domain;

namespace SoundCalcs.IO
{
    /// <summary>
    /// The user's speaker library, one JSON file for all projects:
    /// %AppData%\RK Tools\SoundCalcs\speaker-library.json. It can be copied to a colleague's computer.
    /// </summary>
    public static class SpeakerLibraryStore
    {
        /// <summary>The library file; tests point it elsewhere.</summary>
        public static string FilePath { get; set; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "RK Tools", "SoundCalcs", "speaker-library.json");

        public static List<SpeakerLibraryEntry> Load() => TryRead(out List<SpeakerLibraryEntry> library, out _) ? library : new List<SpeakerLibraryEntry>();

        /// <summary>
        /// Reads the library. False (with the reason) when the file is there but can't be opened now: then it must not be
        /// replaced. A damaged file is kept as .bad.json and counts as empty.
        /// </summary>
        public static bool TryRead(out List<SpeakerLibraryEntry> library, out string error)
        {
            library = new List<SpeakerLibraryEntry>();
            error = null;
            if (!File.Exists(FilePath)) return true;
            string json;
            try { json = File.ReadAllText(FilePath); }
            catch (Exception ex)
            {
                error = ex.Message;
                FileLogger.Log($"Speaker library could not be opened: {ex.Message}");
                return false;
            }
            if (!TryParse(json, out library, out string problem))
            {
                // Keep the unreadable file: the next save would otherwise replace it
                FileLogger.Log($"Speaker library could not be read ({problem}); kept as .bad.json");
                try { File.Copy(FilePath, Path.ChangeExtension(FilePath, ".bad.json"), true); } catch { }
            }
            return true;
        }

        /// <summary>The speakers of a library file from a colleague; false (with the reason) when it is none.</summary>
        public static bool TryImport(string path, out List<SpeakerLibraryEntry> library, out string error)
        {
            library = new List<SpeakerLibraryEntry>();
            try
            {
                if (!TryParse(File.ReadAllText(path), out library, out _)) error = "it is not a SoundCalcs speaker library.";
                else error = library.Count == 0 ? "it holds no speakers." : null;
            }
            catch (Exception ex) { error = ex.Message; }
            return error == null;
        }

        private static bool TryParse(string json, out List<SpeakerLibraryEntry> library, out string error)
        {
            library = new List<SpeakerLibraryEntry>();
            error = null;
            try
            {
                var list = JsonConvert.DeserializeObject<List<SpeakerLibraryEntry>>(json, SettingsStore.JsonSettings);
                library = (list ?? new List<SpeakerLibraryEntry>())
                    .Where(e => e != null && !string.IsNullOrWhiteSpace(e.Name) && e.Data != null).ToList();
                foreach (SpeakerLibraryEntry e in library) e.TakeBothPlanes();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>Writes the library; false (with the reason) when it could not be written.</summary>
        public static bool Save(List<SpeakerLibraryEntry> library, out string error) => Export(FilePath, library, out error);

        /// <summary>Writes speakers to another file, for a colleague.</summary>
        public static bool Export(string path, List<SpeakerLibraryEntry> library, out string error)
        {
            error = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string temp = path + ".tmp";
                File.WriteAllText(temp, JsonConvert.SerializeObject(library, SettingsStore.JsonSettings));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                FileLogger.Log($"Speaker library could not be saved: {ex.Message}");
                return false;
            }
        }
    }
}
