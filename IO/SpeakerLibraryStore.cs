using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using SoundCalcs.Domain;

namespace SoundCalcs.IO
{
    /// <summary>
    /// The speakers the user or the team added. On one computer they are one JSON file for all projects,
    /// %AppData%\RK Tools\SoundCalcs\speaker-library.json. In a folder the team shares (Dropbox, a server) every speaker is a
    /// file of its own in "speakers": two people who add or change different speakers at the same time never touch the same
    /// file, so nothing is lost and the sync program has no conflicts to keep. Pictures (<see cref="SpeakerPictures"/>) and
    /// directivity files lie beside them.
    /// </summary>
    public static class SpeakerLibraryStore
    {
        /// <summary>The file on this computer; tests point it elsewhere.</summary>
        public static string FilePath { get; set; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "RK Tools", "SoundCalcs", "speaker-library.json");

        /// <summary>The folder the team shares; "" while the library is only on this computer.</summary>
        public static string Folder { get; set; } = "";

        public static bool IsShared => !string.IsNullOrEmpty(Folder);

        /// <summary>Where the library lies: the shared folder, or the one of the file on this computer.</summary>
        public static string Place => IsShared ? Folder : Path.GetDirectoryName(FilePath);

        private const string Speakers = "speakers", Directivity = "directivity";

        public static List<SpeakerLibraryEntry> Load() => TryRead(out List<SpeakerLibraryEntry> library, out _) ? library : new List<SpeakerLibraryEntry>();

        // ------------------------------------------------------------------ reading

        /// <summary>
        /// Reads the library. False (with the reason) when it can't be reached now: then nothing must be written. True with a
        /// reason when some speakers of a shared folder could not be read; their files stay as they are.
        /// </summary>
        public static bool TryRead(out List<SpeakerLibraryEntry> library, out string error)
        {
            if (!IsShared) return TryReadComputer(out library, out error);
            bool read = TryReadFolder(out List<Stored> stored, out error);
            library = stored.Select(s => s.Entry).OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            return read;
        }

        /// <summary>The speakers of this computer's file, also while the library is in a shared folder. A damaged file is kept as .bad.json and counts as empty.</summary>
        public static bool TryReadComputer(out List<SpeakerLibraryEntry> library, out string error)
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

        private sealed class Stored
        {
            public string File;
            public SpeakerLibraryEntry Entry;
        }

        private static bool TryReadFolder(out List<Stored> speakers, out string error)
        {
            speakers = new List<Stored>();
            error = null;
            string[] files;
            try
            {
                if (!Directory.Exists(Folder)) { error = $"The folder {Folder} can't be found."; return false; }
                string dir = Path.Combine(Folder, Speakers);
                files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json") : new string[0];
            }
            catch (Exception ex) { error = ex.Message; return false; }

            var skipped = new List<string>();
            foreach (string file in files)
            {
                // A single speaker reads as a list of one
                string json = null;
                try { json = File.ReadAllText(file); }
                catch (Exception ex) { FileLogger.Log($"Speaker library: {file} could not be opened: {ex.Message}"); }
                if (json != null && TryParse("[" + json + "]", out List<SpeakerLibraryEntry> one, out _) && one.Count == 1)
                    speakers.Add(new Stored { File = file, Entry = FromFolder(one[0]) });
                else skipped.Add(Path.GetFileName(file));
            }
            // Dropbox keeps both versions when two people change one speaker at once: "… (Mari's conflicted copy).json". The
            // file with the speaker's own name counts, the other stays for them to compare
            var byName = speakers.GroupBy(s => s.Entry.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderBy(s => Path.GetFileNameWithoutExtension(s.File).Length).ToList()).ToList();
            speakers = byName.Select(g => g[0]).ToList();
            var said = new List<string>();
            if (skipped.Count > 0) said.Add((skipped.Count == 1 ? "1 file" : skipped.Count + " files") + " could not be read: " + string.Join(", ", skipped) + ".");
            foreach (List<Stored> g in byName.Where(g => g.Count > 1))
                said.Add($"{g[0].Entry.Name} is there twice. {Path.GetFileName(g[0].File)} is used, not {string.Join(", ", g.Skip(1).Select(s => Path.GetFileName(s.File)))}.");
            if (said.Count > 0) FileLogger.Log("Speaker library: " + (error = string.Join(" ", said)));
            return true;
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

        // ------------------------------------------------------------------ writing

        /// <summary>
        /// Stores what differs between <paramref name="before"/> and <paramref name="after"/> and nothing else: what a colleague
        /// (or another Revit) added or changed since <paramref name="before"/> was read stays. False with the reason.
        /// </summary>
        public static bool Save(IReadOnlyList<SpeakerLibraryEntry> before, IReadOnlyList<SpeakerLibraryEntry> after, out string error)
        {
            Dictionary<string, SpeakerLibraryEntry> old = ByName(before), now = ByName(after);
            List<SpeakerLibraryEntry> changed = after.Where(e => !old.TryGetValue(e.Name, out SpeakerLibraryEntry o) || Json(o) != Json(e)).ToList();
            var removed = new HashSet<string>(old.Keys.Where(n => !now.ContainsKey(n)), StringComparer.OrdinalIgnoreCase);
            if (IsShared) return SaveToFolder(changed, removed, out error);

            if (!TryReadComputer(out List<SpeakerLibraryEntry> stored, out error)) return false;
            var written = new HashSet<string>(changed.Select(e => e.Name).Concat(removed), StringComparer.OrdinalIgnoreCase);
            return Export(FilePath, stored.Where(e => !written.Contains(e.Name)).Concat(changed)
                .OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList(), out error);
        }

        private static bool SaveToFolder(List<SpeakerLibraryEntry> changed, HashSet<string> removed, out string error)
        {
            if (!TryReadFolder(out List<Stored> stored, out error)) return false;
            error = null;
            try
            {
                string dir = Path.Combine(Folder, Speakers);
                Directory.CreateDirectory(dir);
                foreach (SpeakerLibraryEntry e in changed)
                {
                    string file = stored.FirstOrDefault(s => string.Equals(s.Entry.Name, e.Name, StringComparison.OrdinalIgnoreCase))?.File;
                    // A new one never takes the file of another, such as one whose name differs only in a character a file name can't have
                    for (int n = 1; file == null; n++)
                    {
                        string free = Path.Combine(dir, FileName(e.Name) + (n == 1 ? "" : $" ({n})") + ".json");
                        if (!File.Exists(free)) file = free;
                    }
                    Write(file, JsonConvert.SerializeObject(ToFolder(e), SettingsStore.JsonSettings));
                }
                foreach (Stored s in stored.Where(s => removed.Contains(s.Entry.Name))) File.Delete(s.File);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                FileLogger.Log($"Speaker library could not be saved: {ex.Message}");
                return false;
            }
        }

        /// <summary>Writes speakers to one file: this computer's library, or one for a colleague.</summary>
        public static bool Export(string path, List<SpeakerLibraryEntry> library, out string error)
        {
            error = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                Write(path, JsonConvert.SerializeObject(library, SettingsStore.JsonSettings));
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                FileLogger.Log($"Speaker library could not be saved: {ex.Message}");
                return false;
            }
        }

        /// <summary>Writes a temporary file and swaps it in. A sync program may hold the old one for a moment: tried again then.</summary>
        private static void Write(string path, string text)
        {
            // Dropbox does not sync names of this form
            string temp = Path.Combine(Path.GetDirectoryName(path), "~" + Path.GetFileName(path) + ".tmp");
            File.WriteAllText(temp, text);
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    if (File.Exists(path)) File.Replace(temp, path, null);
                    else File.Move(temp, path);
                    return;
                }
                catch (IOException) when (attempt < 4) { Thread.Sleep(120); }
                catch
                {
                    try { File.Delete(temp); } catch { }
                    throw;
                }
            }
        }

        private static Dictionary<string, SpeakerLibraryEntry> ByName(IEnumerable<SpeakerLibraryEntry> entries) =>
            entries.GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        private static string Json(SpeakerLibraryEntry e) => JsonConvert.SerializeObject(e, SettingsStore.JsonSettings);

        /// <summary>"Bosch LBC3086/41" as a file name: "Bosch LBC3086-41". The same on every computer.</summary>
        internal static string FileName(string name)
        {
            var safe = new string(name.Trim().Select(c => c < ' ' || "<>:\"/\\|?*".IndexOf(c) >= 0 ? '-' : c).ToArray()).TrimEnd('.', ' ');
            return safe.Length == 0 ? "speaker" : safe.Length > 120 ? safe.Substring(0, 120) : safe;
        }

        // ------------------------------------------------------------------ directivity files

        /// <summary>
        /// The entry as it is stored in the shared folder. Its directivity file goes there too and is named from the folder on,
        /// because the path on one computer means nothing on another.
        /// </summary>
        private static SpeakerLibraryEntry ToFolder(SpeakerLibraryEntry e)
        {
            string file = e.Data.DirectivityFilePath;
            if (string.IsNullOrEmpty(file) || !Path.IsPathRooted(file)) return e;
            string inFolder = Folder.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            string relative;
            if (file.StartsWith(inFolder, StringComparison.OrdinalIgnoreCase)) relative = file.Substring(inFolder.Length);
            else if (File.Exists(file))
            {
                // Never over a file with other values: speaker types that use it read it at every run
                byte[] content = File.ReadAllBytes(file);
                string to;
                int n = 1;
                do to = Path.Combine(Folder, relative = Path.Combine(Directivity, FileName(e.Name) + (n == 1 ? "" : $" ({n})") + ".csv"));
                while (File.Exists(to) && !File.ReadAllBytes(to).SequenceEqual(content) && n++ > 0);
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                if (!File.Exists(to)) File.WriteAllBytes(to, content);
            }
            else return e;
            return WithFile(e, relative.Replace('\\', '/'));
        }

        private static SpeakerLibraryEntry FromFolder(SpeakerLibraryEntry e)
        {
            string file = e.Data.DirectivityFilePath;
            return string.IsNullOrEmpty(file) || Path.IsPathRooted(file) ? e : WithFile(e, Path.Combine(Folder, file.Replace('/', Path.DirectorySeparatorChar)));
        }

        private static SpeakerLibraryEntry WithFile(SpeakerLibraryEntry e, string file)
        {
            SpeakerProfileMapping data = e.Data.Clone();
            data.DirectivityFilePath = file;
            return new SpeakerLibraryEntry { Name = e.Name, Manufacturer = e.Manufacturer, Model = e.Model, Codes = e.Codes, Data = data, Sheet = e.Sheet };
        }
    }
}
