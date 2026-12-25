using System;
using System.IO;
using System.Linq;
using SoundCalcs.Domain;

namespace SoundCalcs.IO
{
    /// <summary>
    /// Pictures of the speakers: files in "pictures" beside the library, named after the product ("Bosch LBC3086-41.jpg"). One is
    /// read only when its speaker is looked at. A speaker without one shows none.
    /// </summary>
    public static class SpeakerPictures
    {
        private static readonly string[] Extensions = { ".jpg", ".jpeg", ".png" };

        /// <summary>For the dialog that chooses one.</summary>
        public const string DialogFilter = "Pictures (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png";

        /// <summary>A picture out of a camera is shown as well; anything larger is a mistake.</summary>
        public const long MaxBytes = 20_000_000;

        public static string Folder => Path.Combine(SpeakerLibraryStore.Place, "pictures");

        /// <summary>The same for one's own version of a product as for the product: maker and code, else the name.</summary>
        internal static string FileName(SpeakerLibraryEntry e) =>
            SpeakerLibraryStore.FileName(string.IsNullOrWhiteSpace(e.Model) ? e.Name : (e.Manufacturer + " " + e.Model).Trim());

        /// <summary>The speaker's picture, or null.</summary>
        public static string Find(SpeakerLibraryEntry e)
        {
            string file = Path.Combine(Folder, FileName(e));
            return Extensions.Select(x => file + x).FirstOrDefault(File.Exists);
        }

        /// <summary>The file's content; null when it is gone or in use. Read in the background: Dropbox may have to fetch it first.</summary>
        public static byte[] Read(string file)
        {
            try { return new FileInfo(file).Length > MaxBytes ? null : File.ReadAllBytes(file); }
            catch (Exception ex)
            {
                FileLogger.Log($"Speaker library: {file} could not be opened: {ex.Message}");
                return null;
            }
        }

        /// <summary>Copies a picture for <paramref name="e"/> into the library, in place of the one it has. False with the reason.</summary>
        public static bool Set(SpeakerLibraryEntry e, string from, out string error)
        {
            error = null;
            try
            {
                string extension = Path.GetExtension(from).ToLowerInvariant();
                if (!Extensions.Contains(extension)) { error = "Choose a JPG or PNG picture."; return false; }
                if (new FileInfo(from).Length > MaxBytes) { error = "The picture is larger than 20 MB."; return false; }
                Directory.CreateDirectory(Folder);
                string old = Find(e), to = Path.Combine(Folder, FileName(e) + extension);
                if (string.Equals(Path.GetFullPath(from), Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase)) return true;
                File.Copy(from, to, true);
                if (old != null && !string.Equals(old, to, StringComparison.OrdinalIgnoreCase)) File.Delete(old);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                FileLogger.Log($"Speaker library: the picture could not be saved: {ex.Message}");
                return false;
            }
        }
    }
}
