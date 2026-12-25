using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using SoundCalcs.Domain;

namespace SoundCalcs.Revit
{
    /// <summary>
    /// Collects speakers, linked model info, rooms, and geometry from the Revit model.
    /// All methods must be called on the Revit API thread (inside ExternalEvent or command context).
    /// </summary>
    public class RevitDataCollector
    {
        private readonly Document _doc;

        public RevitDataCollector(Document doc)
        {
            _doc = doc;
        }

        // -----------------------------------------------------------------
        // Speakers
        // -----------------------------------------------------------------

        /// <summary>
        /// Read the given speakers from the host model as they are now: position, type, level, A/B line and
        /// the aim correction stored by the viewer. Ids that are deleted or not point-placed family instances
        /// are left out. When <paramref name="abLineParameterName"/> is non-empty, the value of that instance
        /// parameter is stored in <see cref="SpeakerInstance.AbLine"/>.
        /// </summary>
        public List<SpeakerInstance> CollectSpeakersById(IEnumerable<int> elementIds, string abLineParameterName = "")
        {
            var speakers = new List<SpeakerInstance>();

            List<Level> levels;
            using (var levelCollector = new FilteredElementCollector(_doc))
                levels = levelCollector.OfClass(typeof(Level)).Cast<Level>()
                    .OrderBy(l => l.ProjectElevation).ToList();

            foreach (int id in elementIds.Distinct())
            {
                FamilyInstance fi = _doc.GetElement(RevitCompat.ToElementId(id)) as FamilyInstance;
                if (fi == null) continue;
                SpeakerInstance speaker = ReadSpeaker(fi, levels, abLineParameterName);
                if (speaker != null) speakers.Add(speaker);
            }

            Debug.WriteLine($"[SoundCalcs] Read {speakers.Count} speakers by id");
            return speakers;
        }

        private SpeakerInstance ReadSpeaker(FamilyInstance fi, List<Level> levels, string abLineParameterName)
        {
            LocationPoint locPt = fi.Location as LocationPoint;
            if (locPt == null) return null;

            XYZ position = locPt.Point;
            Vec3 posM = UnitConversion.XyzToVec3(position);
            Vec3 facing = UnitConversion.DirectionToVec3(fi.FacingOrientation);

            // Determine level name and elevation. ProjectElevation is in the same
            // internal coordinates as the location point; Level.Elevation is relative
            // to the level type's Elevation Base (project base / survey point).
            // Face-hosted families (e.g. on a ceiling or a linked host) often have no
            // LevelId: use the reference-level parameter, else the level just below.
            Level level = ResolveLevel(fi, position.Z, levels);
            string levelName = level?.Name ?? "";
            double levelElevM = level != null ? UnitConversion.FtToM(level.ProjectElevation) : 0;

            string familyName = fi.Symbol?.Family?.Name ?? "Unknown";
            string typeName = fi.Symbol?.Name ?? "Unknown";

            // Read A/B line designation from the configured parameter, if any
            string abLine = "";
            if (!string.IsNullOrEmpty(abLineParameterName))
            {
                Parameter abParam = fi.LookupParameter(abLineParameterName);
                if (abParam != null)
                    abLine = abParam.AsString() ?? abParam.AsValueString() ?? "";
            }

            var speaker = new SpeakerInstance
            {
                ElementId = RevitCompat.GetIdValue(fi.Id),
                TypeKey = $"{familyName} : {typeName}",
                Position = posM,
                FacingDirection = facing,
                LevelName = levelName,
                LevelElevationM = levelElevM,
                ElevationFromLevelM = posM.Z - levelElevM,
                AbLine = abLine,
                ModelAimDeg = SpeakerAim.HorizontalAngleDeg(facing),
                FamilyData = SpeakerFamilyData.FromParameters(ReadValues(fi).Concat(ReadValues(fi.Symbol)))
            };

            // Turn by any aim correction the user made in the viewer
            if (SpeakerRotationStorage.TryReadOffset(fi, speaker.ModelAimDeg, out double offsetDeg))
            {
                speaker.AimOffsetDeg = offsetDeg;
                SpeakerAim.ApplyOffset(speaker);
            }
            return speaker;
        }

        /// <summary>
        /// Every speaker of the category in the host model (<see cref="SpeakerFinder.IsSpeaker"/> tells speakers from
        /// the category's other devices). <paramref name="otherDevices"/> counts the elements left out.
        /// </summary>
        public List<SpeakerInstance> FindSpeakers(BuiltInCategory category, ICollection<string> knownFamilies,
            string abLineParameterName, out int otherDevices)
        {
            otherDevices = 0;
            var isSpeaker = new Dictionary<int, bool>();
            var ids = new List<int>();
            using (var collector = new FilteredElementCollector(_doc))
            {
                foreach (FamilyInstance fi in collector.OfCategory(category).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
                {
                    if (fi.Symbol == null || (fi.DesignOption != null && !fi.DesignOption.IsPrimary)) continue;
                    // A part nested in another device is not a speaker of its own
                    if (fi.SuperComponent?.Category != null && fi.SuperComponent.Category.Id == fi.Category?.Id) continue;

                    int typeId = RevitCompat.GetIdValue(fi.Symbol.Id);
                    if (!isSpeaker.TryGetValue(typeId, out bool yes))
                    {
                        string ifcType = fi.Symbol.get_Parameter(BuiltInParameter.IFC_EXPORT_PREDEFINEDTYPE_TYPE)?.AsString();
                        isSpeaker[typeId] = yes = SpeakerFinder.IsSpeaker(fi.Symbol.Family?.Name, fi.Symbol.Name, ifcType, knownFamilies);
                    }
                    if (yes) ids.Add(RevitCompat.GetIdValue(fi.Id));
                    else otherDevices++;
                }
            }
            return CollectSpeakersById(ids, abLineParameterName);
        }

        /// <summary>
        /// The element's text and number parameters for <see cref="SpeakerFamilyData"/>: powers in W, angles in degrees,
        /// plain numbers as they are. Other quantities, Yes/No and empty parameters are left out.
        /// </summary>
        internal static List<FamilyParameterValue> ReadValues(Element elem)
        {
            var values = new List<FamilyParameterValue>();
            if (elem == null) return values;
            foreach (Parameter p in elem.Parameters)
            {
                if (p?.Definition == null || !p.HasValue) continue;
                var v = new FamilyParameterValue { Name = p.Definition.Name };
                if (p.StorageType == StorageType.String) v.Text = p.AsString();
                else if (p.StorageType == StorageType.Double)
                {
                    ForgeTypeId spec = p.Definition.GetDataType();
                    if (spec == SpecTypeId.Angle)
                        v.Number = UnitUtils.ConvertFromInternalUnits(p.AsDouble(), UnitTypeId.Degrees);
                    else if (spec == SpecTypeId.ElectricalPower || spec == SpecTypeId.Wattage || spec == SpecTypeId.ApparentPower)
                        v.Number = UnitUtils.ConvertFromInternalUnits(p.AsDouble(), UnitTypeId.Watts);
                    else if (spec == SpecTypeId.Number) v.Number = p.AsDouble();
                }
                else if (p.StorageType == StorageType.Integer && p.Definition.GetDataType() == SpecTypeId.Int.Integer)
                    v.Number = p.AsInteger();
                if (!string.IsNullOrEmpty(v.Text) || v.Number != null) values.Add(v);
            }
            return values;
        }

        /// <summary>
        /// The level a family instance belongs to: its LevelId, else its schedule /
        /// reference level parameter, else the highest level at or below its elevation.
        /// </summary>
        private Level ResolveLevel(FamilyInstance fi, double zFt, List<Level> levelsByElevation)
        {
            if (fi.LevelId != null && fi.LevelId != ElementId.InvalidElementId &&
                _doc.GetElement(fi.LevelId) is Level direct)
                return direct;

            foreach (BuiltInParameter bip in new[]
                     { BuiltInParameter.INSTANCE_SCHEDULE_ONLY_LEVEL_PARAM, BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM })
            {
                Parameter p = fi.get_Parameter(bip);
                ElementId id = p?.AsElementId();
                if (id != null && id != ElementId.InvalidElementId && _doc.GetElement(id) is Level fromParam)
                    return fromParam;
            }

            const double toleranceFt = 0.01;
            Level below = null;
            foreach (Level l in levelsByElevation)
            {
                if (l.ProjectElevation <= zFt + toleranceFt) below = l;
                else break;
            }
            return below ?? levelsByElevation.FirstOrDefault();
        }

        // -----------------------------------------------------------------
        // Boundary lines
        // -----------------------------------------------------------------

        /// <summary>
        /// Read the given detail / model lines as wall segments in meters, one group per line style.
        /// Ids that are deleted or not curve elements are left out of <paramref name="foundIds"/>.
        /// <paramref name="lineZ"/> is the elevation of the lines (0 when none were read).
        /// </summary>
        public List<WallLineGroup> ReadBoundaryLines(IEnumerable<int> elementIds, out List<int> foundIds, out double lineZ)
        {
            var groups = new Dictionary<string, WallLineGroup>();
            foundIds = new List<int>();
            lineZ = 0;

            foreach (int id in elementIds.Distinct())
            {
                CurveElement curveElem = _doc.GetElement(RevitCompat.ToElementId(id)) as CurveElement;
                Curve curve = curveElem?.GeometryCurve;
                if (curve == null) continue;
                foundIds.Add(id);

                string styleName = "Unknown";
                try
                {
                    if (curveElem.LineStyle is GraphicsStyle gs) styleName = gs.Name;
                }
                catch { }

                if (!groups.TryGetValue(styleName, out WallLineGroup grp))
                    groups[styleName] = grp = new WallLineGroup { LineStyleName = styleName, UserEdited = false, TypeGuessed = true };

                IList<XYZ> pts = curve.Tessellate();
                for (int i = 0; i < pts.Count - 1; i++)
                {
                    XYZ p0 = pts[i];
                    XYZ p1 = pts[i + 1];
                    lineZ = UnitConversion.FtToM(p0.Z);

                    var seg = new WallSegment2D
                    {
                        Start = new Vec2(UnitConversion.FtToM(p0.X), UnitConversion.FtToM(p0.Y)),
                        End = new Vec2(UnitConversion.FtToM(p1.X), UnitConversion.FtToM(p1.Y)),
                        BaseElevationM = lineZ,
                        HeightM = 3.0,
                        ThicknessM = 0.1
                    };
                    grp.Segments.Add(seg);
                    grp.SegmentCount++;
                    grp.TotalLengthM += seg.Length;
                }
            }

            return groups.Values.ToList();
        }

        // -----------------------------------------------------------------
        // Rooms
        // -----------------------------------------------------------------

        /// <summary>
        /// The Revit Room at a plan point (metres, host coordinates) at <paramref name="elevationM"/>: first the
        /// host model's, then the linked Revit models' in the order given. Its outline is the rooms' finish-face
        /// boundary in host coordinates, the largest loop the outline and the rest holes. Null when no placed,
        /// bounded room is there.
        /// </summary>
        public RoomSelection FindRevitRoomAt(Vec2 pointM, double elevationM, IEnumerable<int> linkInstanceIds)
        {
            XYZ p = new XYZ(UnitConversion.MToFt(pointM.X), UnitConversion.MToFt(pointM.Y), UnitConversion.MToFt(elevationM));

            RoomSelection found = RoomAt(_doc, Transform.Identity, p, 0);
            foreach (int linkInstanceId in linkInstanceIds)
            {
                if (found != null) break;
                RevitLinkInstance link = _doc.GetElement(RevitCompat.ToElementId(linkInstanceId)) as RevitLinkInstance;
                Document linkDoc = link?.GetLinkDocument();
                if (linkDoc == null) continue;
                Transform xform = link.GetTotalTransform();
                found = RoomAt(linkDoc, xform, xform.Inverse.OfPoint(p), linkInstanceId);
            }
            return found;
        }

        /// <summary>The Revit Room <paramref name="roomId"/> of the host (link 0) or a linked model, read again; null when gone.</summary>
        public RoomSelection ReadRevitRoom(int roomId, int linkInstanceId)
        {
            Document doc = _doc;
            Transform xform = Transform.Identity;
            if (linkInstanceId != 0)
            {
                RevitLinkInstance link = _doc.GetElement(RevitCompat.ToElementId(linkInstanceId)) as RevitLinkInstance;
                doc = link?.GetLinkDocument();
                if (doc == null) return null;
                xform = link.GetTotalTransform();
            }
            return ToSelection(doc.GetElement(RevitCompat.ToElementId(roomId)) as Room, xform, linkInstanceId);
        }

        private static readonly HashSet<int> CeilingCategories = new HashSet<int>
        {
            (int)BuiltInCategory.OST_Ceilings, (int)BuiltInCategory.OST_Floors, (int)BuiltInCategory.OST_Roofs
        };

        /// <summary>
        /// What is above each room and what it is made of: rays go up from points spread over the room and hit ceilings,
        /// floors and roofs of the host and of every loaded link (IFC links included). Also the Revit room at the room's middle. The rays
        /// need a 3D view; a temporary one is used and rolled back, because the user's views can hide categories or
        /// have a section box. Changes nothing in the model. Must run in an external event.
        /// </summary>
        public List<ModelRoomInfo> ReadRoomsFromModel(IList<RoomPolygon> rooms, IList<int> linkInstanceIds)
        {
            var result = rooms.Select(r => new ModelRoomInfo()).ToList();
            for (int i = 0; i < rooms.Count; i++) ReadRevitRoomInfo(rooms[i], linkInstanceIds, result[i]);

            // A model that can't be changed gets no temporary view: the Revit rooms are still read
            if (_doc.IsReadOnly) return result;
            using (var tx = new Transaction(_doc, "SoundCalcs: read ceilings"))
            {
                tx.Start();
                try
                {
                    View3D view = TemporaryView3D(_doc, CeilingCategories);
                    if (view != null)
                    {
                        _doc.Regenerate();
                        var filter = new ElementMulticategoryFilter(CeilingCategories.Select(c => (BuiltInCategory)c).ToList());
                        using (var intersector = new ReferenceIntersector(filter, FindReferenceTarget.All, view) { FindReferencesInRevitLinks = true })
                        {
                            var reader = new CeilingReader(_doc);
                            for (int i = 0; i < rooms.Count; i++) CastRays(intersector, reader, rooms[i], result[i]);
                        }
                    }
                }
                finally
                {
                    tx.RollBack();
                }
            }
            return result;
        }

        /// <summary>
        /// A 3D view for rays that shows only <paramref name="visible"/> (category ids), in the links too: the rays pass by every
        /// visible element, and the pipes and cables of a whole building take most of the time. The caller takes it back. Null when
        /// the model has no 3D view type.
        /// </summary>
        internal static View3D TemporaryView3D(Document doc, ICollection<int> visible)
        {
            ViewFamilyType type;
            using (var types = new FilteredElementCollector(doc))
                type = types.OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
                    .FirstOrDefault(t => t.ViewFamily == ViewFamily.ThreeDimensional);
            if (type == null) return null;
            View3D view = View3D.CreateIsometric(doc, type.Id);
            // The view type's default template could hide what the rays look for
            view.ViewTemplateId = ElementId.InvalidElementId;
            view.AreAnnotationCategoriesHidden = view.AreImportCategoriesHidden = view.AreAnalyticalModelCategoriesHidden = true;
            foreach (Category c in doc.Settings.Categories)
            {
                int id = RevitCompat.GetIdValue(c.Id);
                if (c.CategoryType == CategoryType.Model && !visible.Contains(id) && id != (int)BuiltInCategory.OST_RvtLinks &&
                    view.CanCategoryBeHidden(c.Id))
                    view.SetCategoryHidden(c.Id, true);
            }
            return view;
        }

        private static void CastRays(ReferenceIntersector intersector, CeilingReader reader, RoomPolygon room, ModelRoomInfo info)
        {
            const double startM = 1.0;   // above the floor's own surface and its finish
            // More in a large room: its ceiling can be made up of several kinds
            int rays = Math.Max(7, Math.Min(19, (int)(5 + room.EffectiveAreaM2 / 50)));
            foreach (Vec2 p in room.InteriorPoints(rays))
            {
                info.RayCount++;
                var origin = new XYZ(UnitConversion.MToFt(p.X), UnitConversion.MToFt(p.Y), UnitConversion.MToFt(room.FloorElevationM + startM));
                var met = new List<(double HeightM, int Category, Reference Reference)>();
                foreach (ReferenceWithContext hit in intersector.Find(origin, XYZ.BasisZ))
                {
                    double heightM = startM + UnitConversion.FtToM(hit.Proximity);
                    if (heightM < ModelRoomInfo.MinCeilingM) continue;
                    Reference reference = hit.GetReference();
                    Element e = reader.ElementOf(reference, out _);
                    int category = e?.Category == null ? 0 : RevitCompat.GetIdValue(e.Category.Id);
                    if (CeilingCategories.Contains(category)) met.Add((heightM, category, reference));
                }
                if (met.Count == 0) continue;
                // Only the lowest, and what lies at the same height, can count
                double nearest = met.Min(m => m.HeightM);
                info.Add(met.Where(m => m.HeightM <= nearest + ModelRoomInfo.SameCeilingM).OrderBy(m => m.HeightM)
                    .Select(m => reader.Read(m.Reference, m.HeightM, m.Category == (int)BuiltInCategory.OST_Ceilings)));
            }
        }

        /// <summary>Category of what a ray hit, also in a linked model; 0 = none.</summary>
        internal static int CategoryOf(Document doc, Reference reference)
        {
            Element e = doc.GetElement(reference.ElementId);
            if (e is RevitLinkInstance link) e = link.GetLinkDocument()?.GetElement(reference.LinkedElementId);
            return e?.Category == null ? 0 : RevitCompat.GetIdValue(e.Category.Id);
        }

        /// <summary>Name, area and height of the Revit room (host, then the given link) at the middle of <paramref name="room"/>.</summary>
        private void ReadRevitRoomInfo(RoomPolygon room, IList<int> linkInstanceIds, ModelRoomInfo info)
        {
            List<Vec2> middle = room.InteriorPoints(1);
            if (middle.Count == 0) return;
            // A Revit room on the higher part of a storey often starts at the storey's level all the same, and with
            // Revit's own height of 2.44 m it ends below a metre above the higher floor
            double raised = 0;
            RoomSelection found = FindRevitRoomAt(middle[0], room.FloorElevationM + 1.0, linkInstanceIds);
            if (found == null && room.RaisedM > 0)
            {
                raised = room.RaisedM;
                found = FindRevitRoomAt(middle[0], room.FloorElevationM - raised + 1.0, linkInstanceIds);
            }
            if (found?.Polygon == null) return;
            Document doc = found.LinkInstanceId == 0 ? _doc
                : (_doc.GetElement(RevitCompat.ToElementId(found.LinkInstanceId)) as RevitLinkInstance)?.GetLinkDocument();
            info.RevitRoomName = found.Name;
            info.RevitRoomAreaM2 = found.Polygon.Area;
            if (doc?.GetElement(RevitCompat.ToElementId(found.ElementId)) is Room r)
            {
                info.RevitRoomHeightM = UnitConversion.FtToM(r.UnboundedHeight) - raised;
                info.RevitRoomCeilingFinish = r.get_Parameter(BuiltInParameter.ROOM_FINISH_CEILING)?.AsString() ?? "";
            }
        }

        private static RoomSelection RoomAt(Document doc, Transform xform, XYZ p, int linkInstanceId)
        {
            Room room = null;
            try { room = doc.GetRoomAtPoint(p); }
            catch (Exception ex) { Debug.WriteLine($"[SoundCalcs] GetRoomAtPoint failed: {ex.Message}"); }
            return ToSelection(room, xform, linkInstanceId);
        }

        private static RoomSelection ToSelection(Room room, Transform xform, int linkInstanceId)
        {
            if (room == null || room.Location == null || room.Area <= 0) return null;

            IList<IList<BoundarySegment>> segments;
            try
            {
                segments = room.GetBoundarySegments(new SpatialElementBoundaryOptions
                {
                    SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish
                });
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[SoundCalcs] Boundary of room {room.Id} unreadable: {ex.Message}");
                return null;
            }
            if (segments == null || segments.Count == 0) return null;

            var loops = new List<List<Vec2>>();
            double floorM = double.NaN;
            foreach (IList<BoundarySegment> loop in segments)
            {
                var pts = new List<Vec2>();
                foreach (BoundarySegment seg in loop)
                {
                    Curve c = seg.GetCurve();
                    if (c == null) continue;
                    foreach (XYZ q in c.Tessellate())
                    {
                        XYZ t = xform.OfPoint(q);
                        if (double.IsNaN(floorM)) floorM = UnitConversion.FtToM(t.Z);
                        pts.Add(new Vec2(UnitConversion.FtToM(t.X), UnitConversion.FtToM(t.Y)));
                    }
                }
                loops.Add(pts);
            }

            string number = room.Number ?? "";
            string name = room.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? "";
            string label = (number + " " + name).Trim();
            RoomPolygon polygon = RoomSelection.PolygonFromLoops(loops, double.IsNaN(floorM) ? 0 : floorM,
                label.Length > 0 ? label : "Room");
            if (polygon == null) return null;

            return new RoomSelection
            {
                Name = polygon.Name,
                Source = RoomSelectionSource.RevitRoom,
                ElementId = RevitCompat.GetIdValue(room.Id),
                LinkInstanceId = linkInstanceId,
                Polygon = polygon
            };
        }

        // -----------------------------------------------------------------
        // Linked Models
        // -----------------------------------------------------------------

        /// <summary>
        /// Get all RevitLinkInstances in the host model.
        /// Returns (ElementId, display name, file path).
        /// </summary>
        public List<LinkSelection> GetAvailableLinks()
        {
            var links = new List<LinkSelection>();

            using (var collector = new FilteredElementCollector(_doc))
            {
                var linkInstances = collector
                    .OfClass(typeof(RevitLinkInstance))
                    .ToElements();

                foreach (Element elem in linkInstances)
                {
                    RevitLinkInstance linkInst = elem as RevitLinkInstance;
                    if (linkInst == null) continue;

                    RevitLinkType linkType = _doc.GetElement(linkInst.GetTypeId()) as RevitLinkType;
                    string name = linkType?.Name ?? linkInst.Name;

                    // Try to get file path from ExternalFileReference
                    string filePath = "";
                    if (linkType != null)
                    {
                        try
                        {
                            ExternalFileReference extRef = linkType.GetExternalFileReference();
                            if (extRef != null)
                            {
                                ModelPath modelPath = extRef.GetAbsolutePath();
                                if (modelPath != null)
                                    filePath = ModelPathUtils.ConvertModelPathToUserVisiblePath(modelPath);
                            }
                        }
                        catch { /* May not be available */ }
                    }

                    // An IFC link is a converted "<file>.ifc.RVT" copy; the original .ifc sits next to it
                    Document linkDoc = null;
                    try { linkDoc = linkInst.GetLinkDocument(); } catch { }
                    string linkDocPath = linkDoc?.PathName ?? "";
                    string ifcPath;
                    bool isIfc = LinkSelection.DetectIfc(filePath, out ifcPath) ||
                                 LinkSelection.DetectIfc(linkDocPath, out ifcPath) ||
                                 LinkSelection.DetectIfc(name, out _);

                    links.Add(new LinkSelection
                    {
                        LinkInstanceId = RevitCompat.GetIdValue(linkInst.Id),
                        LinkName = name,
                        FilePath = filePath,
                        IsIfc = isIfc,
                        IfcFilePath = ifcPath ?? "",
                        IsLoaded = linkDoc != null,
                        HasWalls = linkDoc != null && ModelWallReader.HasWalls(linkDoc)
                    });
                }
            }

            Debug.WriteLine($"[SoundCalcs] Found {links.Count} linked models");
            return links;
        }

        /// <summary>
        /// Parse a BuiltInCategory name string to the enum value.
        /// </summary>
        public static BuiltInCategory ParseCategory(string categoryName)
        {
            if (Enum.TryParse(categoryName, out BuiltInCategory cat))
                return cat;

            return BuiltInCategory.OST_DataDevices;
        }

        // -----------------------------------------------------------------
        // The floor a plan shows
        // -----------------------------------------------------------------

        /// <summary>
        /// The floor a plan view shows: its level (name, elevation in metres) and the absolute elevation of its
        /// view range's cut plane (metres). False for any other kind of view.
        /// </summary>
        public static bool TryGetPlanCut(View view, out string levelName, out double levelElevM, out double cutElevM)
        {
            levelName = null;
            levelElevM = cutElevM = 0;
            if (!(view is ViewPlan plan) || plan.GenLevel == null) return false;
            Level level = plan.GenLevel;
            levelName = level.Name;
            levelElevM = UnitConversion.FtToM(level.ProjectElevation);
            cutElevM = levelElevM + 1.2;
            try
            {
                PlanViewRange range = plan.GetViewRange();
                // The cut plane's offset is from its own level (usually the view's, but it can be set to another)
                Level cutLevel = plan.Document.GetElement(range.GetLevelId(PlanViewPlane.CutPlane)) as Level ?? level;
                cutElevM = UnitConversion.FtToM(cutLevel.ProjectElevation + range.GetOffset(PlanViewPlane.CutPlane));
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[SoundCalcs] View range of '{plan.Name}' unreadable: {ex.Message}");
            }
            return true;
        }
    }
}
