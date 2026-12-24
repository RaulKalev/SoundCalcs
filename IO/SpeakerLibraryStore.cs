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

        public static List<SpeakerLibraryEntry> Load()
        {
            if (!File.Exists(FilePath)) return new List<SpeakerLibraryEntry>();
            try
            {
                var list = JsonConvert.DeserializeObject<List<SpeakerLibraryEntry>>(File.ReadAllText(FilePath), SettingsStore.JsonSettings);
                return (list ?? new List<SpeakerLibraryEntry>())
                    .Where(e => e != null && !string.IsNullOrWhiteSpace(e.Name) && e.Data != null).ToList();
            }
            catch (Exception ex)
            {
                // Keep the unreadable file: the next save would otherwise replace it
                FileLogger.Log($"Speaker library could not be read ({ex.Message}); kept as .bad.json");
                try { File.Copy(FilePath, Path.ChangeExtension(FilePath, ".bad.json"), true); } catch { }
                return new List<SpeakerLibraryEntry>();
            }
        }

        /// <summary>Writes the library; false (with the reason) when it could not be written.</summary>
        public static bool Save(List<SpeakerLibraryEntry> library, out string error)
        {
            error = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                string temp = FilePath + ".tmp";
                File.WriteAllText(temp, JsonConvert.SerializeObject(library, SettingsStore.JsonSettings));
                if (File.Exists(FilePath)) File.Replace(temp, FilePath, null);
                else File.Move(temp, FilePath);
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
