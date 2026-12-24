using System;
using System.Collections.Generic;
using System.Linq;

namespace SoundCalcs.Domain
{
    /// <summary>
    /// Which models an area's walls are read from, and on which floor. The building's walls are usually split over
    /// several models (architecture, structure, interior), so every linked model and the open one count until the user
    /// leaves one out.
    /// </summary>
    public class WallDetectionSettings
    {
        /// <summary>The open model's id among the models; a link has its element id.</summary>
        public const int OpenModel = 0;

        /// <summary>The models left out. Kept by what is left out, so a model linked later is read too.</summary>
        public List<int> NotUsed { get; set; } = new List<int>();

        /// <summary>The original .ifc the user chose, per IFC link; a link not here uses the file next to its converted copy.</summary>
        public Dictionary<int, string> IfcFiles { get; set; } = new Dictionary<int, string>();

        /// <summary>The plan view the walls were detected in (its element id); 0 = none.</summary>
        public int PlanViewId { get; set; }
        /// <summary>That plan's floor, so a refresh reads the same one whatever view is open then (metres).</summary>
        public string LevelName { get; set; } = "";
        public double? LevelElevationM { get; set; }
        public double? CutElevationM { get; set; }

        public bool Uses(int modelId) => !NotUsed.Contains(modelId);

        public void SetUsed(int modelId, bool used)
        {
            NotUsed.RemoveAll(id => id == modelId);
            if (!used) NotUsed.Add(modelId);
        }

        /// <summary>The .ifc chosen for a link, or empty.</summary>
        public string ChosenIfcFile(int linkInstanceId) =>
            IfcFiles.TryGetValue(linkInstanceId, out string path) ? path ?? "" : "";

        /// <summary>Sets the .ifc of a link; an empty path goes back to the file next to its converted copy.</summary>
        public void ChooseIfcFile(int linkInstanceId, string path)
        {
            path = (path ?? "").Trim().Trim('"');
            if (path.Length == 0) IfcFiles.Remove(linkInstanceId);
            else IfcFiles[linkInstanceId] = path;
        }

        /// <summary>The original .ifc of an IFC link: the chosen one, else the one next to it; empty when neither is known.</summary>
        public string IfcFileOf(LinkSelection link)
        {
            string chosen = ChosenIfcFile(link.LinkInstanceId);
            return chosen.Length > 0 ? chosen : link.IfcFilePath ?? "";
        }

        /// <summary>For an area stored when walls came from the open model and one link: the .ifc chosen for that link.</summary>
        public static WallDetectionSettings FromSingleLink(LinkSelection link)
        {
            var s = new WallDetectionSettings();
            if (link != null && link.IsValid) s.ChooseIfcFile(link.LinkInstanceId, link.IfcFileOverride);
            return s;
        }

        public WallDetectionSettings Clone()
        {
            var c = (WallDetectionSettings)MemberwiseClone();
            c.NotUsed = (NotUsed ?? new List<int>()).Distinct().ToList();
            c.IfcFiles = new Dictionary<int, string>(IfcFiles ?? new Dictionary<int, string>());
            return c;
        }

        /// <summary>The same models and files for a new area, whose floor is not known yet.</summary>
        public WallDetectionSettings ForNewArea()
        {
            WallDetectionSettings c = Clone();
            c.PlanViewId = 0;
            c.LevelName = "";
            c.LevelElevationM = c.CutElevationM = null;
            return c;
        }
    }
}
