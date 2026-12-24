using System;
using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Domain.Ifc;

namespace SoundCalcs.Domain
{
    /// <summary>What became of a column: see <see cref="ModelWallBuilder.PlaceColumn"/>.</summary>
    public enum ColumnPlacement { Placed, InsideWall, TooSmall, Unusable }

    /// <summary>2D rotation then translation, file coordinates → host model.</summary>
    public class PlanTransform
    {
        public double AngleRad { get; set; }
        public Vec2 Offset { get; set; }

        public Vec2 Apply(Vec2 p)
        {
            double c = Math.Cos(AngleRad), s = Math.Sin(AngleRad);
            return new Vec2(c * p.X - s * p.Y + Offset.X, s * p.X + c * p.Y + Offset.Y);
        }

        public override string ToString() => $"rotate {AngleRad * 180 / Math.PI:F2}°, move ({Offset.X:F3}, {Offset.Y:F3}) m";
    }

    /// <summary>
    /// Turns the walls read from the models (the open one, linked Revit models, linked IFCs) into the wall lines of the
    /// acoustic model. A Revit wall brings its centerline and thickness. An IFC wall's shape gives them
    /// (<see cref="WallFootprint"/>); when the original file is available its walls are matched by GUID and their exact axis
    /// and layer thickness used, placed by fitting the file onto the link. The section at the plan's cut height then shows
    /// where each wall's body really is and where it is open (<see cref="WallSection"/>), and walls that several models have
    /// are kept once (<see cref="WallMerge"/>).
    /// </summary>
    public static class ModelWallBuilder
    {
        /// <summary>Ends the row names of IFC links' walls: saved settings are found again by it.</summary>
        public const string GroupSuffix = " (IFC)";

        /// <summary>
        /// Added to a wall type's name for its low walls when it has walls of full height too: they are a row of their own,
        /// because a row has one height.
        /// </summary>
        public const string LowSuffix = ", low";

        /// <summary>The row of openings with no door or window in them.</summary>
        public const string EmptyOpeningGroup = "Opening (no door)";

        /// <summary>The walls of one IFC link.</summary>
        public static ModelWallBuildResult Build(IEnumerable<ModelWall> linkWalls, ModelWallBuildOptions options = null) =>
            Build(new[] { new WallSource { IsIfc = true, Walls = (linkWalls ?? Enumerable.Empty<ModelWall>()).ToList(), File = options?.File } }, options);

        /// <summary>The walls of every model in <paramref name="sources"/>, each wall once.</summary>
        public static ModelWallBuildResult Build(IEnumerable<WallSource> sources, ModelWallBuildOptions options = null)
        {
            options = options ?? new ModelWallBuildOptions();
            var result = new ModelWallBuildResult();
            var groups = new Dictionary<string, GroupAcc>();
            var walls = new List<PlacedWall>();
            var openings = new List<PlacedWall>();
            var columns = new List<PlacedWall>();
            var above = new List<PlacedWall>();
            List<WallSource> models = (sources ?? Enumerable.Empty<WallSource>()).ToList();
            result.Floor = options.Floor ?? (options.LevelElevationM is double level
                ? new FloorCut(level, level + options.ProbeHeightM, models.SelectMany(s => s.Walls)
                    .Where(w => w.Kind == ModelWallKind.Door).Select(w => (w.BaseZ, w.TopZ)))
                : null);
            foreach (WallSource source in models)
                ReadSource(source, result, options, groups, walls, openings, columns, above);

            // A low wall with glass or another wall on it closes the room all the same
            WallMerge.CloseLowWalls(walls, above.Concat(walls.Concat(openings).Where(w => w.IsHigher)).ToList());
            foreach (PlacedWall o in openings.Where(o => o.IsHigher && o.Wall.Kind == ModelWallKind.Window && WallMerge.IsOverLowerWall(o, walls)).ToList())
            {
                openings.Remove(o);
                o.Source.OtherLevel++;
            }

            SeparateLowWalls(walls, groups);
            foreach (PlacedWall w in walls.Where(w => !w.IsOpening).Concat(openings).Concat(columns))
            {
                groups[w.Group].Thickness.Add(w.Piece?.ThicknessM ?? 0.3);
                groups[w.Group].Height.Add(w.Encloses ? 0 : w.HeightM);
            }

            // The wall type of each row, guessed from all its walls: it decides which of two models' walls stays
            foreach (GroupAcc g in groups.Values) GuessType(g);
            foreach (PlacedWall w in walls.Where(w => !w.IsOpening)) w.Rating = groups[w.Group].Group.WallType.StcRating;

            walls = WallMerge.KeepOnce(walls);

            // A door or window in a wall replaces that stretch of it; the others (curtain panels, glazed
            // partitions) stand on their own
            openings = WallMerge.OpeningsOnce(openings);
            foreach (PlacedWall o in openings)
            {
                if (WallMerge.SetIntoWall(o, walls)) o.Source.OpeningsInWalls++;
                else o.Source.OpeningsFree++;
            }
            foreach (PlacedWall w in walls.Where(w => w.IsOpening)) w.Source.EmptyOpenings++;

            // Close the corners and T junctions between all walls, and the steps between two models' walls
            var all = walls.Concat(openings).ToList();
            WallFootprint.JoinEnds(all.Select(w => w.Piece).ToList());
            all.AddRange(WallMerge.Ties(all));
            all.AddRange(WallMerge.CloseTouching(all));

            // Columns: their plan outline, unless they stand inside a wall (the wall already blocks there) or in
            // another column (the core of a clad one, or the same one in another model)
            var allPieces = all.Where(w => !w.IsOpening).Select(w => w.Piece).ToList();
            var outlines = new List<(List<Vec2> Outline, int Source)>();
            foreach (PlacedWall c in columns.Select(c => (Column: c, Size: PlanArea(c.Wall.Points))).OrderByDescending(c => Math.Round(c.Size, 3)).Select(c => c.Column))
            {
                List<WallPiece> pieces = PlaceColumn(c.Wall.Points, allPieces, out ColumnPlacement how);
                if (how == ColumnPlacement.Placed)
                {
                    List<Vec2> outline = ColumnOutline(c.Wall.Points);
                    var centre = new Vec2(outline.Average(v => v.X), outline.Average(v => v.Y));
                    int inside = outlines.FindIndex(o => new RoomPolygon { Vertices = o.Outline }.ContainsPoint(centre));
                    if (inside >= 0)
                    {
                        if (outlines[inside].Source != c.SourceIndex) c.Source.Duplicates++;
                        else c.Source.ColumnsInWalls++;
                        continue;
                    }
                    outlines.Add((outline, c.SourceIndex));
                    c.Source.Columns++;
                    all.AddRange(pieces.Select(c.With));
                }
                else if (how == ColumnPlacement.InsideWall) c.Source.ColumnsInWalls++;
                else if (how == ColumnPlacement.TooSmall) c.Source.ColumnsSmall++;
                else c.Source.Unusable++;
            }

            // One row per wall type
            foreach (PlacedWall w in all)
            {
                WallLineGroup g = w.IsOpening ? EmptyOpenings(groups) : groups[w.Group].Group;
                double height = w.HeightM;
                var seg = new WallSegment2D
                {
                    Start = w.Piece.Start,
                    End = w.Piece.End,
                    BaseElevationM = w.BaseM,
                    RaisedFloorM = w.IsHigher ? w.FloorM : (double?)null,
                    HeightM = height > 0.01 ? height : 3.0,
                    ThicknessM = w.Piece.ThicknessM
                };
                g.Segments.Add(seg);
                g.SegmentCount++;
                g.TotalLengthM += seg.Length;
                if (w.Source.Name.Length > 0 && !g.Models.Contains(w.Source.Name)) g.Models.Add(w.Source.Name);
            }
            result.Groups.AddRange(groups.Values.Select(g => g.Group).Where(g => g.SegmentCount > 0)
                .OrderBy(g => g.LineStyleName, StringComparer.Ordinal));
            return result;
        }

        private class GroupAcc
        {
            public ModelWallKind Kind;
            public bool IsGlazed;
            public WallLineGroup Group;
            public readonly List<double> Thickness = new List<double>();
            public readonly List<double> Height = new List<double>();
            public string Rating;
            public readonly List<string> Words = new List<string>();
        }

        private static WallLineGroup EmptyOpenings(Dictionary<string, GroupAcc> groups)
        {
            if (!groups.TryGetValue(EmptyOpeningGroup, out GroupAcc g))
                groups[EmptyOpeningGroup] = g = new GroupAcc { Group = new WallLineGroup { LineStyleName = EmptyOpeningGroup, WallType = WallTypeCatalog.FindByKey("open"), UserEdited = false, Models = new List<string>() } };
            return g.Group;
        }

        /// <summary>
        /// The walls, doors, windows and columns of one model that stand on the floor, as pieces, each in its walls-table row.
        /// </summary>
        private static void ReadSource(WallSource source, ModelWallBuildResult result, ModelWallBuildOptions options,
            Dictionary<string, GroupAcc> groups, List<PlacedWall> placedWalls, List<PlacedWall> placedOpenings, List<PlacedWall> placedColumns,
            List<PlacedWall> above)
        {
            var report = new WallSourceReport
            {
                Name = source.Name ?? "", LinkInstanceId = source.LinkInstanceId, IsIfc = source.IsIfc, IsLoaded = source.IsLoaded, IsAttached = source.IsAttached,
                OtherLevel = source.OtherLevel, OtherPhase = source.OtherPhase, Unusable = source.Unusable
            };
            int index = result.Sources.Count;
            result.Sources.Add(report);
            string suffix = source.IsIfc ? GroupSuffix : "";

            var standing = new List<ModelWall>();
            var places = new Dictionary<ModelWall, FloorPlace>();
            foreach (ModelWall w in source.Walls)
            {
                if (result.Floor != null)
                {
                    FloorPlace? at = result.Floor.At(w.BaseZ, w.TopZ, w.Kind == ModelWallKind.Window);
                    if (at == null || (at.Value.OnlyOnLowWall && w.Kind != ModelWallKind.Wall && w.Kind != ModelWallKind.Window)) { report.OtherLevel++; continue; }
                    places[w] = at.Value;
                }
                standing.Add(w);
            }
            bool OnTop(ModelWall w) => places.TryGetValue(w, out FloorPlace at) && at.OnlyOnLowWall;
            var walls = standing.Where(w => w.Kind == ModelWallKind.Wall).ToList();
            report.WallCount = walls.Count(w => !OnTop(w));
            report.OtherLevel += standing.Count(OnTop);

            PlacedWall AsPlaced(ModelWall w, WallPiece piece, string group)
            {
                bool known = places.TryGetValue(w, out FloorPlace at);
                double baseM = known ? Math.Max(w.BaseZ, at.FloorM) : w.BaseZ, height = Math.Max(0, w.TopZ - baseM);
                return new PlacedWall
                {
                    Wall = w, Source = report, SourceIndex = index, Group = group, Piece = piece, IsHigher = known && at.IsHigher,
                    FloorM = known ? at.FloorM : w.BaseZ, BaseM = baseM, HeightM = height, Encloses = height <= 0 || height >= JobInputBuilder.EnclosingHeightM
                };
            }

            PlacedWall Place(ModelWall w, IfcFileWall fw, string name, WallPiece piece)
            {
                if (!groups.TryGetValue(name, out GroupAcc g))
                    groups[name] = g = new GroupAcc { Kind = w.Kind, Group = new WallLineGroup { LineStyleName = name, UserEdited = false, Models = new List<string>() } };
                string rating = w.AcousticRating ?? fw?.AcousticRating;
                bool rated = WallTypeEstimator.TryParseRating(rating, out _);
                if (g.Rating == null && rated) g.Rating = rating;
                g.IsGlazed |= w.IsGlazed;
                foreach (string m in new[] { w.Hint ?? "" }.Concat(w.Materials).Concat(fw?.Materials ?? new List<string>()))
                    if (m.Length > 0 && !g.Words.Contains(m)) g.Words.Add(m);
                PlacedWall placed = AsPlaced(w, piece, name);
                placed.IsRated = rated;
                return placed;
            }

            // Doors and windows: the long axis of their plan footprint (a leaf, a glass pane, a frame)
            foreach (ModelWall o in standing.Where(w => w.Kind == ModelWallKind.Door || w.Kind == ModelWallKind.Window))
            {
                WallPiece p = o.Centerline.Count >= 2
                    ? new WallPiece { Start = o.Centerline[0], End = o.Centerline[o.Centerline.Count - 1], ThicknessM = o.ThicknessM }
                    : o.Points.Count >= 3 ? WallFootprint.FromPoints(o.Points) : null;
                if (p == null || p.Length < 0.1 || p.ThicknessM > WallFootprint.MaxThicknessM) { report.Unusable++; continue; }
                p.ThicknessM = Math.Max(p.ThicknessM, 0.02);
                if (OnTop(o)) { above.Add(AsPlaced(o, p, "")); continue; }
                string name = (string.IsNullOrWhiteSpace(o.GroupName) ? OpeningGroupName(o.Kind, "") : o.GroupName) + suffix;
                placedOpenings.Add(Place(o, null, name, p));
            }

            // Centerlines from the shapes, on the middle of the body the section shows
            var fromShape = new Dictionary<ModelWall, (List<WallPiece> Pieces, WallFootprintMethod Method)>();
            foreach (ModelWall w in walls) fromShape[w] = FromShape(w);
            foreach (ModelWall w in walls.Where(OnTop)) above.AddRange(fromShape[w].Pieces.Select(p => AsPlaced(w, p, "")));
            walls.RemoveAll(OnTop);

            // Centerlines from the file, fitted onto the shapes
            var fromFile = new Dictionary<ModelWall, (List<WallPiece> Pieces, IfcFileWall Wall)>();
            if (source.File != null) FitFile(walls, fromShape, source.File, options, report, fromFile);

            foreach (ModelWall w in walls)
            {
                List<WallPiece> pieces;
                IfcFileWall fw;
                if (fromFile.TryGetValue(w, out var f)) { pieces = f.Pieces; fw = f.Wall; report.FromFile++; }
                else
                {
                    fw = source.File?.Find(w.IfcGuid);
                    WallFootprintMethod method;
                    (pieces, method) = fromShape[w];
                    if (method == WallFootprintMethod.None) { report.Unusable++; continue; }
                    if (method == WallFootprintMethod.Centerline) report.FromCenterline++;
                    else if (method == WallFootprintMethod.Outline) report.FromOutline++;
                    else report.FromRectangle++;
                }
                string name = (string.IsNullOrWhiteSpace(w.GroupName) ? (fw?.TypeName ?? fw?.ObjectType ?? "Wall") : w.GroupName) + suffix;
                List<WallPiece> body = WithoutOpenings(pieces, w.Section, out List<WallPiece> open);
                foreach (WallPiece p in body) placedWalls.Add(Place(w, fw, name, p));
                foreach (WallPiece p in open)
                {
                    PlacedWall opening = AsPlaced(w, p, EmptyOpeningGroup);
                    opening.IsOpening = true;
                    opening.Encloses = false;
                    placedWalls.Add(opening);
                }
            }

            foreach (ModelWall c in standing.Where(w => w.Kind == ModelWallKind.Column))
                placedColumns.Add(Place(c, null, "Column " + (string.IsNullOrWhiteSpace(c.GroupName) ? "" : c.GroupName).Trim() + suffix, null));
        }

        /// <summary>Gives the low walls of a type that has walls of full height too a row of their own.</summary>
        private static void SeparateLowWalls(List<PlacedWall> walls, Dictionary<string, GroupAcc> groups)
        {
            foreach (var type in walls.Where(w => !w.IsOpening).GroupBy(w => w.Group).ToList())
            {
                List<PlacedWall> low = type.Where(w => !w.Encloses).ToList();
                if (low.Count == 0 || low.Count == type.Count()) continue;
                GroupAcc full = groups[type.Key];
                string name = type.Key.EndsWith(GroupSuffix, StringComparison.Ordinal)
                    ? type.Key.Substring(0, type.Key.Length - GroupSuffix.Length) + LowSuffix + GroupSuffix : type.Key + LowSuffix;
                var g = new GroupAcc
                {
                    Kind = full.Kind, IsGlazed = full.IsGlazed, Rating = full.Rating,
                    Group = new WallLineGroup { LineStyleName = name, UserEdited = false, Models = new List<string>() }
                };
                g.Words.AddRange(full.Words);
                groups[name] = g;
                foreach (PlacedWall w in low) w.Group = name;
            }
        }

        /// <summary>First guess of a row's wall type and height, from everything in it.</summary>
        private static void GuessType(GroupAcc g)
        {
            g.Group.TypeGuessed = false;   // what a door, a window or a column is comes from the model
            double thickness = WallSection.Median(g.Thickness);
            // A wall measured implausibly thin (a layer of it, an unreadable shape): the type name's thickness
            if (g.Kind == ModelWallKind.Wall && thickness < 0.08 &&
                WallTypeEstimator.NominalThicknessM(g.Group.LineStyleName) is double nominal)
                thickness = nominal;
            // Insulation layers say nothing about what the wall is ("Insulation - Fiberglass" is no glass wall)
            string names = g.Group.LineStyleName + " " + string.Join(" ", g.Words.Where(m => !WallTypeEstimator.IsInsulation(m)));
            if (g.Kind == ModelWallKind.Column)
            {
                // Solid (concrete, steel): rated as a thick wall of its material
                g.Group.WallType = WallTypeEstimator.Estimate(names, 0.3, g.Rating);
                g.Group.HeightM = 0;
                g.Group.IsObstacle = true;
            }
            else if (g.Kind == ModelWallKind.Wall)
            {
                g.Group.WallType = g.IsGlazed ? WallTypeEstimator.EstimateOpening(names + " curtain wall", false, g.Rating)
                    : WallTypeEstimator.Estimate(names, thickness, g.Rating);
                // Low walls (screens, parapets) as tall as modelled, above the floor; others full height
                g.Group.TypeGuessed = !g.IsGlazed && !WallTypeEstimator.NamesWhatItIs(names) && !WallTypeEstimator.TryParseRating(g.Rating, out _);
                double h = WallSection.Median(g.Height);
                g.Group.HeightM = h > 0 ? Math.Max(0.1, Math.Round(h, 2)) : 0;
            }
            else
            {
                g.Group.WallType = WallTypeEstimator.EstimateOpening(names, g.Kind == ModelWallKind.Door, g.Rating);
                // The wall above a door or window closes the rest: full height, encloses the room
                g.Group.HeightM = 0;
            }
        }

        /// <summary>
        /// The centerline pieces of a wall: a Revit wall's own line, else its shape's, moved onto the middle of the body at
        /// the plan's cut height, with that body's thickness.
        /// </summary>
        private static (List<WallPiece> Pieces, WallFootprintMethod Method) FromShape(ModelWall w)
        {
            var pieces = new List<WallPiece>();
            if (w.Centerline.Count >= 2)
            {
                List<Vec2> line = WallFootprint.SimplifyLine(w.Centerline);
                for (int i = 0; i < line.Count - 1; i++)
                    if (Vec2.Distance(line[i], line[i + 1]) > 1e-3)
                        pieces.Add(new WallPiece { Start = line[i], End = line[i + 1], ThicknessM = Math.Max(w.ThicknessM, 0.02) });
                if (pieces.Count == 0) return (pieces, WallFootprintMethod.None);
                // A straight wall whose body stands beside its line (an edited profile, a wall by its face)
                if (pieces.Count == 1) pieces = OnBody(pieces, w.Section, keepThickness: true);
                return (pieces, WallFootprintMethod.Centerline);
            }

            var method = WallFootprintMethod.None;
            foreach (List<Vec2> outline in w.Outlines)
            {
                List<WallPiece> p = WallFootprint.FromOutline(outline, out WallFootprintMethod m);
                pieces.AddRange(p);
                if (m == WallFootprintMethod.Outline || method == WallFootprintMethod.None) method = m;
            }
            // Faces at several heights (stepped top, sills) are one wall along its length; a wall modelled as
            // one solid per layer: the touching layers are one wall, not several
            void Tidy()
            {
                pieces.RemoveAll(p => p.Length < 0.05 || p.ThicknessM > WallFootprint.MaxThicknessM);
                if (pieces.Count < 2) return;
                WallFootprint.MergeCollinear(pieces);
                WallFootprint.MergeTouching(pieces);
            }
            if (method != WallFootprintMethod.Outline && w.Section != null)
            {
                // No flat top to go by (a sloped or attached one): the section is its plan
                var cut = new List<WallPiece>();
                foreach (List<Vec2> loop in w.Section.SelectMany(s => WallSection.Loops(s)))
                {
                    List<WallPiece> p = WallFootprint.FromOutline(loop, out WallFootprintMethod m);
                    if (m == WallFootprintMethod.Outline) cut.AddRange(p);
                }
                if (cut.Count > 0) { pieces = cut; method = WallFootprintMethod.Outline; }
            }
            if (pieces.Count == 0 && w.Points.Count >= 3)
            {
                WallPiece box = WallFootprint.FromPoints(w.Points);
                if (box != null) { pieces.Add(box); method = WallFootprintMethod.Rectangle; }
            }
            if (w.Outlines.Count > 1 || w.Section != null) Tidy();
            else pieces.RemoveAll(p => p.Length < 0.05 || p.ThicknessM > WallFootprint.MaxThicknessM);
            pieces = WallMerge.KeepOnce(OnBody(pieces, w.Section, keepThickness: false));
            return (pieces, pieces.Count > 0 ? method : WallFootprintMethod.None);
        }

        /// <summary>The pieces moved sideways onto the middle of the wall's body, and as thick as it unless told to keep theirs.</summary>
        private static List<WallPiece> OnBody(List<WallPiece> pieces, List<List<SectionEdge>> section, bool keepThickness)
        {
            if (section == null) return pieces;
            var moved = new List<WallPiece>();
            foreach (WallPiece p in pieces)
            {
                SectionFit fit = WallSection.Fit(p, section);
                bool known = fit.HasBody && fit.ThicknessM > 0.005 && fit.ThicknessM <= WallFootprint.MaxThicknessM;
                Vec2 side = new Vec2(-p.Direction.Y, p.Direction.X) * (known && Math.Abs(fit.OffsetM) > 0.005 ? fit.OffsetM : 0);
                moved.Add(new WallPiece
                {
                    Start = p.Start + side, End = p.End + side,
                    ThicknessM = known && !keepThickness && Math.Abs(fit.ThicknessM - p.ThicknessM) > 0.005 ? fit.ThicknessM : p.ThicknessM
                });
            }
            return moved;
        }

        /// <summary>The pieces cut where the section shows no wall; <paramref name="open"/> are the stretches cut out.</summary>
        private static List<WallPiece> WithoutOpenings(List<WallPiece> pieces, List<List<SectionEdge>> section, out List<WallPiece> open)
        {
            open = new List<WallPiece>();
            if (section == null) return pieces;
            // Nothing of the wall at ear height: open from end to end (glass between a sill and a beam)
            bool nothing = section.All(s => s.Count == 0);
            var fits = pieces.Select(p => (Piece: p, Fit: nothing ? new SectionFit() : WallSection.Fit(p, section))).ToList();
            if (!nothing && !fits.Any(f => f.Fit.HasBody)) return pieces;   // the section is somewhere else: no evidence
            var body = new List<WallPiece>();
            foreach (var (p, fit) in fits)
            {
                Vec2 d = p.Direction;
                WallPiece Part(double lo, double hi) => new WallPiece { Start = p.Start + d * lo, End = p.Start + d * hi, ThicknessM = p.ThicknessM };
                if (!fit.HasBody) { if (p.Length >= WallSection.MinOpeningAtEndM) open.Add(p); continue; }
                double at = 0;
                foreach (var (lo, hi) in fit.Gaps)
                {
                    if (lo - at > 0.02) body.Add(Part(at, lo));
                    open.Add(Part(lo, hi));
                    at = hi;
                }
                if (at == 0) body.Add(p);
                else if (p.Length - at > 0.02) body.Add(Part(at, p.Length));
            }
            return body;
        }

        private static double PlanArea(IList<Vec2> points)
        {
            List<Vec2> hull = ColumnOutline(points);
            return hull == null ? 0 : new RoomPolygon { Vertices = hull }.Area;
        }

        /// <summary>
        /// Columns thinner than this (steel tubes, posts) are left out: sound bends round them at speech
        /// wavelengths, and their faces would only slow the run.
        /// </summary>
        public const double MinColumnSizeM = 0.15;

        /// <summary>
        /// Wall pieces for a column with plan vertices <paramref name="points"/>: its outline (<see cref="ColumnOutline"/>)
        /// plus ties to the walls near it (<see cref="TiesToWalls"/>). Null, with the reason, when it stands inside
        /// one of <paramref name="walls"/>, is too small or unreadable.
        /// </summary>
        public static List<WallPiece> PlaceColumn(IList<Vec2> points, IList<WallPiece> walls, out ColumnPlacement how)
        {
            List<Vec2> outline = ColumnOutline(points);
            if (outline == null) { how = ColumnPlacement.Unusable; return null; }
            if (MinSide(outline) < MinColumnSizeM) { how = ColumnPlacement.TooSmall; return null; }
            Vec2 centre = new Vec2(outline.Average(v => v.X), outline.Average(v => v.Y));
            if (walls.Any(p => DistanceToSegment(centre, p.Start, p.End) <= p.ThicknessM / 2 + 0.01)) { how = ColumnPlacement.InsideWall; return null; }
            var pieces = new List<WallPiece>();
            for (int i = 0; i < outline.Count; i++)
                pieces.Add(new WallPiece { Start = outline[i], End = outline[(i + 1) % outline.Count], ThicknessM = 0.02 });
            pieces.AddRange(TiesToWalls(outline, walls));
            how = ColumnPlacement.Placed;
            return pieces;
        }

        // Width of a convex outline across its narrowest direction (a rotated column's true size)
        private static double MinSide(List<Vec2> hull)
        {
            double best = double.MaxValue;
            for (int i = 0; i < hull.Count; i++)
            {
                Vec2 a = hull[i], b = hull[(i + 1) % hull.Count];
                Vec2 d = b - a;
                double len = d.Length;
                if (len < 1e-9) continue;
                double far = hull.Max(p => Math.Abs(Vec2.Cross(d, p - a)) / len);
                best = Math.Min(best, far);
            }
            return best == double.MaxValue ? 0 : best;
        }

        /// <summary>Gaps up to this wide between a column and a wall are closed by a tie piece.</summary>
        public const double ColumnTieM = 0.3;

        /// <summary>
        /// Short pieces joining a column to each wall that passes within <see cref="ColumnTieM"/> of it without
        /// touching: a facade or partition fixed to the column, so the room it closes is closed.
        /// </summary>
        public static List<WallPiece> TiesToWalls(List<Vec2> outline, IEnumerable<WallPiece> walls)
        {
            var ties = new List<WallPiece>();
            foreach (WallPiece w in walls)
            {
                if (w.Length < 1e-6) continue;
                // Closest pair: a column vertex to the wall's centerline, or a wall end to a column edge
                double best = double.MaxValue;
                Vec2 a = default(Vec2), b = default(Vec2);
                foreach (Vec2 v in outline)
                {
                    Vec2 q = ClosestOnSegment(v, w.Start, w.End);
                    double d = Vec2.Distance(v, q);
                    if (d < best) { best = d; a = v; b = q; }
                }
                for (int i = 0; i < outline.Count; i++)
                    foreach (Vec2 e in new[] { w.Start, w.End })
                    {
                        Vec2 q = ClosestOnSegment(e, outline[i], outline[(i + 1) % outline.Count]);
                        double d = Vec2.Distance(e, q);
                        if (d < best) { best = d; a = q; b = e; }
                    }
                if (best > 0.005 && best <= ColumnTieM)
                    ties.Add(new WallPiece { Start = a, End = b, ThicknessM = 0.02 });
            }
            return ties;
        }

        internal static Vec2 ClosestOnSegment(Vec2 p, Vec2 a, Vec2 b)
        {
            Vec2 ab = b - a;
            double len2 = ab.LengthSquared;
            double t = len2 < 1e-12 ? 0 : Math.Max(0, Math.Min(1, Vec2.Dot(p - a, ab) / len2));
            return a + ab * t;
        }

        /// <summary>
        /// Plan outline of a column from its vertices: their convex hull (columns are rectangles, circles,
        /// polygons), a round one reduced to 8 sides. Null when it is too small or not column-like.
        /// </summary>
        public static List<Vec2> ColumnOutline(IList<Vec2> points)
        {
            if (points == null || points.Count < 3) return null;
            List<Vec2> hull = JobInputBuilder.ConvexHull(points.ToList());
            if (hull.Count < 3) return null;
            if (hull.Count > 8)
            {
                var reduced = new List<Vec2>();
                for (int i = 0; i < 8; i++) reduced.Add(hull[(int)Math.Round(i * hull.Count / 8.0) % hull.Count]);
                hull = reduced;
            }
            double minX = hull.Min(p => p.X), maxX = hull.Max(p => p.X), minY = hull.Min(p => p.Y), maxY = hull.Max(p => p.Y);
            double size = Math.Max(maxX - minX, maxY - minY);
            if (size < 0.05 || size > 3.0) return null;
            return hull;
        }

        /// <summary>
        /// Walls-table row for a door or window: its kind and the letters of its mark ("KFA-04" → "Window KFA",
        /// "VU-01-3" → "Door VU"), so a facade's panels or a door family share a row instead of one per size.
        /// </summary>
        public static string OpeningGroupName(ModelWallKind kind, string mark)
        {
            string label = kind == ModelWallKind.Door ? "Door" : "Window";
            string m = (mark ?? "").Trim();
            int n = 0;
            while (n < m.Length && char.IsLetter(m[n])) n++;
            return n > 0 && n <= 8 ? $"{label} {m.Substring(0, n).ToUpperInvariant()}" : label + "s";
        }

        /// <summary>
        /// Matches file walls to link walls by GUID, fits the file onto the link (rotation + offset, from the
        /// straight walls), and keeps a wall's file centerline when it lands on its shape.
        /// </summary>
        private static void FitFile(List<ModelWall> walls,
            Dictionary<ModelWall, (List<WallPiece> Pieces, WallFootprintMethod Method)> fromShape,
            IfcFileData source, ModelWallBuildOptions options, WallSourceReport result,
            Dictionary<ModelWall, (List<WallPiece>, IfcFileWall)> fromFile)
        {
            var matches = new List<(ModelWall Link, IfcFileWall File)>();
            foreach (ModelWall w in walls)
            {
                IfcFileWall fw = source.Find(w.IfcGuid);
                if (fw != null && fw.Centerline.Count >= 2) matches.Add((w, fw));
            }
            if (matches.Count == 0)
            {
                result.FileStatus = source.Walls.Count == 0
                    ? "the IFC file has no walls"
                    : "no wall in the IFC file matches the link (IfcGUID), or none has an axis";
                return;
            }

            // Straight walls on both sides give the fit: shape centroid vs file centerline midpoint, and direction
            var pairs = new List<(Vec2 ModelMid, Vec2 FileMid, double ModelAngle, double FileAngle, double Length)>();
            foreach (var (link, file) in matches)
            {
                var shape = fromShape[link];
                if (shape.Pieces.Count != 1 || file.Centerline.Count != 2) continue;
                WallPiece p = shape.Pieces[0];
                Vec2 fd = file.Centerline[1] - file.Centerline[0];
                if (p.Length < 0.5 || fd.Length < 0.5) continue;
                pairs.Add(((p.Start + p.End) * 0.5, (file.Centerline[0] + file.Centerline[1]) * 0.5,
                    p.Direction.Angle(), fd.Angle(), p.Length));
            }
            if (pairs.Count == 0)
            {
                result.FileStatus = "no straight wall to line the IFC file up with the link";
                return;
            }

            // Rotation mod 180° (a shape has no direction): mean of doubled angles, length weighted
            double sx = 0, sy = 0;
            foreach (var pr in pairs)
            {
                double d = 2 * (pr.ModelAngle - pr.FileAngle);
                sx += Math.Cos(d) * pr.Length;
                sy += Math.Sin(d) * pr.Length;
            }
            double baseAngle = Math.Atan2(sy, sx) / 2;

            PlanTransform best = null;
            double bestResidual = double.MaxValue;
            foreach (double angle in new[] { baseAngle, baseAngle + Math.PI })
            {
                var rot = new PlanTransform { AngleRad = angle };
                var offsets = pairs.Select(pr => pr.ModelMid - rot.Apply(pr.FileMid)).ToList();
                var offset = new Vec2(WallSection.Median(offsets.Select(o => o.X)), WallSection.Median(offsets.Select(o => o.Y)));
                double residual = WallSection.Median(offsets.Select(o => Vec2.Distance(o, offset)));
                // Equal residuals (one wall): prefer the smaller rotation
                if (residual < bestResidual - 1e-6 ||
                    (Math.Abs(residual - bestResidual) <= 1e-6 && Math.Abs(NormalizeRad(angle)) < Math.Abs(NormalizeRad(best.AngleRad))))
                {
                    bestResidual = residual;
                    best = new PlanTransform { AngleRad = NormalizeRad(angle), Offset = offset };
                }
            }

            // Along a wall the two midpoints can disagree (a corner shortens the shape's midline); across it they
            // must not. Refine the offset from the across-wall distances (least squares), when walls run in at
            // least two directions, and measure the fit by them.
            var normals = new List<(Vec2 N, Vec2 Model, Vec2 File)>();
            foreach (var pr in pairs)
            {
                var n = new Vec2(-Math.Sin(pr.ModelAngle), Math.Cos(pr.ModelAngle));
                Vec2 rf = new PlanTransform { AngleRad = best.AngleRad }.Apply(pr.FileMid);
                normals.Add((n, pr.ModelMid, rf));
            }
            Vec2? Solve(List<(Vec2 N, Vec2 Model, Vec2 File)> use)
            {
                double s11 = 0, s12 = 0, s22 = 0, r1 = 0, r2 = 0;
                foreach (var x in use)
                {
                    double rhs = Vec2.Dot(x.N, x.Model - x.File);
                    s11 += x.N.X * x.N.X; s12 += x.N.X * x.N.Y; s22 += x.N.Y * x.N.Y;
                    r1 += x.N.X * rhs; r2 += x.N.Y * rhs;
                }
                double dt = s11 * s22 - s12 * s12;
                if (dt <= 0.05 * use.Count * use.Count * 0.25) return null;   // walls in one direction only
                return new Vec2((s22 * r1 - s12 * r2) / dt, (s11 * r2 - s12 * r1) / dt);
            }
            double Across((Vec2 N, Vec2 Model, Vec2 File) x, Vec2 off) => Math.Abs(Vec2.Dot(x.N, x.File + off - x.Model));
            Vec2? solved = Solve(normals);
            if (solved.HasValue)
            {
                // A wall that is far off (moved in one model but not the other, unreadable placement) must not drag
                // the others: solve again without the outliers
                double med = WallSection.Median(normals.Select(x => Across(x, solved.Value)));
                var inliers = normals.Where(x => Across(x, solved.Value) <= Math.Max(0.1, 3 * med)).ToList();
                Vec2? again = inliers.Count >= 2 && inliers.Count < normals.Count ? Solve(inliers) : null;
                best.Offset = again ?? solved.Value;
                bestResidual = WallSection.Median(normals.Select(x => Across(x, best.Offset)));
            }

            result.FitResidualM = bestResidual;
            if (bestResidual > options.MaxFitResidualM)
            {
                result.FileStatus = $"the IFC file does not line up with the link (walls {bestResidual:F2} m apart); using the shapes";
                return;
            }
            result.FileToModel = best;

            // Keep each wall's file centerline only when it runs inside that wall's shape
            int rejected = 0;
            foreach (var (link, file) in matches)
            {
                List<Vec2> line = file.Centerline.Select(best.Apply).ToList();
                var shape = fromShape[link];
                double thickness = file.ThicknessM ?? (shape.Pieces.Count > 0 ? WallSection.Median(shape.Pieces.Select(p => p.ThicknessM)) : 0);
                if (thickness <= 0 || thickness > WallFootprint.MaxThicknessM) { rejected++; continue; }

                if (shape.Pieces.Count > 0)
                {
                    // The inside of the axis must run along the shape; its ends may reach into joined walls
                    double tol = Math.Max(0.15, thickness) + shape.Pieces.Max(sp => sp.ThicknessM) / 2;
                    bool onShape = true;
                    for (int i = 0; i < line.Count - 1 && onShape; i++)
                        foreach (double t in new[] { 0.25, 0.5, 0.75 })
                        {
                            Vec2 p = line[i] + (line[i + 1] - line[i]) * t;
                            if (shape.Pieces.Min(sp => DistanceToSegment(p, sp.Start, sp.End)) > tol) { onShape = false; break; }
                        }
                    if (!onShape) { rejected++; continue; }
                }

                var pieces = new List<WallPiece>();
                for (int i = 0; i < line.Count - 1; i++)
                    if (Vec2.Distance(line[i], line[i + 1]) > 1e-4)
                        pieces.Add(new WallPiece { Start = line[i], End = line[i + 1], ThicknessM = thickness });
                // The file can hold another build-up of the wall than its body has: the body decides where it stands
                if (pieces.Count == 1) pieces = OnBody(pieces, link.Section, keepThickness: true);
                if (pieces.Count > 0) fromFile[link] = (pieces, file);
            }

            result.FileStatus = $"{fromFile.Count} of {walls.Count} wall(s) placed from the IFC file ({best})" +
                (rejected > 0 ? $", {rejected} kept from shapes" : "");
        }

        private static double NormalizeRad(double a)
        {
            while (a <= -Math.PI) a += 2 * Math.PI;
            while (a > Math.PI) a -= 2 * Math.PI;
            return a;
        }

        private static double DistanceToSegment(Vec2 p, Vec2 a, Vec2 b)
        {
            Vec2 ab = b - a;
            double len2 = ab.LengthSquared;
            double t = len2 < 1e-12 ? 0 : Math.Max(0, Math.Min(1, Vec2.Dot(p - a, ab) / len2));
            return Vec2.Distance(p, a + ab * t);
        }
    }
}
