using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Domain.Ifc;

namespace SoundCalcs.Domain
{
    /// <summary>What a <see cref="ModelWall"/> is: a wall, a door / window standing in or for one, or a column.</summary>
    public enum ModelWallKind { Wall, Door, Window, Column }

    /// <summary>
    /// One wall read from a model (the open one, a linked Revit model or a linked IFC), in metres and host coordinates.
    /// A Revit wall comes with its centerline and thickness; an IFC wall, which Revit rebuilds as a shape only, and an
    /// in-place wall with the outlines of its top faces. Doors, windows (curtain wall panels among them) and columns come
    /// the same way with their <see cref="Kind"/>.
    /// </summary>
    public class ModelWall
    {
        public ModelWallKind Kind { get; set; } = ModelWallKind.Wall;
        public int ElementId { get; set; }
        /// <summary>IfcGUID parameter: matches the wall in the original file.</summary>
        public string IfcGuid { get; set; } = "";
        /// <summary>Row name for the walls table: the wall type, or the IFC type / object type.</summary>
        public string GroupName { get; set; } = "";
        /// <summary>More words about what it is (the family of a door), only for guessing its wall type.</summary>
        public string Hint { get; set; } = "";
        /// <summary>A curtain wall, whatever its type is called.</summary>
        public bool IsGlazed { get; set; }

        /// <summary>The middle of a Revit wall or door in plan, with <see cref="ThicknessM"/>; empty when only its shape is known.</summary>
        public List<Vec2> Centerline { get; set; } = new List<Vec2>();
        public double ThicknessM { get; set; }

        /// <summary>Plan outlines of its top faces (one per solid); see <see cref="WallFootprint.FromOutline"/>.</summary>
        public List<List<Vec2>> Outlines { get; set; } = new List<List<Vec2>>();
        /// <summary>All its vertices in plan: the fallback when no outline could be read.</summary>
        public List<Vec2> Points { get; set; } = new List<Vec2>();
        /// <summary>
        /// Its section at the height it is looked at (<see cref="FloorPlace.CutM"/>), per solid (<see cref="WallSection.Slice"/>); null when it was not read. An
        /// empty list means there is nothing of the wall at that height (an opening over its whole length).
        /// </summary>
        public List<List<SectionEdge>> Section { get; set; }

        public double BaseZ { get; set; }
        public double TopZ { get; set; }
        public string AcousticRating { get; set; }
        public List<string> Materials { get; set; } = new List<string>();
    }

    /// <summary>The walls, doors, windows and columns of one model.</summary>
    public class WallSource
    {
        /// <summary>The model's name as the links list shows it.</summary>
        public string Name { get; set; } = "";
        /// <summary>The link's element id in the host model; 0 = the open model itself.</summary>
        public int LinkInstanceId { get; set; }
        public bool IsIfc { get; set; }
        /// <summary>False for a link that is unloaded in Revit: nothing can be read from it.</summary>
        public bool IsLoaded { get; set; } = true;
        /// <summary>A model attached to the link, not the link itself.</summary>
        public bool IsAttached { get; set; }
        public List<ModelWall> Walls { get; set; } = new List<ModelWall>();
        /// <summary>Where the original IFC file of an IFC link should be; empty when it is not known.</summary>
        public string IfcFilePath { get; set; } = "";
        /// <summary>That file, read; null to use the shapes only.</summary>
        public IfcFileData File { get; set; }
        /// <summary>Elements the reader left out because they stand on another floor.</summary>
        public int OtherLevel { get; set; }
        /// <summary>Elements the reader left out because they are demolished, or not built yet, in the plan's phase.</summary>
        public int OtherPhase { get; set; }
        /// <summary>Elements with no readable shape.</summary>
        public int Unusable { get; set; }
    }

    /// <summary>What detection found in one model.</summary>
    public class WallSourceReport
    {
        public string Name { get; set; } = "";
        public int LinkInstanceId { get; set; }
        public bool IsIfc { get; set; }
        public bool IsLoaded { get; set; } = true;
        public bool IsAttached { get; set; }

        public int WallCount { get; set; }
        /// <summary>Walls with their own centerline and thickness (Revit walls).</summary>
        public int FromCenterline { get; set; }
        /// <summary>Walls placed from the IFC file's axis and layer thickness.</summary>
        public int FromFile { get; set; }
        /// <summary>Walls whose sides were paired from their shape.</summary>
        public int FromOutline { get; set; }
        /// <summary>Walls that fell back to their enclosing rectangle.</summary>
        public int FromRectangle { get; set; }
        /// <summary>Walls, doors, windows and columns another model has at the same place: counted once.</summary>
        public int Duplicates { get; set; }
        /// <summary>Doors and windows set into a wall (the wall cut around them), and standing on their own.</summary>
        public int OpeningsInWalls { get; set; }
        public int OpeningsFree { get; set; }
        /// <summary>Openings in the walls with no door or window in them.</summary>
        public int EmptyOpenings { get; set; }
        /// <summary>Columns standing free, and those inside a wall (left to the wall).</summary>
        public int Columns { get; set; }
        public int ColumnsInWalls { get; set; }
        public int ColumnsSmall { get; set; }
        public int OtherLevel { get; set; }
        public int OtherPhase { get; set; }
        public int Unusable { get; set; }

        /// <summary>How the IFC file was used, for the status line and the log.</summary>
        public string FileStatus { get; set; } = "";
        public PlanTransform FileToModel { get; set; }
        public double FitResidualM { get; set; }

        /// <summary>Whether the model has anything on this floor.</summary>
        public bool HasWalls => WallCount + OpeningsInWalls + OpeningsFree + Columns + ColumnsInWalls + Duplicates > 0;

        /// <summary>"212 walls, 40 doors and windows, 12 columns; 31 also in another model", for the models list.</summary>
        public string Caption()
        {
            if (!IsLoaded) return "Not loaded in Revit";
            if (!HasWalls) return OtherLevel > 0 ? "No walls on this floor" : "No walls";
            var found = new List<string> { Count(WallCount, "wall") };
            if (OpeningsInWalls + OpeningsFree > 0) found.Add(Count(OpeningsInWalls + OpeningsFree, "door or window", "doors and windows"));
            if (Columns > 0) found.Add(Count(Columns, "column"));
            string text = string.Join(", ", found);
            if (Duplicates > 0) text += $"; {Duplicates} also in another model, counted once";
            return text;
        }

        /// <summary>Everything about the model, for the log.</summary>
        public string Summary()
        {
            var parts = new List<string> { Count(WallCount, "wall") };
            if (FromCenterline > 0) parts.Add($"{FromCenterline} from centerlines");
            if (FromFile > 0) parts.Add($"{FromFile} from the IFC file");
            if (FromOutline > 0) parts.Add($"{FromOutline} from shapes");
            if (FromRectangle > 0) parts.Add($"{FromRectangle} approximated");
            if (OpeningsInWalls + OpeningsFree > 0)
                parts.Add($"{OpeningsInWalls + OpeningsFree} door(s)/window(s), {OpeningsFree} standing free (glazing, curtain panels)");
            if (EmptyOpenings > 0) parts.Add($"{EmptyOpenings} opening(s) without a door");
            if (Columns + ColumnsInWalls + ColumnsSmall > 0)
                parts.Add($"{Columns} column(s)" + (ColumnsInWalls > 0 ? $" ({ColumnsInWalls} more inside walls)" : "") +
                    (ColumnsSmall > 0 ? $", {ColumnsSmall} thinner than {ModelWallBuilder.MinColumnSizeM * 1000:F0} mm left out" : ""));
            if (Duplicates > 0) parts.Add($"{Duplicates} also in another model");
            if (OtherLevel > 0) parts.Add($"{OtherLevel} on other levels skipped");
            if (OtherPhase > 0) parts.Add($"{OtherPhase} of other phases skipped");
            if (Unusable > 0) parts.Add($"{Unusable} unreadable");
            return string.Join(", ", parts) + (FileStatus.Length > 0 ? "; " + FileStatus : "");
        }

        private static string Count(int n, string one, string many = null) => $"{n} {(n == 1 ? one : many ?? one + "s")}";
    }

    public class ModelWallBuildOptions
    {
        /// <summary>
        /// Floor level of the analysis (metres). Walls that do not stand at <see cref="ProbeHeightM"/> above it
        /// (other storeys) are left out. Null keeps every wall.
        /// </summary>
        public double? LevelElevationM { get; set; }
        public double ProbeHeightM { get; set; } = 1.2;

        /// <summary>
        /// The storey with its higher parts, when the reader has seen every door; null finds them from the doors given.
        /// </summary>
        public FloorCut Floor { get; set; }

        /// <summary>The original IFC file when the walls of one IFC link are passed without a <see cref="WallSource"/>.</summary>
        public IfcFileData File { get; set; }

        /// <summary>
        /// Largest accepted median distance between a wall placed from the file and its shape (metres).
        /// Larger means the file does not line up with the link (another version or file): it is not used.
        /// </summary>
        public double MaxFitResidualM { get; set; } = 0.25;
    }

    public class ModelWallBuildResult
    {
        public List<WallLineGroup> Groups { get; set; } = new List<WallLineGroup>();

        /// <summary>The storey the walls stand on, with its higher parts; null when every storey was asked for.</summary>
        public FloorCut Floor { get; set; }

        /// <summary>What was found in each model, in the order they were given.</summary>
        public List<WallSourceReport> Sources { get; set; } = new List<WallSourceReport>();

        public int WallCount => Sources.Sum(s => s.WallCount);
        public int FromFile => Sources.Sum(s => s.FromFile);
        public int FromOutline => Sources.Sum(s => s.FromOutline);
        public int FromRectangle => Sources.Sum(s => s.FromRectangle);
        public int OtherLevel => Sources.Sum(s => s.OtherLevel);
        public int Unusable => Sources.Sum(s => s.Unusable);
        public int Duplicates => Sources.Sum(s => s.Duplicates);
        public int OpeningsInWalls => Sources.Sum(s => s.OpeningsInWalls);
        public int OpeningsFree => Sources.Sum(s => s.OpeningsFree);
        public int EmptyOpenings => Sources.Sum(s => s.EmptyOpenings);
        public int Columns => Sources.Sum(s => s.Columns);
        public int ColumnsInWalls => Sources.Sum(s => s.ColumnsInWalls);
        public int ColumnsSmall => Sources.Sum(s => s.ColumnsSmall);

        /// <summary>The first model's (tests and the harness pass one).</summary>
        public string FileStatus => Sources.Count > 0 ? Sources[0].FileStatus : "";
        public PlanTransform FileToModel => Sources.Count > 0 ? Sources[0].FileToModel : null;
        public double FitResidualM => Sources.Count > 0 ? Sources[0].FitResidualM : 0;

        public string Summary() => string.Join("; ", Sources.Select(s => (s.Name.Length > 0 ? s.Name + ": " : "") + s.Summary()));
    }
}
