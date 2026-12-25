using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using SoundCalcs.Domain;
using SoundCalcs.IO;

namespace SoundCalcs.Revit
{
    /// <summary>What to place in the model.</summary>
    public class PlacementRequest
    {
        public List<SpeakerTypeGroup> Groups { get; set; } = new List<SpeakerTypeGroup>();
        public List<RoomPolygon> Rooms { get; set; } = new List<RoomPolygon>();

        /// <summary>The suggestion's type key → element id of the family type it becomes.</summary>
        public Dictionary<string, int> TypeIds { get; set; } = new Dictionary<string, int>();
        public bool InTiles { get; set; }
        public List<ShownTiles> ShownTiles { get; set; } = new List<ShownTiles>();

        /// <summary>Speakers of the open model that are deleted along with it.</summary>
        public List<int> Replaced { get; set; } = new List<int>();

        /// <summary>The instance parameter with the A/B line; empty = none.</summary>
        public string AbLineParameterName { get; set; } = "";
    }

    /// <summary>What was placed.</summary>
    public class PlacementResult
    {
        public PlacementPlan Plan { get; set; }

        /// <summary>The new speakers as the model has them.</summary>
        public List<SpeakerInstance> Placed { get; set; } = new List<SpeakerInstance>();

        /// <summary>The suggestion's type key → the key of the type placed.</summary>
        public Dictionary<string, string> PlacedAs { get; } = new Dictionary<string, string>();
        public List<int> Deleted { get; } = new List<int>();

        /// <summary>Speakers the suggestion's A/B line could not be written to.</summary>
        public int WithoutLine { get; set; }
    }

    /// <summary>Why speakers cannot be placed, in words for the user. The model is as it was.</summary>
    public class PlacingRefusedException : Exception
    {
        public PlacingRefusedException(string message) : base(message) { }
    }

    /// <summary>
    /// Places the speakers of a suggested layout in the open model as the family allows it: on a level, on the face of a ceiling or a
    /// wall (also of a linked model), or in a ceiling or a wall of the open model. All of them or none, in one transaction, so one Undo
    /// in Revit takes them back. Where each goes is decided in <see cref="SpeakerPlacement"/>. Call on the Revit API thread.
    /// </summary>
    public class SpeakerPlacer
    {
        private const int HostedInWall = 1, HostedInCeiling = 3;     // values of FAMILY_HOSTING_BEHAVIOR
        private const string NoPoint = "Revit gives no insertion point for this family, so SoundCalcs could not calculate with it.";

        private readonly Document _doc;
        private readonly View _like;

        /// <param name="like">The view whose phase the ceilings and walls are looked for in; may be null.</param>
        public SpeakerPlacer(Document doc, View like) { _doc = doc; _like = like; }

        // ---- The types ----

        /// <summary>The speaker types of the category that are loaded in the model, placed or not.</summary>
        public List<PlaceableType> Types(BuiltInCategory category, ICollection<string> knownFamilies)
        {
            var types = new List<PlaceableType>();
            using (var collector = new FilteredElementCollector(_doc))
                foreach (FamilySymbol symbol in collector.OfCategory(category).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>())
                {
                    if (symbol.Family == null || symbol.Family.IsInPlace) continue;
                    string ifcType = symbol.get_Parameter(BuiltInParameter.IFC_EXPORT_PREDEFINEDTYPE_TYPE)?.AsString();
                    if (!SpeakerFinder.IsSpeaker(symbol.Family.Name, symbol.Name, ifcType, knownFamilies)) continue;
                    types.Add(new PlaceableType
                    {
                        TypeId = RevitCompat.GetIdValue(symbol.Id), FamilyName = symbol.Family.Name, TypeName = symbol.Name,
                        FamilyData = SpeakerFamilyData.FromParameters(RevitDataCollector.ReadValues(symbol)), Problem = ProblemOf(symbol.Family)
                    });
                }
            return types.OrderBy(t => t.TypeKey, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private static string ProblemOf(Family family)
        {
            switch (family.FamilyPlacementType)
            {
                case FamilyPlacementType.OneLevelBased:
                case FamilyPlacementType.WorkPlaneBased:
                    return null;
                case FamilyPlacementType.OneLevelBasedHosted when Hosting(family) == HostedInWall || Hosting(family) == HostedInCeiling:
                    return null;
                default:
                    return "A family of this kind cannot be placed from here. Use one that stands on a level or on a face.";
            }
        }

        private static int Hosting(Family family) => family.get_Parameter(BuiltInParameter.FAMILY_HOSTING_BEHAVIOR)?.AsInteger() ?? 0;

        // ---- Placing ----

        public PlacementResult Place(PlacementRequest wanted)
        {
            var result = new PlacementResult();
            InTransaction("SoundCalcs: Place speakers", tx =>
            {
                Dictionary<string, FamilySymbol> symbols = wanted.TypeIds.ToDictionary(t => t.Key, t => Symbol(t.Value));
                foreach (KeyValuePair<string, FamilySymbol> s in symbols) result.PlacedAs[s.Key] = $"{s.Value.Family.Name} : {s.Value.Name}";
                List<Level> levels;
                using (var collector = new FilteredElementCollector(_doc)) levels = collector.OfClass(typeof(Level)).Cast<Level>().ToList();
                if (levels.Count == 0) throw new PlacingRefusedException("The model has no level to place the speakers on.");

                var existing = symbols.ToDictionary(s => s.Key, s => InstancesOf(s.Value));
                using (var model = new PlacementModel(_doc, _like, wanted.Replaced))
                {
                    result.Plan = SpeakerPlacement.Plan(wanted.Groups.Where(g => symbols.ContainsKey(g.TypeKey)), wanted.Rooms, existing, wanted.InTiles, wanted.ShownTiles, model);
                    List<(PlacementSpot Spot, FamilyInstance Made)> made = Create(result.Plan, symbols, levels,
                        existing.Values.SelectMany(s => s).Concat(wanted.Groups.SelectMany(g => g.Instances)).Select(s => s.LevelName).ToList(), model);
                    foreach (var (spot, speaker) in made.Where(m => m.Spot.AbLine.Length > 0))
                    {
                        Parameter line = string.IsNullOrEmpty(wanted.AbLineParameterName) ? null : speaker.LookupParameter(wanted.AbLineParameterName);
                        if (line == null || line.IsReadOnly || line.StorageType != StorageType.String || !line.Set(spot.AbLine)) result.WithoutLine++;
                    }
                    model.RemoveView();
                    foreach (ElementId id in wanted.Replaced.Select(RevitCompat.ToElementId))
                        if (_doc.GetElement(id) is FamilyInstance) { _doc.Delete(id); result.Deleted.Add(RevitCompat.GetIdValue(id)); }
                    _doc.Regenerate();
                    result.Placed = new RevitDataCollector(_doc).CollectSpeakersById(made.Select(m => RevitCompat.GetIdValue(m.Made.Id)), wanted.AbLineParameterName);
                    if (result.Placed.Count != made.Count) throw new PlacingRefusedException(NoPoint);
                }
                Commit(tx);
            });
            return result;
        }

        /// <summary>Deletes placed speakers that are still in the model; returns how many.</summary>
        public int Remove(IEnumerable<int> ids)
        {
            int removed = 0;
            InTransaction("SoundCalcs: Remove placed speakers", tx =>
            {
                foreach (ElementId id in ids.Select(RevitCompat.ToElementId))
                    if (_doc.GetElement(id) is FamilyInstance) { _doc.Delete(id); removed++; }
                Commit(tx);
            });
            return removed;
        }

        private void InTransaction(string name, Action<Transaction> action)
        {
            if (_doc.IsReadOnly) throw new PlacingRefusedException("The model is read-only.");
            if (_doc.IsModifiable) throw new PlacingRefusedException("Revit is in the middle of a change. Finish it first.");
            using (var tx = new Transaction(_doc, name))
            {
                tx.Start();
                try { action(tx); }
                finally { if (tx.GetStatus() == TransactionStatus.Started) tx.RollBack(); }
            }
        }

        /// <summary>
        /// Commits without Revit's windows: its warnings (two devices at one place) are written to the log, an error (an element someone
        /// else is editing) takes everything back.
        /// </summary>
        private static void Commit(Transaction tx)
        {
            var failures = new QuietFailures();
            FailureHandlingOptions o = tx.GetFailureHandlingOptions();
            o.SetFailuresPreprocessor(failures);
            o.SetClearAfterRollback(true);
            tx.SetFailureHandlingOptions(o);
            if (tx.Commit() != TransactionStatus.Committed)
                throw new PlacingRefusedException(failures.Error ?? "Revit did not accept the change.");
        }

        private class QuietFailures : IFailuresPreprocessor
        {
            public string Error;

            public FailureProcessingResult PreprocessFailures(FailuresAccessor a)
            {
                foreach (FailureMessageAccessor f in a.GetFailureMessages())
                {
                    FileLogger.Log($"Placing speakers: Revit says ({f.GetSeverity()}) {f.GetDescriptionText()}");
                    if (f.GetSeverity() == FailureSeverity.Warning) a.DeleteWarning(f);
                    else Error = f.GetDescriptionText();
                }
                return Error == null ? FailureProcessingResult.Continue : FailureProcessingResult.ProceedWithRollBack;
            }
        }

        private FamilySymbol Symbol(int typeId)
        {
            if (!(_doc.GetElement(RevitCompat.ToElementId(typeId)) is FamilySymbol symbol))
                throw new PlacingRefusedException("The chosen speaker type is not in the model any more. Choose it again.");
            string problem = ProblemOf(symbol.Family);
            if (problem != null) throw new PlacingRefusedException(problem);
            if (!symbol.IsActive) symbol.Activate();
            return symbol;
        }

        private List<SpeakerInstance> InstancesOf(FamilySymbol symbol)
        {
            using (var collector = new FilteredElementCollector(_doc))
                return new RevitDataCollector(_doc).CollectSpeakersById(
                    collector.WherePasses(new FamilyInstanceFilter(_doc, symbol.Id)).ToElementIds().Take(40).Select(RevitCompat.GetIdValue).ToList());
        }

        private List<(PlacementSpot Spot, FamilyInstance Made)> Create(PlacementPlan plan, Dictionary<string, FamilySymbol> symbols, List<Level> levels,
            List<string> usedLevels, PlacementModel model)
        {
            var elevations = levels.Select(l => (l.Name, UnitConversion.FtToM(l.ProjectElevation))).ToList();
            var made = new List<(PlacementSpot Spot, FamilyInstance Made)>();
            foreach (PlacementSpot spot in plan.Spots)
                made.Add((spot, Create(spot, symbols[spot.SuggestedKey], levels[SpeakerPlacement.LevelFor(spot, elevations, usedLevels)], model)));
            _doc.Regenerate();

            // Where the family came to stand and which way it looks is read back and put right
            foreach (var (spot, f) in made.Where(m => !m.Spot.OnWall && StandsOnTop(m.Made))) f.IsWorkPlaneFlipped = !f.IsWorkPlaneFlipped;
            _doc.Regenerate();
            var bodies = new Dictionary<int, (double Direction, double Behind)?>();
            foreach (var (spot, f) in made)
            {
                if (f.Symbol.Family.FamilyPlacementType != FamilyPlacementType.OneLevelBased) { ToHeight(f, spot); continue; }
                XYZ at = PointOf(f), to = UnitConversion.Vec3ToXyz(spot.Position);
                double turn = spot.TurnDeg;
                if (spot.OnWall)
                {
                    int type = RevitCompat.GetIdValue(f.Symbol.Id);
                    if (!bodies.TryGetValue(type, out var body)) bodies[type] = body = BodyOf(f);
                    double into = SpeakerAim.HorizontalAngleDeg(spot.Facing) ?? 0;
                    turn = body == null ? 0 : SpeakerAim.Normalize(into - body.Value.Direction);
                    to += UnitConversion.Vec3ToXyz(spot.Facing * (body?.Behind ?? 0));
                }
                if (to.DistanceTo(at) > 1e-4) ElementTransformUtils.MoveElement(_doc, f.Id, to - at);
                if (Math.Abs(turn) < 0.01) continue;
                using (Line axis = Line.CreateBound(to, to + XYZ.BasisZ)) ElementTransformUtils.RotateElement(_doc, f.Id, axis, turn * Math.PI / 180);
            }
            _doc.Regenerate();

            // A family drawn with its front the other way than Revit takes it for: the calculation needs the way it really looks
            foreach (var (spot, f) in made.Where(m => m.Spot.OnWall))
            {
                double into = SpeakerAim.HorizontalAngleDeg(spot.Facing) ?? 0;
                double? now = SpeakerRotationStorage.ModelAimDeg(f);
                if (now == null || Math.Abs(SpeakerAim.Normalize(into - now.Value)) > 0.5) SpeakerRotationStorage.Set(f, into);
            }
            return made;
        }

        private FamilyInstance Create(PlacementSpot spot, FamilySymbol symbol, Level level, PlacementModel model)
        {
            XYZ at = UnitConversion.Vec3ToXyz(spot.Position);
            if (symbol.Family.FamilyPlacementType == FamilyPlacementType.OneLevelBased)
                return _doc.Create.NewFamilyInstance(new XYZ(at.X, at.Y, at.Z - level.ProjectElevation), symbol, level, StructuralType.NonStructural);

            Reference face = model.Face(spot, out XYZ point);
            if (face == null)
                throw new PlacingRefusedException($"'{symbol.Family.Name}' is placed on a {(spot.OnWall ? "wall" : "ceiling")}, and the model has none where a speaker goes" +
                    FormattableString.Invariant($" ({spot.Position.X:0.0}, {spot.Position.Y:0.0} m)") + ". Choose a family that stands on a level.");
            if (symbol.Family.FamilyPlacementType == FamilyPlacementType.OneLevelBasedHosted)
            {
                if ((Hosting(symbol.Family) == HostedInWall) != spot.OnWall)
                    throw new PlacingRefusedException($"'{symbol.Family.Name}' goes into a {(spot.OnWall ? "ceiling" : "wall")}, but this layout is on the {(spot.OnWall ? "walls" : "ceiling")}. Choose another family.");
                if (face.LinkedElementId != ElementId.InvalidElementId)
                    throw new PlacingRefusedException($"'{symbol.Family.Name}' needs a {(spot.OnWall ? "wall" : "ceiling")} of the open model, and here it is in a linked one. Choose a family that stands on a level or on a face.");
                return _doc.Create.NewFamilyInstance(point, symbol, _doc.GetElement(face.ElementId), level, StructuralType.NonStructural);
            }

            double turn = spot.TurnDeg * Math.PI / 180;
            // On a wall the family's own up is up: its first axis runs along the wall
            XYZ x = spot.OnWall ? XYZ.BasisZ.CrossProduct(new XYZ(spot.Facing.X, spot.Facing.Y, 0)).Normalize() : new XYZ(Math.Cos(turn), Math.Sin(turn), 0);
            FamilyInstance made = OnFace(face, point, x, symbol);
            Parameter schedule = made.get_Parameter(BuiltInParameter.INSTANCE_SCHEDULE_ONLY_LEVEL_PARAM);
            if (schedule != null && !schedule.IsReadOnly) schedule.Set(level.Id);
            return made;
        }

        private FamilyInstance OnFace(Reference face, XYZ point, XYZ x, FamilySymbol symbol)
        {
            try { return _doc.Create.NewFamilyInstance(face, point, x, symbol); }
            catch (Autodesk.Revit.Exceptions.ApplicationException) when (_doc.GetElement(face.ElementId) is RevitLinkInstance)
            {
                // Some links take only a reference made from the link's own face
                return _doc.Create.NewFamilyInstance(face.CreateReferenceInLink().CreateLinkReference((RevitLinkInstance)_doc.GetElement(face.ElementId)), point, x, symbol);
            }
        }

        /// <summary>
        /// Whether a speaker put on a ceiling's face looks up from it. The face of a ceiling without a thickness ("Basic Ceiling") looks
        /// up also when it is found from below. A family that stays vertical on any face hangs down as it is.
        /// </summary>
        private static bool StandsOnTop(FamilyInstance f) =>
            f.Symbol.Family.FamilyPlacementType == FamilyPlacementType.WorkPlaneBased && f.CanFlipWorkPlane && f.GetTransform().BasisZ.Z > 0.5 &&
            f.Symbol.Family.get_Parameter(BuiltInParameter.FAMILY_ALWAYS_VERTICAL)?.AsInteger() != 1;

        private static XYZ PointOf(FamilyInstance f) => (f.Location as LocationPoint)?.Point ?? throw new PlacingRefusedException(NoPoint);

        /// <summary>A speaker on a ceiling's face that hangs lower: the family's offset from the face.</summary>
        private void ToHeight(FamilyInstance f, PlacementSpot spot)
        {
            double lower = PointOf(f).Z - UnitConversion.MToFt(spot.Position.Z);
            if (spot.OnWall || Math.Abs(lower) < UnitConversion.MToFt(0.002)) return;
            Parameter offset = f.get_Parameter(BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM);
            if (offset == null || offset.IsReadOnly) return;
            double before = offset.AsDouble();
            foreach (double way in new[] { lower, -lower })
            {
                offset.Set(before + way);
                _doc.Regenerate();
                if (Math.Abs(PointOf(f).Z - UnitConversion.MToFt(spot.Position.Z)) < UnitConversion.MToFt(0.002)) return;
            }
            offset.Set(before);
        }

        /// <summary>
        /// Which way the family's body stands off its insertion point as it is drawn (else the way Revit says it faces), and how far it
        /// reaches back from the point.
        /// </summary>
        private (double Direction, double Behind)? BodyOf(FamilyInstance f)
        {
            XYZ at = PointOf(f);
            double? facing = SpeakerAim.HorizontalAngleDeg(UnitConversion.DirectionToVec3(f.FacingOrientation));
            var points = PlacementModel.SolidPoints(f).Select(p => UnitConversion.XyzToVec3(p - at)).ToList();
            if (points.Count == 0) return facing == null ? ((double, double)?)null : (facing.Value, 0);
            double x0 = points.Min(p => p.X), x1 = points.Max(p => p.X), y0 = points.Min(p => p.Y), y1 = points.Max(p => p.Y);
            double? body = SpeakerPlacement.BodyDirectionDeg(x0, x1, y0, y1) ?? facing;
            return body == null ? ((double, double)?)null : (body.Value, SpeakerPlacement.BehindM(x0, x1, y0, y1, body.Value));
        }
    }

    /// <summary>
    /// What <see cref="SpeakerPlacement"/> asks the model, answered with rays in a temporary 3D view and with the elements' boxes. Needs
    /// an open transaction; <see cref="RemoveView"/> before it is committed.
    /// </summary>
    internal sealed class PlacementModel : IPlacementModel, IDisposable
    {
        private const double WallWithinM = 0.5, BeforeWallM = 0.3;

        private static readonly HashSet<int> Ceilings = Ids(BuiltInCategory.OST_Ceilings, BuiltInCategory.OST_Floors, BuiltInCategory.OST_Roofs);
        private static readonly HashSet<int> Walls = Ids(BuiltInCategory.OST_Walls, BuiltInCategory.OST_CurtainWallPanels, BuiltInCategory.OST_Columns, BuiltInCategory.OST_StructuralColumns);

        // What takes a tile: things in or on the ceiling, and columns through it
        private static readonly BuiltInCategory[] TakesTile =
        {
            BuiltInCategory.OST_LightingFixtures, BuiltInCategory.OST_LightingDevices, BuiltInCategory.OST_DuctTerminal, BuiltInCategory.OST_Sprinklers,
            BuiltInCategory.OST_FireAlarmDevices, BuiltInCategory.OST_DataDevices, BuiltInCategory.OST_CommunicationDevices, BuiltInCategory.OST_SecurityDevices,
            BuiltInCategory.OST_TelephoneDevices, BuiltInCategory.OST_NurseCallDevices, BuiltInCategory.OST_ElectricalFixtures, BuiltInCategory.OST_ElectricalEquipment,
            BuiltInCategory.OST_MechanicalEquipment, BuiltInCategory.OST_SpecialityEquipment, BuiltInCategory.OST_Columns, BuiltInCategory.OST_StructuralColumns
        };

        private readonly Document _doc;
        private readonly HashSet<int> _ignored;
        private readonly View3D _view;
        private readonly ReferenceIntersector _rays;
        private readonly List<RevitLinkInstance> _links;
        private readonly Dictionary<string, TileGrid> _tiles = new Dictionary<string, TileGrid>();

        /// <param name="ignored">Elements of the open model that will be gone: they take no tile.</param>
        public PlacementModel(Document doc, View like, IEnumerable<int> ignored)
        {
            _doc = doc;
            _ignored = new HashSet<int>(ignored);
            _view = RevitDataCollector.TemporaryView3D(doc, Ceilings.Concat(Walls).ToList())
                ?? throw new PlacingRefusedException("The model has no 3D view type, which is needed to find the ceiling.");
            foreach (BuiltInParameter p in new[] { BuiltInParameter.VIEW_PHASE, BuiltInParameter.VIEW_PHASE_FILTER })
            {
                ElementId id = like?.get_Parameter(p)?.AsElementId();
                Parameter own = _view.get_Parameter(p);
                if (id != null && id != ElementId.InvalidElementId && own != null && !own.IsReadOnly) own.Set(id);
            }
            _doc.Regenerate();
            _rays = new ReferenceIntersector(_view) { TargetType = FindReferenceTarget.Face, FindReferencesInRevitLinks = true };
            using (var collector = new FilteredElementCollector(doc))
                _links = collector.OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>().Where(l => l.GetLinkDocument() != null).ToList();
        }

        public void RemoveView() => _doc.Delete(_view.Id);
        public void Dispose() => _rays.Dispose();

        private static HashSet<int> Ids(params BuiltInCategory[] categories) => new HashSet<int>(categories.Select(c => (int)c));

        /// <summary>
        /// The nearest face of these categories. Where the open model has the same one as a linked model, the open model's: only that can
        /// host a family.
        /// </summary>
        private ReferenceWithContext Nearest(XYZ from, XYZ direction, HashSet<int> categories, double atLeastFt, double atMostFt)
        {
            List<ReferenceWithContext> hits = _rays.Find(from, direction)
                .Where(h => h.Proximity >= atLeastFt && h.Proximity <= atMostFt && categories.Contains(RevitDataCollector.CategoryOf(_doc, h.GetReference())))
                .OrderBy(h => h.Proximity).ToList();
            return hits.FirstOrDefault(h => h.Proximity < hits[0].Proximity + UnitConversion.MToFt(0.001) && h.GetReference().LinkedElementId == ElementId.InvalidElementId)
                ?? hits.FirstOrDefault();
        }

        public CeilingAbove Above(Vec2 at, double fromM)
        {
            // The ray starts lower, so that a face exactly at the height asked for is found
            const double lowerM = 0.1;
            var origin = new XYZ(UnitConversion.MToFt(at.X), UnitConversion.MToFt(at.Y), UnitConversion.MToFt(fromM - lowerM));
            ReferenceWithContext hit = Nearest(origin, XYZ.BasisZ, Ceilings, UnitConversion.MToFt(lowerM), double.MaxValue);
            return hit == null ? null : new CeilingAbove { ElevationM = fromM - lowerM + UnitConversion.FtToM(hit.Proximity), Tiles = TilesOf(hit.GetReference()) };
        }

        /// <summary>The wall behind a spot or the ceiling over it, and the point on it. Null = none there.</summary>
        public Reference Face(PlacementSpot spot, out XYZ point)
        {
            Vec3 p = spot.Position;
            XYZ from, direction;
            ReferenceWithContext hit;
            if (spot.OnWall)
            {
                direction = new XYZ(-spot.Facing.X, -spot.Facing.Y, 0).Normalize();
                from = UnitConversion.Vec3ToXyz(p) - direction * UnitConversion.MToFt(BeforeWallM);
                hit = Nearest(from, direction, Walls, 0, UnitConversion.MToFt(BeforeWallM + WallWithinM));
            }
            else
            {
                direction = XYZ.BasisZ;
                from = UnitConversion.Vec3ToXyz(p) - direction * UnitConversion.MToFt(0.1);
                hit = Nearest(from, direction, Ceilings, 0, double.MaxValue);
            }
            point = hit == null ? null : from + direction * hit.Proximity;
            return hit?.GetReference();
        }

        public double? ToWall(Vec3 from, Vec2 direction)
        {
            var d = new XYZ(direction.X, direction.Y, 0);
            XYZ origin = UnitConversion.Vec3ToXyz(from) - d * UnitConversion.MToFt(BeforeWallM);
            ReferenceWithContext hit = Nearest(origin, d, Walls, 0, UnitConversion.MToFt(BeforeWallM + WallWithinM));
            return hit == null ? (double?)null : UnitConversion.FtToM(hit.Proximity) - BeforeWallM;
        }

        // ---- Tiles ----

        private TileGrid TilesOf(Reference hit)
        {
            Element ceiling = _doc.GetElement(hit.ElementId);
            Transform place = Transform.Identity;
            string key = hit.ElementId.ToString();
            if (ceiling is RevitLinkInstance link)
            {
                place = link.GetTotalTransform();
                ceiling = link.GetLinkDocument()?.GetElement(hit.LinkedElementId);
                key += "/" + hit.LinkedElementId;
            }
            if (!(ceiling is Ceiling c)) return null;
            if (_tiles.TryGetValue(key, out TileGrid known)) return known;
            TileGrid tiles = null;
            try { tiles = TileGrid.FromLines(GridLines(c).Select(l => (Plan(place.OfPoint(l.GetEndPoint(0))), Plan(place.OfPoint(l.GetEndPoint(1)))))); }
            catch (Exception ex) when (ex is MissingMethodException || ex is Autodesk.Revit.Exceptions.ApplicationException)
            {
                FileLogger.Log($"The tiles of ceiling {key} could not be read: {ex.Message}");
            }
            return _tiles[key] = tiles;
        }

        private static Vec2 Plan(XYZ p) => new Vec2(UnitConversion.FtToM(p.X), UnitConversion.FtToM(p.Y));

        /// <summary>The lines of the ceiling's pattern. Revit tells them since 2025.3; an earlier one throws when this is called, or has none.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<Curve> GridLines(Ceiling ceiling)
        {
#if NET48
            return new List<Curve>();
#else
            return ceiling.GetCeilingGridLines(false).Where(l => l is Line).ToList();
#endif
        }

        // ---- What is in the ceiling ----

        public IEnumerable<CeilingItem> InCeiling(Vec2 min, Vec2 max, double ceilingM)
        {
            const double underM = 0.05, overM = 0.02;
            var items = new List<CeilingItem>();
            var low = new XYZ(UnitConversion.MToFt(min.X), UnitConversion.MToFt(min.Y), UnitConversion.MToFt(ceilingM - underM));
            var high = new XYZ(UnitConversion.MToFt(max.X), UnitConversion.MToFt(max.Y), UnitConversion.MToFt(ceilingM + overM));
            void Read(Document doc, Transform place, ICollection<int> ignored)
            {
                List<XYZ> corners = Corners(low, high).Select(place.Inverse.OfPoint).ToList();
                var box = new Outline(new XYZ(corners.Min(p => p.X), corners.Min(p => p.Y), corners.Min(p => p.Z)),
                    new XYZ(corners.Max(p => p.X), corners.Max(p => p.Y), corners.Max(p => p.Z)));
                using (var collector = new FilteredElementCollector(doc))
                    foreach (Element e in collector.WhereElementIsNotElementType()
                        .WherePasses(new ElementMulticategoryFilter(TakesTile)).WherePasses(new BoundingBoxIntersectsFilter(box)))
                    {
                        if (ignored != null && ignored.Contains(RevitCompat.GetIdValue(e.Id))) continue;
                        // A family's box can hold more than its body (a luminaire's light, a detector's reach)
                        List<XYZ> points = SolidPoints(e).ToList();
                        if (points.Count == 0) continue;
                        points = points.Select(place.OfPoint).ToList();
                        if (points.Min(p => p.Z) > high.Z || points.Max(p => p.Z) < low.Z) continue;
                        items.Add(new CeilingItem
                        {
                            Min = new Vec2(UnitConversion.FtToM(points.Min(p => p.X)), UnitConversion.FtToM(points.Min(p => p.Y))),
                            Max = new Vec2(UnitConversion.FtToM(points.Max(p => p.X)), UnitConversion.FtToM(points.Max(p => p.Y)))
                        });
                    }
            }
            Read(_doc, Transform.Identity, _ignored);
            foreach (RevitLinkInstance link in _links) Read(link.GetLinkDocument(), link.GetTotalTransform(), null);
            return items;
        }

        private static IEnumerable<XYZ> Corners(XYZ a, XYZ b) =>
            from x in new[] { a.X, b.X } from y in new[] { a.Y, b.Y } from z in new[] { a.Z, b.Z } select new XYZ(x, y, z);

        /// <summary>Points on the edges of the element's solid bodies and meshes, in its model's coordinates.</summary>
        internal static IEnumerable<XYZ> SolidPoints(Element element)
        {
            GeometryElement geometry = element.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine });
            return geometry == null ? Enumerable.Empty<XYZ>() : Points(geometry);
        }

        private static IEnumerable<XYZ> Points(GeometryElement geometry)
        {
            foreach (GeometryObject o in geometry)
            {
                if (o is GeometryInstance instance)
                    foreach (XYZ p in Points(instance.GetInstanceGeometry())) yield return p;
                else if (o is Solid solid && solid.Faces.Size > 0)
                    foreach (Edge edge in solid.Edges)
                        foreach (XYZ p in edge.Tessellate()) yield return p;
                else if (o is Mesh mesh)
                    foreach (XYZ p in mesh.Vertices) yield return p;
            }
        }
    }
}
