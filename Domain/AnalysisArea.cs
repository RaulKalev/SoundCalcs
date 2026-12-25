using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using SoundCalcs.Report;

namespace SoundCalcs.Domain
{
    /// <summary>
    /// One area of a project (a room, a floor, a zone): its own boundary, walls, speakers, room settings and the last
    /// calculation. Areas are what the report lists, like rooms in a lighting calculation.
    /// </summary>
    public class AnalysisArea
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "Area 1";
        public string Notes { get; set; } = "";

        /// <summary>
        /// The one link walls were read from before <see cref="WallDetection"/>. Kept as it was, for a colleague with an
        /// older version who loads the area from the model.
        /// </summary>
        public LinkSelection LinkSelection { get; set; } = new LinkSelection();

        /// <summary>The models and the floor the walls are read from; null in files from before several models were read.</summary>
        public WallDetectionSettings WallDetection { get; set; }

        /// <summary>The Room page values (grid, listener height, RT60 and noise per band, surfaces, ...).</summary>
        public AnalysisSettings Settings { get; set; } = new AnalysisSettings();

        public List<WallLineGroup> WallGroups { get; set; } = new List<WallLineGroup>();
        public List<RoomPolygon> BoundaryRooms { get; set; } = new List<RoomPolygon>();
        public List<int> BoundaryLineIds { get; set; } = new List<int>();
        public bool WallsDetected { get; set; }

        /// <summary>The room the calculation is limited to; null = the whole boundary.</summary>
        public RoomSelection SelectedRoom { get; set; }

        /// <summary>Ceiling height and material and background noise per room (see <see cref="Domain.RoomSettings"/>).</summary>
        public List<RoomSettings> RoomSettings { get; set; } = new List<RoomSettings>();

        /// <summary>Materials the user chose for ceilings by their name in the model.</summary>
        public List<CeilingTypeChoice> CeilingTypes { get; set; } = new List<CeilingTypeChoice>();

        public List<SpeakerTypeGroup> SpeakerGroups { get; set; } = new List<SpeakerTypeGroup>();
        public SpeakerLineFilterType SpeakerLineFilter { get; set; } = SpeakerLineFilterType.Both;

        /// <summary>
        /// What was suggested for the rooms of an area made by "Suggest layout" (its speakers have ids below zero);
        /// null for other areas. Only shown, so not part of the fingerprint.
        /// </summary>
        public List<SuggestedRoom> SuggestedRooms { get; set; }

        // Where the layout and the speakers were read from (document path, else title)
        public string LayoutProjectKey { get; set; }
        public string LayoutProjectName { get; set; }
        public string SpeakersProjectKey { get; set; }
        public string SpeakersProjectName { get; set; }

        /// <summary>The last completed calculation of this area (job files under %AppData%\...\jobs); empty = none.</summary>
        public string LastJobId { get; set; } = "";
        public DateTime? LastRunUtc { get; set; }
        public CalculationQuality? LastRunQuality { get; set; }

        /// <summary><see cref="AreaFingerprint"/> of the inputs the last calculation used.</summary>
        public string ResultFingerprint { get; set; } = "";

        /// <summary>
        /// The area this one is compared with on the Results page; empty = none. It changes no result, so it is not in
        /// <see cref="AreaFingerprint"/>.
        /// </summary>
        public string CompareAreaId { get; set; } = "";

        public bool HasResults => !string.IsNullOrEmpty(LastJobId);

        /// <summary>Whether the last results still match the inputs (none, current or outdated).</summary>
        public AreaResultStatus ResultStatus =>
            !HasResults ? AreaResultStatus.NotCalculated
            : ResultFingerprint == AreaFingerprint.Compute(this) ? AreaResultStatus.Current : AreaResultStatus.Outdated;

        /// <summary>
        /// A deep copy with a new id and no results (Duplicate). It is compared with this area once it is calculated:
        /// an area is copied to try another layout.
        /// </summary>
        public AnalysisArea CloneAsNew(string name)
        {
            AnalysisArea c = DeepCopy();
            c.Id = Guid.NewGuid().ToString("N");
            c.Name = name;
            c.LastJobId = "";
            c.LastRunUtc = null;
            c.LastRunQuality = null;
            c.ResultFingerprint = "";
            c.CompareAreaId = Id;
            return c;
        }

        /// <summary>A copy that shares nothing mutable with this area.</summary>
        public AnalysisArea DeepCopy()
        {
            var c = (AnalysisArea)MemberwiseClone();
            c.LinkSelection = LinkSelection == null ? new LinkSelection() : (LinkSelection)LinkSelection.Clone();
            c.WallDetection = WallDetection?.Clone();
            c.Settings = Settings == null ? new AnalysisSettings() : Settings.Clone();
            c.WallGroups = (WallGroups ?? new List<WallLineGroup>()).Select(g => g.Clone()).ToList();
            c.BoundaryRooms = (BoundaryRooms ?? new List<RoomPolygon>()).Select(r => r.Clone()).ToList();
            c.BoundaryLineIds = new List<int>(BoundaryLineIds ?? new List<int>());
            c.SelectedRoom = SelectedRoom?.Clone();
            c.RoomSettings = (RoomSettings ?? new List<RoomSettings>()).Select(r => r.Clone()).ToList();
            c.CeilingTypes = (CeilingTypes ?? new List<CeilingTypeChoice>()).Select(t => t.Clone()).ToList();
            c.SpeakerGroups = (SpeakerGroups ?? new List<SpeakerTypeGroup>()).Select(g => g.Clone()).ToList();
            c.SuggestedRooms = SuggestedRooms?.Select(r => r.Clone()).ToList();
            return c;
        }
    }

    /// <summary>A Revit project's SoundCalcs data: its areas and its report settings. Stored per user and document.</summary>
    public class SoundCalcsProject
    {
        public int Version { get; set; } = 1;

        /// <summary>Document path (title while unsaved) and title.</summary>
        public string ProjectKey { get; set; } = "";
        public string ProjectName { get; set; } = "";

        public List<AnalysisArea> Areas { get; set; } = new List<AnalysisArea>();
        public string ActiveAreaId { get; set; } = "";

        public ProjectInfo ProjectInfo { get; set; } = new ProjectInfo();
        public ReportCriteria Criteria { get; set; } = new ReportCriteria();
        public ReportOptions ReportOptions { get; set; } = new ReportOptions();

        /// <summary>Folder the last report was saved to.</summary>
        public string LastReportFolder { get; set; } = "";

        /// <summary>
        /// Every run the areas stored in the Revit model have ever used, so their results are not cleaned up
        /// (<c>IO.JobCleanup</c>): the copy in the model, or in an older version of the file, can be loaded any time.
        /// Null until the model has been looked at.
        /// </summary>
        public List<string> ModelJobIds { get; set; }

        /// <summary>Adds runs to <see cref="ModelJobIds"/>. Returns whether anything changed.</summary>
        public bool RememberModelJobs(IEnumerable<string> jobIds)
        {
            var known = new HashSet<string>(ModelJobIds ?? new List<string>());
            bool changed = ModelJobIds == null;
            foreach (string id in jobIds ?? Enumerable.Empty<string>()) changed |= known.Add(id);
            if (changed) ModelJobIds = known.OrderBy(id => id, StringComparer.Ordinal).ToList();
            return changed;
        }

        public AnalysisArea ActiveArea =>
            Areas.FirstOrDefault(a => a.Id == ActiveAreaId) ?? Areas.FirstOrDefault();

        public AnalysisArea Find(string id) => Areas.FirstOrDefault(a => a.Id == id);

        /// <summary>"Area N" with the lowest N not in use.</summary>
        public string NextAreaName(string stem = "Area")
        {
            for (int n = 1; ; n++)
            {
                string name = stem + " " + n.ToString(CultureInfo.InvariantCulture);
                if (Areas.All(a => !string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase))) return name;
            }
        }

        /// <summary>"Area 1 (suggested)", then "Area 1 (suggested 2)": also when the area is a suggested one itself.</summary>
        /// <param name="word">"suggested" in the user's language.</param>
        public string SuggestedAreaName(string areaName, string word = "suggested") => FreeName(areaName, word, "suggested");

        /// <summary>"Area 1 (copy)", then "Area 1 (copy 2)": also when the area is a copy itself.</summary>
        /// <param name="word">"copy" in the user's language.</param>
        public string CopyAreaName(string areaName, string word = "copy") => FreeName(areaName, word, "copy");

        /// <summary>The area's name with what it is behind it, and the lowest number that no other area has.</summary>
        private string FreeName(string areaName, string what, string english)
        {
            string stem = System.Text.RegularExpressions.Regex.Replace(areaName ?? "",
                @" \((" + System.Text.RegularExpressions.Regex.Escape(what) + "|" + english + @")( \d+)?\)$", "");
            for (int n = 1; ; n++)
            {
                string name = stem + " (" + what + (n == 1 ? "" : " " + n.ToString(CultureInfo.InvariantCulture)) + ")";
                if (Areas.All(a => !string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase))) return name;
            }
        }

        /// <summary>Makes the project usable after loading: at least one area, a valid active area, settings present.</summary>
        public void Normalise()
        {
            if (Areas == null) Areas = new List<AnalysisArea>();
            if (Areas.Count == 0) Areas.Add(new AnalysisArea { Name = "Area 1", Settings = new AnalysisSettings().ForNewArea() });
            foreach (AnalysisArea a in Areas)
            {
                if (string.IsNullOrEmpty(a.Id)) a.Id = Guid.NewGuid().ToString("N");
                if (a.Settings == null) a.Settings = new AnalysisSettings();
                if (a.LinkSelection == null) a.LinkSelection = new LinkSelection();
                a.WallDetection = a.WallDetection?.Clone() ?? WallDetectionSettings.FromSingleLink(a.LinkSelection);
                if (a.WallGroups == null) a.WallGroups = new List<WallLineGroup>();
                if (a.BoundaryRooms == null) a.BoundaryRooms = new List<RoomPolygon>();
                if (a.BoundaryLineIds == null) a.BoundaryLineIds = new List<int>();
                if (a.RoomSettings == null) a.RoomSettings = new List<RoomSettings>();
                a.RoomSettings.RemoveAll(r => r == null);
                if (a.CeilingTypes == null) a.CeilingTypes = new List<CeilingTypeChoice>();
                a.CeilingTypes.RemoveAll(t => t == null);
                if (a.SpeakerGroups == null) a.SpeakerGroups = new List<SpeakerTypeGroup>();
                foreach (WallLineGroup g in a.WallGroups)
                    g.WallType = WallTypeCatalog.FindByKey(g.WallType?.Key ?? "");
            }
            if (Find(ActiveAreaId) == null) ActiveAreaId = Areas[0].Id;
            if (ProjectInfo == null) ProjectInfo = new ProjectInfo();
            if (Criteria == null) Criteria = new ReportCriteria();
            if (ReportOptions == null) ReportOptions = new ReportOptions();
            // Files written before lists were replaced on load hold each default many times over
            ReportOptions.TableModes = (ReportOptions.TableModes ?? new ReportOptions().TableModes).Distinct().ToList();
            ReportOptions.PlanModes = (ReportOptions.PlanModes ?? new ReportOptions().PlanModes).Distinct().ToList();
            ReportOptions.ValueChartModes = (ReportOptions.ValueChartModes ?? new ReportOptions().ValueChartModes).Distinct().ToList();
        }
    }

    /// <summary>
    /// A hash of everything in an area that changes its results (geometry, walls, speakers, room settings) and of the
    /// calculation version, so a report can tell when an area's results are out of date. Names, notes and display settings are left out.
    /// </summary>
    public static class AreaFingerprint
    {
        /// <summary>
        /// Goes into every fingerprint. Change it when the calculation gives other results for the same inputs, so
        /// results stored by an earlier version show as outdated.
        /// </summary>
        const string CalculationVersion = "STI:IEC 60268-16:2020;overlapping walls block reflections";

        public static string Compute(AnalysisArea a)
        {
            var sb = new StringBuilder();
            void N(double v) => sb.Append(v.ToString("R", CultureInfo.InvariantCulture)).Append(';');
            void S(string v) => sb.Append(v ?? "").Append('|');
            void B(double[] v) { foreach (double x in v ?? new double[0]) N(x); sb.Append('/'); }
            void P(Vec2 v) { N(v.X); N(v.Y); }
            void P3(Vec3 v) { N(v.X); N(v.Y); N(v.Z); }

            S(CalculationVersion);
            AnalysisSettings s = a.Settings ?? new AnalysisSettings();
            N(s.GridSpacingM); N(s.ReceiverHeightM); N(s.BoundaryOffsetM); N(s.RelativeHumidityPct); N(s.Occupants);
            S(s.AutoRt60PerRoom.ToString()); S(s.FloorSurface.ToString()); S(s.CeilingSurface.ToString());
            B(s.RT60ByBand); B(s.BackgroundNoiseByBand);
            S(a.SpeakerLineFilter.ToString());

            foreach (RoomPolygon r in a.BoundaryRooms ?? new List<RoomPolygon>())
            {
                sb.Append("R:"); N(r.FloorElevationM);
                foreach (Vec2 v in r.Vertices) P(v);
                foreach (List<Vec2> h in r.Holes ?? new List<List<Vec2>>()) { sb.Append('h'); foreach (Vec2 v in h) P(v); }
            }
            // Only when a room is picked, so areas saved before rooms could be picked keep their fingerprint
            if (a.SelectedRoom != null && a.SelectedRoom.IsValid)
            {
                RoomPolygon r = a.SelectedRoom.Polygon;
                sb.Append("C:");
                foreach (Vec2 v in r.Vertices) P(v);
                foreach (List<Vec2> h in r.Holes ?? new List<List<Vec2>>()) { sb.Append('h'); foreach (Vec2 v in h) P(v); }
            }
            // Only rooms with values of their own, so areas saved before them keep their fingerprint. A model height
            // under a typed one is not used, so reading the model again leaves such a room's results current.
            foreach (RoomSettings r in (a.RoomSettings ?? new List<RoomSettings>()).Where(r => r.AffectsResults))
            {
                sb.Append("H:"); N(r.AnchorX); N(r.AnchorY);
                if (r.CeilingHeightM.HasValue) N(r.CeilingHeightM.Value);
                else if (r.ModelHeightM.HasValue) { S(r.ModelHeightSource.ToString()); N(r.ModelHeightM.Value); }
                B(r.BackgroundNoiseByBand);
                // What the ceiling counts as, not its name; a room whose ceiling is the area's keeps its earlier fingerprint
                if (r.CeilingSurface.HasValue) { sb.Append("c:"); S(r.CeilingSurface.ToString()); }
                else if (r.ModelCeiling != null)
                {
                    var parts = r.ModelCeiling.Select(p => (Surface: CeilingTypeChoice.Resolve(a.CeilingTypes, p.Name, p.Surface), p.Share)).ToList();
                    if (parts.All(p => p.Surface == null)) continue;
                    sb.Append("c:"); S(r.ModelCeilingSource.ToString());
                    foreach (var p in parts) { S(p.Surface?.ToString()); N(p.Share); }
                }
            }
            foreach (WallLineGroup g in a.WallGroups ?? new List<WallLineGroup>())
            {
                sb.Append("W:"); S(g.WallType?.Key); N(g.HeightM); S(g.IsObstacle.ToString());
                B(g.EffectiveInsulation);   // the type's own too: results from before a type's values changed are out of date
                foreach (WallSegment2D seg in g.Segments)
                {
                    P(seg.Start); P(seg.End); N(seg.ThicknessM); N(seg.HeightM); N(seg.BaseElevationM);
                    if (seg.RaisedFloorM is double raised) { sb.Append("F:"); N(raised); }
                }
            }
            foreach (SpeakerTypeGroup g in a.SpeakerGroups ?? new List<SpeakerTypeGroup>())
            {
                sb.Append("S:"); S(g.TypeKey);
                SpeakerProfileMapping m = g.Mapping ?? new SpeakerProfileMapping();
                S(m.ProfileSource.ToString()); S(m.GllFilePath); S(m.DirectivityFilePath);
                N(m.OnAxisSplDb); N(m.ConeHalfAngleDeg); N(m.OffAxisAttenuationDb);
                B(m.SpectrumShapeByBand); B(m.CoverageAngleByBandDeg);
                // Only when used, so results from before the vertical angles and the tilt existed stay current
                if (m.HasTwoPlanes) { sb.Append("A:"); B(m.VerticalAngleByBandDeg); }
                if (m.TiltDownDeg != 0 && m.ProfileSource == ProfileSourceType.WallMounted) { sb.Append("T:"); N(m.TiltDownDeg); }
                foreach (SpeakerInstance i in g.Instances)
                {
                    sb.Append(i.ElementId).Append(':'); P3(i.Position); P3(i.FacingDirection); N(i.LevelElevationM); S(i.AbLine);
                }
            }

            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                return string.Concat(hash.Take(12).Select(b => b.ToString("x2")));
            }
        }
    }
}
