using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Autodesk.Revit.DB;
using SoundCalcs.Domain;

namespace SoundCalcs.Revit
{
    /// <summary>
    /// Reads the walls, doors, windows and columns a plan's cut plane passes through, from the open model and its links
    /// (Revit models and IFCs alike), for <see cref="ModelWallBuilder"/>. A building's walls are usually spread over the
    /// architect's, the structural engineer's and the interior designer's models. Must be called on the Revit API thread.
    /// </summary>
    public class ModelWallReader
    {
        private readonly Document _doc;
        private readonly ElementId _phase;

        /// <summary>The storey read, with its higher parts once <see cref="FindHigherFloors"/> looked for them; null = every storey.</summary>
        public FloorCut Floor { get; private set; }

        /// <summary>Links read so far: the same model linked directly and through another one is read once.</summary>
        private readonly List<(string Path, Transform Place)> _read = new List<(string, Transform)>();

        /// <param name="plan">The view whose phase counts: what it shows as demolished or not yet built is left out.</param>
        /// <param name="floor">The plan's floor and cut plane; null reads every floor.</param>
        public ModelWallReader(Document doc, View plan, FloorCut floor)
        {
            _doc = doc ?? throw new ArgumentNullException(nameof(doc));
            Floor = floor;
            ElementId phase = null;
            try { phase = plan?.get_Parameter(BuiltInParameter.VIEW_PHASE)?.AsElementId(); } catch { }
            _phase = phase != null && doc.GetElement(phase) is Phase ? phase : LastPhase(doc);
        }

        /// <summary>
        /// Finds the parts of the storey that lie half a floor higher, from the doors of all the models that will be read.
        /// Call before reading them: the architect's doors tell how the structural engineer's walls are cut.
        /// </summary>
        public void FindHigherFloors(bool openModel, IEnumerable<LinkSelection> links)
        {
            if (Floor == null) return;
            var doors = new List<(double, double)>();
            void Add(Document doc, Transform place, int depth)
            {
                foreach (Element e in Elements(doc, BuiltInCategory.OST_Doors))
                {
                    BoundingBoxXYZ box = e.get_BoundingBox(null);
                    if (box == null || e.DesignOption?.IsPrimary == false) continue;
                    HeightOf(box, place, out double baseM, out double topM);
                    doors.Add((baseM, topM));
                }
                if (depth >= 3 || doc == _doc) return;
                foreach (RevitLinkInstance child in AttachedLinks(doc))
                    if (child.GetLinkDocument() is Document attached) Add(attached, place.Multiply(child.GetTotalTransform()), depth + 1);
            }
            if (openModel) Add(_doc, Transform.Identity, 0);
            foreach (LinkSelection link in links)
                if (_doc.GetElement(RevitCompat.ToElementId(link.LinkInstanceId)) is RevitLinkInstance instance && instance.GetLinkDocument() is Document doc)
                    Add(doc, instance.GetTotalTransform(), 0);
            Floor = new FloorCut(Floor.LevelM, Floor.CutM, doors);
        }

        /// <summary>The walls modelled in the open model itself.</summary>
        public WallSource ReadHost(string name)
        {
            var source = new WallSource { Name = name };
            ReadDocument(_doc, Transform.Identity, _phase, source);
            return source;
        }

        /// <summary>
        /// The walls of a link, then of the models attached to it (Revit shows those with it), each its own source under the
        /// link's id. A link that is not loaded gives one empty source that says so.
        /// </summary>
        public List<WallSource> ReadLink(LinkSelection link)
        {
            var sources = new List<WallSource>();
            var instance = _doc.GetElement(RevitCompat.ToElementId(link.LinkInstanceId)) as RevitLinkInstance;
            if (instance?.GetLinkDocument() == null)
                sources.Add(new WallSource { Name = link.LinkName, LinkInstanceId = link.LinkInstanceId, IsIfc = link.IsIfc, IsLoaded = false });
            else
                ReadLink(_doc, instance, Transform.Identity, _phase, link.LinkName, link.LinkInstanceId, link.IsIfc, 0, sources);
            return sources;
        }

        private void ReadLink(Document parent, RevitLinkInstance instance, Transform parentPlace, ElementId parentPhase,
            string name, int topLinkId, bool? isIfc, int depth, List<WallSource> sources)
        {
            Document doc = instance.GetLinkDocument();
            if (doc == null) return;
            Transform place = parentPlace.Multiply(instance.GetTotalTransform());
            string path = doc.PathName.Length > 0 ? doc.PathName : doc.Title;
            if (_read.Any(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase) && r.Place.AlmostEqual(place))) return;
            _read.Add((path, place));

            bool ifcPath = LinkSelection.DetectIfc(doc.PathName, out string ifcFile);
            var source = new WallSource
            {
                Name = name, LinkInstanceId = topLinkId, IsAttached = depth > 0, IsIfc = isIfc ?? ifcPath, IfcFilePath = ifcFile
            };
            // Everything in a linked IFC belongs to one phase of its own
            ElementId phase = source.IsIfc ? null : PhaseIn(parent, instance, doc, parentPhase);
            ReadDocument(doc, place, phase, source);
            if (source.Walls.Count == 0 && source.OtherPhase > 0 && LastPhase(doc) is ElementId last && last != phase)
            {
                // Nothing exists in the phase the plan's was matched to: the phases of the two models don't correspond
                source.OtherLevel = source.OtherPhase = source.Unusable = 0;
                ReadDocument(doc, place, phase = last, source);
            }
            sources.Add(source);

            if (depth >= 3) return;
            foreach (RevitLinkInstance child in AttachedLinks(doc))
                ReadLink(doc, child, place, phase ?? LastPhase(doc), doc.GetElement(child.GetTypeId()).Name, topLinkId, null, depth + 1, sources);
        }

        /// <summary>The links of a linked model that Revit shows with it.</summary>
        private static IEnumerable<RevitLinkInstance> AttachedLinks(Document doc) =>
            Elements(doc, typeof(RevitLinkInstance)).Cast<RevitLinkInstance>()
                .Where(l => doc.GetElement(l.GetTypeId()) is RevitLinkType type && type.AttachmentType == AttachmentType.Attachment);

        private static ElementId LastPhase(Document doc) =>
            doc.Phases != null && doc.Phases.Size > 0 ? doc.Phases.get_Item(doc.Phases.Size - 1).Id : null;

        /// <summary>The link's phase that corresponds to the plan's: as set in the link's phase mapping, else its last.</summary>
        private static ElementId PhaseIn(Document parent, RevitLinkInstance instance, Document doc, ElementId phase)
        {
            try
            {
                if (phase != null && parent.GetElement(instance.GetTypeId()) is RevitLinkType type &&
                    type.GetPhaseMap().TryGetValue(phase, out ElementId mapped) && doc.GetElement(mapped) is Phase)
                    return mapped;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[SoundCalcs] Phase mapping of {instance.Name} unreadable: {ex.Message}");
            }
            return LastPhase(doc);
        }

        // ---- One model ----

        private void ReadDocument(Document doc, Transform place, ElementId phase, WallSource source)
        {
            var seen = new HashSet<ElementId>();
            // read: given the element and the height to cut it at
            void Read(Element e, ModelWallKind kind, Func<Element, double?, ModelWall> read)
            {
                if (e == null || !seen.Add(e.Id)) return;
                try
                {
                    if (!Stands(e, kind, place, source, out double? cutM) || !Exists(e, phase, source)) return;
                    ModelWall w = read(e, cutM);
                    if (w == null) { source.Unusable++; return; }
                    w.Kind = kind;
                    w.ElementId = RevitCompat.GetIdValue(e.Id);
                    source.Walls.Add(w);
                }
                catch (Exception ex)
                {
                    source.Unusable++;
                    Debug.WriteLine($"[SoundCalcs] {kind} {e.Id} of '{source.Name}' skipped: {ex.Message}");
                }
            }

            foreach (Element e in Elements(doc, BuiltInCategory.OST_Walls))
            {
                if (e is Wall wall && wall.IsStackedWall)
                {
                    // Each wall it is stacked from stands at its own heights
                    foreach (ElementId id in wall.GetStackedWallMemberIds())
                        Read(doc.GetElement(id), ModelWallKind.Wall, (x, cutM) => RevitWall(doc, (Wall)x, place, cutM));
                    continue;
                }
                Read(e, ModelWallKind.Wall, (x, cutM) => x is Wall w ? RevitWall(doc, w, place, cutM) : Shape(doc, x, ModelWallKind.Wall, place, cutM));
            }
            foreach (var (category, kind) in new[]
            {
                // The glass of an IFC curtain wall comes as window / door panels, and a door fills its wall's gap
                // (without it the rooms either side are one)
                (BuiltInCategory.OST_Doors, ModelWallKind.Door), (BuiltInCategory.OST_Windows, ModelWallKind.Window),
                (BuiltInCategory.OST_Columns, ModelWallKind.Column), (BuiltInCategory.OST_StructuralColumns, ModelWallKind.Column)
            })
                foreach (Element e in Elements(doc, category))
                    Read(e, kind, (x, _) => kind != ModelWallKind.Column && x is FamilyInstance f ? RevitOpening(doc, f, kind, place) : Shape(doc, x, kind, place, null));

            if (!source.IsIfc) return;
            foreach (Element e in Elements(doc, BuiltInCategory.OST_GenericModel).Where(IsIfcWallProxy))
                Read(e, ModelWallKind.Wall, (x, cutM) => Shape(doc, x, ModelWallKind.Wall, place, cutM));
            // Curtain wall glass exported as IfcPlate comes in as Structural Framing (with the mullions, which
            // are left out) or as curtain panels
            foreach (Element e in Elements(doc, BuiltInCategory.OST_StructuralFraming).Where(x => IsIfcPlate(doc, x))
                .Concat(Elements(doc, BuiltInCategory.OST_CurtainWallPanels)))
                Read(e, ModelWallKind.Window, (x, _) => Shape(doc, x, ModelWallKind.Window, place, null));
        }

        /// <summary>Whether a model has any walls, asked of its first one only.</summary>
        public static bool HasWalls(Document doc)
        {
            using (var collector = new FilteredElementCollector(doc))
                return collector.OfCategory(BuiltInCategory.OST_Walls).WhereElementIsNotElementType().FirstElement() != null;
        }

        private static List<Element> Elements(Document doc, BuiltInCategory category)
        {
            using (var collector = new FilteredElementCollector(doc))
                return collector.OfCategory(category).WhereElementIsNotElementType().ToList();
        }

        private static List<Element> Elements(Document doc, Type type)
        {
            using (var collector = new FilteredElementCollector(doc))
                return collector.OfClass(type).ToList();
        }

        /// <summary>
        /// Whether it stands on this storey, and where it is cut (<see cref="FloorCut.At"/>), from its box: the other floors'
        /// shapes are never read.
        /// </summary>
        private bool Stands(Element e, ModelWallKind kind, Transform place, WallSource source, out double? cutM)
        {
            cutM = null;
            BoundingBoxXYZ box = e.get_BoundingBox(null);
            if (box == null) return false;   // nothing modelled (the parent of an IFC curtain wall)
            if (Floor == null) return true;
            HeightOf(box, place, out double baseM, out double topM);
            FloorPlace? at = Floor.At(baseM, topM, kind == ModelWallKind.Window);
            if (at == null) { source.OtherLevel++; return false; }
            cutM = at.Value.CutM;
            return true;
        }

        private static void HeightOf(BoundingBoxXYZ box, Transform place, out double baseM, out double topM)
        {
            Transform t = place.Multiply(box.Transform);
            var z = new List<double>();
            foreach (double x in new[] { box.Min.X, box.Max.X })
                foreach (double y in new[] { box.Min.Y, box.Max.Y })
                    foreach (double h in new[] { box.Min.Z, box.Max.Z })
                        z.Add(t.OfPoint(new XYZ(x, y, h)).Z);
            baseM = UnitConversion.FtToM(z.Min());
            topM = UnitConversion.FtToM(z.Max());
        }

        /// <summary>Whether it stands in <paramref name="phase"/>: not demolished, not of a later phase, not in a secondary design option.</summary>
        private static bool Exists(Element e, ElementId phase, WallSource source)
        {
            bool exists = e.DesignOption?.IsPrimary != false;
            if (exists && phase != null && e.HasPhases())
            {
                ElementOnPhaseStatus status = e.GetPhaseStatus(phase);
                exists = status != ElementOnPhaseStatus.Demolished && status != ElementOnPhaseStatus.Past &&
                         status != ElementOnPhaseStatus.Future && status != ElementOnPhaseStatus.Temporary;
            }
            if (!exists) source.OtherPhase++;
            return exists;
        }

        // ---- Revit's own walls and doors ----

        private ModelWall RevitWall(Document doc, Wall wall, Transform place, double? cutM)
        {
            bool curtain = wall.WallType?.Kind == WallKind.Curtain;
            Curve line = (wall.Location as LocationCurve)?.Curve;
            if (line == null)
                return curtain ? null : Shape(doc, wall, ModelWallKind.Wall, place, cutM, wall.WallType?.Name);

            var w = new ModelWall
            {
                GroupName = wall.WallType?.Name ?? wall.Name,
                IsGlazed = curtain,
                ThicknessM = UnitConversion.FtToM(wall.Width),
                Centerline = line.Tessellate().Select(p => Plan(place.OfPoint(p))).ToList(),
                AcousticRating = Rating(doc, wall)
            };
            HeightOf(wall.get_BoundingBox(null), place, out double baseM, out double topM);
            w.BaseZ = baseM;
            w.TopZ = topM;
            AddMaterials(doc, wall, w);
            // A curtain wall's own geometry is its grid
            if (!curtain) w.Section = Geometry(wall, ViewDetailLevel.Coarse, place, cutM).Section;
            return w;
        }

        /// <summary>
        /// A door or window along the wall it stands in: across the opening as wide as its family says (a leaf modelled
        /// open, a handle or a sill would make its shape wider or turn it).
        /// </summary>
        private ModelWall RevitOpening(Document doc, FamilyInstance fi, ModelWallKind kind, Transform place)
        {
            // Coarse is enough for its place and size, but some families show nothing at it
            ShapeGeometry shape = Geometry(fi, ViewDetailLevel.Coarse, place, null);
            if (shape.Points.Count < 3) shape = Geometry(fi, ViewDetailLevel.Fine, place, null);
            if (shape.Points.Count < 3) return null;
            string mark = doc.GetElement(fi.GetTypeId())?.get_Parameter(BuiltInParameter.ALL_MODEL_TYPE_MARK)?.AsString() ?? "";
            var w = new ModelWall
            {
                GroupName = ModelWallBuilder.OpeningGroupName(kind, mark.Length > 0 && char.IsLetter(mark.Trim()[0]) ? mark : fi.Symbol?.Name ?? ""),
                Hint = ((fi.Symbol?.FamilyName ?? "") + " " + (fi.Symbol?.Name ?? "")).Trim(),
                Points = shape.Points, BaseZ = shape.MinZ, TopZ = shape.MaxZ,
                AcousticRating = Rating(doc, fi)
            };
            AddMaterials(doc, fi, w);

            XYZ hand = place.OfVector(fi.HandOrientation);
            Vec2 d = new Vec2(hand.X, hand.Y).Normalized();
            if (!(fi.Location is LocationPoint at) || d.LengthSquared < 0.5) return w;
            Vec2 origin = Plan(place.OfPoint(at.Point));
            double lo = shape.Points.Min(p => Vec2.Dot(d, p - origin)), hi = shape.Points.Max(p => Vec2.Dot(d, p - origin));
            double width = Width(fi, kind);
            if (width > 0.3 && width < hi - lo) { lo = Math.Max(lo, -width / 2); hi = Math.Min(hi, width / 2); }
            if (hi - lo < 0.1) return w;
            w.Centerline = new List<Vec2> { origin + d * lo, origin + d * hi };
            w.ThicknessM = fi.Host is Wall host && host.Width > 0 ? UnitConversion.FtToM(host.Width) : 0.1;
            return w;
        }

        private static double Width(FamilyInstance fi, ModelWallKind kind)
        {
            BuiltInParameter id = kind == ModelWallKind.Door ? BuiltInParameter.DOOR_WIDTH : BuiltInParameter.WINDOW_WIDTH;
            Parameter p = fi.get_Parameter(id) ?? fi.Symbol?.get_Parameter(id);
            return p != null && p.HasValue && p.StorageType == StorageType.Double ? UnitConversion.FtToM(p.AsDouble()) : 0;
        }

        // ---- Shapes: IFC elements (Revit rebuilds them as DirectShapes), in-place walls, columns ----

        private ModelWall Shape(Document doc, Element e, ModelWallKind kind, Transform place, double? cutM, string name = null)
        {
            bool isIfc = e is DirectShape;
            ShapeGeometry shape = Geometry(e, ViewDetailLevel.Fine, place, cutM);
            if (shape.Points.Count < 3) return null;
            if (name == null)
            {
                string mark = ParamString(e, "IfcName");
                name = kind == ModelWallKind.Door || kind == ModelWallKind.Window ? ModelWallBuilder.OpeningGroupName(kind, mark.Length > 0 ? mark : e.Name)
                    : isIfc ? IfcGroupName(doc, e)
                    : doc.GetElement(e.GetTypeId())?.Name ?? e.Name;
            }
            var w = new ModelWall
            {
                IfcGuid = IfcGuid(e), GroupName = name, AcousticRating = Rating(doc, e),
                Points = shape.Points, BaseZ = shape.MinZ, TopZ = shape.MaxZ, Section = shape.Section
            };
            if (kind == ModelWallKind.Wall) w.Outlines = shape.Outlines();
            AddMaterials(doc, e, w);
            return w;
        }

        private static void AddMaterials(Document doc, Element e, ModelWall w)
        {
            foreach (ElementId id in e.GetMaterialIds(false))
                if (doc.GetElement(id) is Material m && !w.Materials.Contains(m.Name)) w.Materials.Add(m.Name);
        }

        static readonly string[] IfcEntityParams = { "IfcExportAs", "Export to IFC As", "IfcEntity", "IFC Entity", "IfcType" };
        static readonly string[] ObjectTypeParams = { "IfcObjectType", "ObjectType", "Object Type" };

        /// <summary>An IfcPlate (a curtain wall panel), by its IFC entity or its type name ("Distinct Panel …").</summary>
        private static bool IsIfcPlate(Document linkDoc, Element elem)
        {
            foreach (string name in IfcEntityParams)
            {
                string v = ParamString(elem, name);
                if (v.StartsWith("IfcPlate", StringComparison.OrdinalIgnoreCase)) return true;
                if (v.StartsWith("IfcMember", StringComparison.OrdinalIgnoreCase)) return false;
            }
            string type = linkDoc.GetElement(elem.GetTypeId())?.Name ?? "";
            return type.IndexOf("panel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   type.IndexOf("plate", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>A generic model exported as IfcWall*, or whose IFC object type names a wall (IfcBuildingElementProxy).</summary>
        private static bool IsIfcWallProxy(Element elem)
        {
            foreach (string name in IfcEntityParams)
            {
                string v = ParamString(elem, name);
                if (v.StartsWith("IfcWall", StringComparison.OrdinalIgnoreCase) ||
                    v.StartsWith("IfcCurtainWall", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            foreach (string name in ObjectTypeParams)
                if (WallTypeEstimator.NamesAWall(ParamString(elem, name))) return true;
            return false;
        }

        private static string IfcGuid(Element elem)
        {
            string guid = "";
            try { guid = elem.get_Parameter(BuiltInParameter.IFC_GUID)?.AsString() ?? ""; } catch { }
            return guid.Length > 0 ? guid : ParamString(elem, "IfcGUID");
        }

        /// <summary>The walls-table row name: the IFC type, else object type, else the IFC name without its id.</summary>
        internal static string IfcGroupName(Document linkDoc, Element elem)
        {
            string typeName = linkDoc.GetElement(elem.GetTypeId())?.Name ?? "";
            if (typeName.Length > 0 && !typeName.StartsWith("Ifc", StringComparison.OrdinalIgnoreCase)) return typeName;
            foreach (string name in ObjectTypeParams)
            {
                string v = ParamString(elem, name);
                if (v.Length > 0) return v;
            }
            string ifcName = ParamString(elem, "IfcName");
            if (ifcName.Length == 0) ifcName = elem.Name ?? "";
            // Revit-exported IFC names end with the element id: "Basic Wall:Generic - 200mm:123456"
            int colon = ifcName.LastIndexOf(':');
            if (colon > 0 && ifcName.Substring(colon + 1).All(char.IsDigit)) ifcName = ifcName.Substring(0, colon);
            return ifcName.Length > 0 ? ifcName : (elem.Category?.Name ?? "Wall");
        }

        internal static string ParamString(Element elem, string name)
        {
            Parameter p = elem?.LookupParameter(name);
            if (p == null || !p.HasValue) return "";
            return (p.StorageType == StorageType.String ? p.AsString() : p.AsValueString()) ?? "";
        }

        // A type's parameters are the same for all its elements
        private readonly Dictionary<(Document, ElementId), string> _typeRating = new Dictionary<(Document, ElementId), string>();

        /// <summary>The sound insulation stated in the model, on the element ("AcousticRating(Pset_WallCommon)") or its type.</summary>
        private string Rating(Document doc, Element e)
        {
            string own = RatingOn(e);
            if (own != null) return own;
            ElementId type = e.GetTypeId();
            if (!_typeRating.TryGetValue((doc, type), out string rating))
                _typeRating[(doc, type)] = rating = RatingOn(doc.GetElement(type));
            return rating;
        }

        private static string RatingOn(Element e)
        {
            if (e == null) return null;
            foreach (Parameter p in e.Parameters)
            {
                if (p?.Definition == null || !p.HasValue || !WallTypeEstimator.NamesARating(p.Definition.Name)) continue;
                string v = p.StorageType == StorageType.String ? p.AsString() : p.AsValueString();
                if (WallTypeEstimator.TryParseRating(v, out _)) return v.Trim();
            }
            return null;
        }

        // ---- Geometry ----

        private static Vec2 Plan(XYZ p) => new Vec2(UnitConversion.FtToM(p.X), UnitConversion.FtToM(p.Y));

        private static ShapeGeometry Geometry(Element e, ViewDetailLevel detail, Transform place, double? cutM)
        {
            var shape = new ShapeGeometry(cutM);
            GeometryElement ge = e.get_Geometry(new Options { ComputeReferences = false, DetailLevel = detail });
            if (ge != null) shape.Add(ge, place);
            return shape;
        }

        /// <summary>Plan geometry of one element: vertices, its top faces per solid / mesh, and its section at the cut.</summary>
        private class ShapeGeometry
        {
            private readonly double? _cutM;

            public ShapeGeometry(double? cutM) { _cutM = cutM; }

            public readonly List<Vec2> Points = new List<Vec2>();
            public double MinZ = double.MaxValue, MaxZ = double.MinValue;
            /// <summary>Per solid or mesh; null when no cut was asked for or there is no solid.</summary>
            public List<List<SectionEdge>> Section;
            // Per solid or mesh: upward faces (height, outline) and upward triangles (height, triangle)
            private readonly List<List<(double Z, List<Vec2> Loop)>> _solidTops = new List<List<(double, List<Vec2>)>>();
            private readonly List<List<(double Z, Vec2 A, Vec2 B, Vec2 C)>> _meshTops = new List<List<(double, Vec2, Vec2, Vec2)>>();

            private void Add(XYZ p)
            {
                Points.Add(Plan(p));
                double z = UnitConversion.FtToM(p.Z);
                MinZ = Math.Min(MinZ, z);
                MaxZ = Math.Max(MaxZ, z);
            }

            /// <summary>
            /// Every upward face of each solid, and of each mesh per height, as outlines: a stepped or partly sloped
            /// top has faces at several heights, and only all of them cover the wall's length. Overlaps (window
            /// sills under the top) are merged by <see cref="ModelWallBuilder"/>.
            /// </summary>
            public List<List<Vec2>> Outlines()
            {
                var result = new List<List<Vec2>>();
                foreach (var tops in _solidTops)
                    result.AddRange(tops.Select(t => t.Loop));
                foreach (var tris in _meshTops.Where(t => t.Count > 0))
                    foreach (var level in tris.GroupBy(t => Math.Round(t.Z, 2)))
                    {
                        List<Vec2> loop = WallFootprint.OutlineFromTriangles(level.Select(t => (t.A, t.B, t.C)));
                        if (loop.Count >= 3) result.Add(loop);
                    }
                return result;
            }

            public void Add(GeometryElement ge, Transform place)
            {
                foreach (GeometryObject obj in ge)
                {
                    if (obj is Solid solid && solid.Faces.Size > 0) Add(solid, place);
                    else if (obj is Mesh mesh) Add(mesh, place);
                    else if (obj is GeometryInstance gi)
                    {
                        GeometryElement inst = gi.GetInstanceGeometry(place);
                        if (inst != null) Add(inst, Transform.Identity);
                    }
                }
            }

            private void Add(Solid solid, Transform place)
            {
                var tops = new List<(double, List<Vec2>)>();
                var sides = new List<(Vec3, Vec3, Vec3)>();
                foreach (Face face in solid.Faces)
                {
                    foreach (EdgeArray loop in face.EdgeLoops)
                        foreach (Edge edge in loop)
                            foreach (XYZ p in edge.Tessellate()) Add(place.OfPoint(p));

                    double up = face is PlanarFace pf ? place.OfVector(pf.FaceNormal).Z : 0;
                    if (_cutM.HasValue && Math.Abs(up) < 0.999 && face.Triangulate(0.5) is Mesh m)
                        for (int i = 0; i < m.NumTriangles; i++)
                        {
                            MeshTriangle t = m.get_Triangle(i);
                            sides.Add((Point(place, t.get_Vertex(0)), Point(place, t.get_Vertex(1)), Point(place, t.get_Vertex(2))));
                        }

                    if (up < 0.99) continue;
                    List<Vec2> outer = null;
                    double outerArea = 0, z = 0;
                    foreach (CurveLoop cl in face.GetEdgesAsCurveLoops())
                    {
                        var pts = new List<Vec2>();
                        foreach (Curve c in cl)
                        {
                            IList<XYZ> tess = c.Tessellate();
                            for (int i = 0; i < tess.Count - 1; i++)
                            {
                                XYZ q = place.OfPoint(tess[i]);
                                pts.Add(Plan(q));
                                z = UnitConversion.FtToM(q.Z);
                            }
                        }
                        double area = Math.Abs(SignedArea(pts));
                        if (area > outerArea) { outerArea = area; outer = pts; }
                    }
                    if (outer != null && outer.Count >= 3) tops.Add((z, outer));
                }
                _solidTops.Add(tops);
                Cut(sides);
            }

            private void Add(Mesh mesh, Transform place)
            {
                var tops = new List<(double, Vec2, Vec2, Vec2)>();
                var all = new List<(Vec3 A, Vec3 B, Vec3 C)>();
                foreach (XYZ v in mesh.Vertices) Add(place.OfPoint(v));
                for (int i = 0; i < mesh.NumTriangles; i++)
                {
                    MeshTriangle t = mesh.get_Triangle(i);
                    XYZ a = place.OfPoint(t.get_Vertex(0)), b = place.OfPoint(t.get_Vertex(1)), c = place.OfPoint(t.get_Vertex(2));
                    all.Add((UnitConversion.XyzToVec3(a), UnitConversion.XyzToVec3(b), UnitConversion.XyzToVec3(c)));
                    XYZ n = (b - a).CrossProduct(c - a);
                    if (n.GetLength() < 1e-12 || Math.Abs(n.Normalize().Z) < 0.99) continue;
                    // Horizontal in either winding (meshes are not reliably oriented): the bottom gives the same
                    // plan outline as the top, and is merged with it
                    tops.Add((UnitConversion.FtToM((a.Z + b.Z + c.Z) / 3), Plan(a), Plan(b), Plan(c)));
                }
                _meshTops.Add(tops);
                Cut(all);
            }

            private void Cut(List<(Vec3 A, Vec3 B, Vec3 C)> triangles)
            {
                if (!(_cutM is double cut) || triangles.Count == 0) return;
                if (Section == null) Section = new List<List<SectionEdge>>();
                Section.Add(WallSection.Slice(triangles, cut));
            }

            private static Vec3 Point(Transform place, XYZ p) => UnitConversion.XyzToVec3(place.OfPoint(p));

            private static double SignedArea(List<Vec2> pts)
            {
                double a = 0;
                for (int i = 0; i < pts.Count; i++)
                {
                    Vec2 p = pts[i], q = pts[(i + 1) % pts.Count];
                    a += p.X * q.Y - q.X * p.Y;
                }
                return a / 2;
            }
        }
    }
}
