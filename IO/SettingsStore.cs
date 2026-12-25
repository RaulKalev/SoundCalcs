using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SoundCalcs.Domain;

namespace SoundCalcs.IO
{
    /// <summary>
    /// Root settings object persisted to JSON.
    /// </summary>
    public class PluginSettings
    {
        public LinkSelection LinkSelection { get; set; } = new LinkSelection();
        public AnalysisSettings AnalysisSettings { get; set; } = new AnalysisSettings();
        public List<SpeakerProfileMapping> SpeakerMappings { get; set; } = new List<SpeakerProfileMapping>();

        /// <summary>Wall line groups selected by the user (detail lines or auto-detected).</summary>
        public List<WallLineGroup> WallGroups { get; set; } = new List<WallLineGroup>();

        /// <summary>Boundary polygon produced by SelectBoundary.</summary>
        public List<RoomPolygon> BoundaryRooms { get; set; } = new List<RoomPolygon>();

        /// <summary>Speaker type groups (instances + mappings) last picked by the user.</summary>
        public List<SpeakerTypeGroup> SavedSpeakerGroups { get; set; } = new List<SpeakerTypeGroup>();

        // Where the boundary/walls and the speakers were taken from (document path, else title), so a run can
        // warn when they belong to another project. Empty in settings written before this was recorded.
        public string LayoutProjectKey { get; set; }
        public string LayoutProjectName { get; set; }
        public string SpeakersProjectKey { get; set; }
        public string SpeakersProjectName { get; set; }

        /// <summary>Detail lines the boundary was traced from, read again by Refresh. Empty in older settings.</summary>
        public List<int> BoundaryLineIds { get; set; } = new List<int>();

        /// <summary>Read only (settings of the first IFC version): the file is now kept on <see cref="LinkSelection"/>.</summary>
        public string IfcFileOverride { get; set; } = "";

        /// <summary>True when the walls came from "Detect walls" (Refresh detects them again).</summary>
        public bool WallsDetected { get; set; }

        /// <summary>
        /// True once the layout above (written before projects had areas) has become an area of a project; it is then
        /// never copied into another project. Layouts now live in the project files (<see cref="ProjectStore"/>).
        /// </summary>
        public bool LegacyLayoutMigrated { get; set; }

        /// <summary>The speaker list follows the model by itself.</summary>
        public bool FollowSpeakers { get; set; }

        /// <summary>The shown area is calculated again by itself after a change.</summary>
        public bool CalculateAutomatically { get; set; }

        /// <summary>
        /// Folder the team shares for the speaker library (<see cref="SpeakerLibraryStore"/>). "" keeps it on this computer; null
        /// until the user has chosen, so that the library window asks at its first opening.
        /// </summary>
        public string SpeakerLibraryFolder { get; set; }

        /// <summary>Whether the layout fields hold anything (a boundary, walls or speakers).</summary>
        [JsonIgnore]
        public bool HasLegacyLayout =>
            (BoundaryRooms?.Count ?? 0) > 0 || (WallGroups?.Count ?? 0) > 0 || (SavedSpeakerGroups?.Count ?? 0) > 0;
    }

    /// <summary>
    /// Handles Vec2's readonly fields so Newtonsoft.Json can round-trip them.
    /// </summary>
    class Vec2Converter : JsonConverter<Vec2>
    {
        public override Vec2 ReadJson(JsonReader reader, Type objectType, Vec2 existingValue,
            bool hasExistingValue, JsonSerializer serializer)
        {
            var jo = JObject.Load(reader);
            return new Vec2(jo["X"]?.Value<double>() ?? 0, jo["Y"]?.Value<double>() ?? 0);
        }

        public override void WriteJson(JsonWriter writer, Vec2 value, JsonSerializer serializer)
        {
            writer.WriteStartObject();
            writer.WritePropertyName("X"); writer.WriteValue(value.X);
            writer.WritePropertyName("Y"); writer.WriteValue(value.Y);
            writer.WriteEndObject();
        }
    }

    /// <summary>
    /// Handles Vec3's readonly fields so Newtonsoft.Json can round-trip them.
    /// </summary>
    class Vec3Converter : JsonConverter<Vec3>
    {
        public override Vec3 ReadJson(JsonReader reader, Type objectType, Vec3 existingValue,
            bool hasExistingValue, JsonSerializer serializer)
        {
            var jo = JObject.Load(reader);
            return new Vec3(
                jo["X"]?.Value<double>() ?? 0,
                jo["Y"]?.Value<double>() ?? 0,
                jo["Z"]?.Value<double>() ?? 0);
        }

        public override void WriteJson(JsonWriter writer, Vec3 value, JsonSerializer serializer)
        {
            writer.WriteStartObject();
            writer.WritePropertyName("X"); writer.WriteValue(value.X);
            writer.WritePropertyName("Y"); writer.WriteValue(value.Y);
            writer.WritePropertyName("Z"); writer.WriteValue(value.Z);
            writer.WriteEndObject();
        }
    }

    /// <summary>
    /// Reads a wall type back as its catalog entry (by key). Without this, Newtonsoft fills the default entry the
    /// property starts with (its properties are read-only), and every wall type came back as the default.
    /// </summary>
    class WallTypeInfoConverter : JsonConverter<WallTypeInfo>
    {
        public override bool CanWrite => false;

        public override WallTypeInfo ReadJson(JsonReader reader, Type objectType, WallTypeInfo existingValue,
            bool hasExistingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return null;
            var jo = JObject.Load(reader);
            string key = jo["Key"]?.Value<string>() ?? "";
            WallTypeInfo known = WallTypeCatalog.All.Find(w => w.Key == key);
            if (known != null) return known;
            // Unknown key (a type removed from the catalog): the nearest rating
            int stc = jo["StcRating"]?.Value<int>() ?? WallTypeCatalog.Default.StcRating;
            return WallTypeCatalog.FindClosestByStc(stc);
        }

        public override void WriteJson(JsonWriter writer, WallTypeInfo value, JsonSerializer serializer) =>
            throw new NotSupportedException();
    }

    /// <summary>
    /// Reads and writes plugin settings to a JSON file under %AppData%.
    /// Path: %AppData%\RK Tools\SoundCalcs\settings.json
    /// </summary>
    public static class SettingsStore
    {
        private static readonly string SettingsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "RK Tools", "SoundCalcs");

        private static readonly string SettingsPath = Path.Combine(SettingsDir, "settings.json");

        internal static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore,
            DefaultValueHandling = DefaultValueHandling.Include,
            // Stored lists replace the defaults a property starts with (by default Newtonsoft appends to them, so a
            // default list grew by its stored copy on every load)
            ObjectCreationHandling = ObjectCreationHandling.Replace,
            Converters = { new Vec2Converter(), new Vec3Converter(), new WallTypeInfoConverter() }
        };

        public static PluginSettings Load()
        {
            try
            {
                if (!File.Exists(SettingsPath))
                    return new PluginSettings();

                string json = File.ReadAllText(SettingsPath);
                PluginSettings settings = JsonConvert.DeserializeObject<PluginSettings>(json, JsonSettings);
                return settings ?? new PluginSettings();
            }
            catch (Exception ex)
            {
                // Keep the unreadable file (the next autosave would otherwise overwrite it with defaults)
                FileLogger.Log($"Settings could not be read ({ex.Message}); kept as settings.bad.json");
                try { File.Copy(SettingsPath, Path.Combine(SettingsDir, "settings.bad.json"), true); } catch { }
                return new PluginSettings();
            }
        }

        public static void Save(PluginSettings settings)
        {
            try
            {
                if (!Directory.Exists(SettingsDir))
                    Directory.CreateDirectory(SettingsDir);

                // Write a temporary file and swap it in, so a crash mid-write can't leave a truncated file
                string json = JsonConvert.SerializeObject(settings, JsonSettings);
                string temp = SettingsPath + ".tmp";
                File.WriteAllText(temp, json);
                if (File.Exists(SettingsPath)) File.Replace(temp, SettingsPath, null);
                else File.Move(temp, SettingsPath);
                Debug.WriteLine($"[SoundCalcs] Settings saved to {SettingsPath}");
            }
            catch (Exception ex)
            {
                FileLogger.Log($"Settings could not be saved: {ex.Message}");
            }
        }

        /// <summary>
        /// Return the directory used for settings, for display in UI.
        /// </summary>
        public static string GetSettingsDirectory() => SettingsDir;
    }
}
