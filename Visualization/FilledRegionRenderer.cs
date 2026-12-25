using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using SoundCalcs.Domain;
using SoundCalcs.Revit;
using SoundCalcs.UI.ViewModels;

namespace SoundCalcs.Visualization
{
    /// <summary>What is drawn in a Revit view.</summary>
    public sealed class PlanDrawing
    {
        public PlanPicture Picture { get; set; }
        public PlanDisplay Display { get; set; }
        /// <summary>Head of the legend ("STI").</summary>
        public string Title { get; set; }
        /// <summary>Lines under the legend's colours.</summary>
        public List<string> Notes { get; set; } = new List<string>();
        /// <summary>Text keeps clear of them (metres).</summary>
        public List<Vec2> Speakers { get; set; } = new List<Vec2>();
        /// <summary>Suggested speakers (metres), drawn as dots: the model has no symbols for them.</summary>
        public List<Vec2> SuggestedSpeakers { get; set; } = new List<Vec2>();

        /// <summary>For filled regions, where a view hides pictures.</summary>
        public AcousticJobOutput Output { get; set; }
        public VisualizationMode Mode { get; set; }
        public double? MinSplThreshold { get; set; }
    }

    /// <summary>
    /// Draws a result in a Revit plan view as two pictures (<see cref="PlanSheet"/>): the plan, over the model, and its legend
    /// beside it, which the user can move. Pictures, because Revit takes seconds to save the thousands of outline lines of
    /// filled regions. If a picture can't be placed or the view hides pictures, each colour is drawn as one FilledRegion
    /// holding the outlines of all its areas.
    ///
    /// Must be called on the Revit API thread, outside a transaction.
    /// </summary>
    public class FilledRegionRenderer
    {
        private const string RegionTypePrefix = "SC_SPL_";
        private const string StiRegionTypePrefix = "SC_STI_";
        private const string ImageTypePrefix = "SC_Heatmap_";
        private const string LegendTypePrefix = ImageTypePrefix + "Legend_";

        /// <summary>
        /// Draws a result in a plan view. Returns a note for the user when the view shows only a part of it, else null.
        /// </summary>
        public string Render(Document doc, View view, PlanDrawing drawing)
        {
            // Pictures and filled regions are drawn in the view's plane: plan views only (3D views can't hold them, and a
            // section's plane is vertical)
            if (!(view is ViewPlan))
                throw new InvalidOperationException("Heatmaps can be drawn in plan views (floor or ceiling plans) only. Open a plan view and try again.");
            if (drawing.Picture.Surfaces.Count == 0)
                throw new InvalidOperationException("There is nothing to draw: every point is below the level set under Display.");

            // View templates often hide pictures: one placed there would never be seen
            bool picturesHidden = IsHidden(view, BuiltInCategory.OST_RasterImages);
            if (picturesHidden && drawing.Display == PlanDisplay.Criteria)
                throw new InvalidOperationException(
                    "This view hides Raster Images, so the requirements would not be visible. Use 'Draw in a view of its own', " +
                    "or turn Raster Images on in Visibility/Graphics (or in the view template).");
            if (picturesHidden && IsHidden(view, BuiltInCategory.OST_DetailComponents))
                throw new InvalidOperationException(
                    "This view hides both Raster Images and Detail Items, so a heatmap would not be visible. Use 'Draw in a view of its own', " +
                    "or turn one of them on in Visibility/Graphics (or in the view template).");

            Stopwatch clock = Stopwatch.StartNew();
            using (Transaction tx = new Transaction(doc, "SoundCalcs: Render Heatmap"))
            {
                tx.Start();
                try
                {
                    double z = drawing.Output.Results[0].Position.Z;
                    XYZ legendAt = LegendPlace(doc, view);
                    ClearOldRegions(doc, view);

                    int created = picturesHidden ? 0 : PlacePictures(doc, view, drawing, z, legendAt);
                    bool refused = created == 0 && !picturesHidden;
                    if (refused && drawing.Display == PlanDisplay.Criteria)
                        throw new InvalidOperationException("Revit did not accept the picture (details in the log).");
                    if (created == 0)
                    {
                        FilledRegionPlan plan = HeatmapMath.PlanFilledRegions(drawing.Output.Results, drawing.Mode, drawing.MinSplThreshold);
                        ElementId[] types = EnsureRegionTypes(doc, plan.Colours, drawing.Mode);
                        ElementId invisibleStyle = GetInvisibleLinesStyleId(doc);
                        for (int band = 0; band < plan.NumBands; band++)
                            if (types[band] != ElementId.InvalidElementId)
                                created += CreateBand(doc, view, types[band], invisibleStyle, plan, band);
                    }

                    if (created == 0)
                        throw new InvalidOperationException("No heatmap region could be created in this view (details in the log).");
                    tx.Commit();
                    IO.FileLogger.Log($"Heatmap drawn: {drawing.Mode}, {drawing.Display}, {drawing.Output.Results.Count} points, {created} element(s), {clock.ElapsedMilliseconds} ms");
                    return picturesHidden
                        ? "This view hides Raster Images, so only the colours are drawn. 'Draw in a view of its own' also shows the isolines, room names and legend"
                        : refused ? "Revit did not accept the picture, so only the colours are drawn (details in the log)" : null;
                }
                catch (Exception ex)
                {
                    if (tx.GetStatus() == TransactionStatus.Started)
                        tx.RollBack();
                    Debug.WriteLine($"[SoundCalcs] RENDER FAILED: {ex}");
                    throw;
                }
            }
        }

        private static bool IsHidden(View view, BuiltInCategory category)
            => view.AreModelCategoriesHidden || view.GetCategoryHidden(new ElementId(category));

        /// <summary>
        /// Draws a result in a view of its own (see <see cref="OwnView"/>), made from <paramref name="from"/>. One step to undo, and
        /// no empty view is left behind when drawing fails.
        /// </summary>
        public string RenderInOwnView(Document doc, View from, string name, PlanDrawing drawing, out View view)
        {
            using (var both = new TransactionGroup(doc, "SoundCalcs: Render Heatmap in a New View"))
            {
                both.Start();
                view = OwnView(doc, from, name, out string missing);
                string note = Render(doc, view, drawing);
                both.Assimilate();
                return missing ?? note;
            }   // rolls back when it was not assimilated
        }

        /// <summary>
        /// The view of its own for a result: a copy of a plan without its view template, so pictures can be shown and the
        /// original stays as it is. What was placed in that plan only comes along: often the building's drawing is a DWG there, and
        /// without it nobody could tell the rooms apart. Made once for a level and used again by its name.
        /// <paramref name="missing"/> says what could not be copied, else it is null.
        /// </summary>
        private static ViewPlan OwnView(Document doc, View from, string name, out string missing)
        {
            missing = null;
            if (!(from is ViewPlan))
                throw new InvalidOperationException("Open the floor or ceiling plan to copy and try again.");
            name = string.Join(" ", name.Split(new[] { '\\', ':', '{', '}', '[', ']', '|', ';', '<', '>', '?', '`', '~' }, StringSplitOptions.RemoveEmptyEntries)).Trim();
            List<View> views;
            using (var coll = new FilteredElementCollector(doc).OfClass(typeof(View))) views = coll.Cast<View>().ToList();
            string free = name;
            for (int n = 2; ; n++)
            {
                List<View> same = views.Where(v => string.Equals(v.Name, free, StringComparison.OrdinalIgnoreCase)).ToList();
                if (same.Count == 0) break;
                // The view made for this level before
                if (same.FirstOrDefault(v => v is ViewPlan && !v.IsTemplate && v.ViewType == from.ViewType && Equals(v.GenLevel?.Id, from.GenLevel?.Id)) is ViewPlan old) return old;
                free = $"{name} ({n})";
            }
            ViewDuplicateOption how = from.CanViewBeDuplicated(ViewDuplicateOption.WithDetailing) ? ViewDuplicateOption.WithDetailing : ViewDuplicateOption.Duplicate;
            if (!from.CanViewBeDuplicated(how))
                throw new InvalidOperationException("Revit cannot copy this view. Open another floor or ceiling plan and try again.");
            using (Transaction tx = new Transaction(doc, "SoundCalcs: Result View"))
            {
                tx.Start();
                var view = (ViewPlan)doc.GetElement(from.Duplicate(how));
                ClearOldRegions(doc, view);   // a result drawn in the plan came along too
                missing = CopyDrawings(doc, from, view);
                view.ViewTemplateId = ElementId.InvalidElementId;
                view.Name = free;
                if (view.AreModelCategoriesHidden) view.AreModelCategoriesHidden = false;
                var pictures = new ElementId(BuiltInCategory.OST_RasterImages);
                if (view.GetCategoryHidden(pictures) && view.CanCategoryBeHidden(pictures)) view.SetCategoryHidden(pictures, false);
                tx.Commit();
                return view;
            }
        }

        /// <summary>
        /// Makes sure that the CAD drawings placed in one view only are in its copy too. Returns a note for the user when some are not.
        /// </summary>
        private static string CopyDrawings(Document doc, View from, View to)
        {
            List<Element> In(View view)
            {
                using (var coll = new FilteredElementCollector(doc).OwnedByView(view.Id).OfClass(typeof(ImportInstance))) return coll.ToList();
            }
            var copied = new HashSet<ElementId>(In(to).Select(d => d.GetTypeId()));
            List<ElementId> left = In(from).Where(d => !copied.Contains(d.GetTypeId())).Select(d => d.Id).ToList();
            if (left.Count == 0) return null;
            using (var step = new SubTransaction(doc))
            {
                try
                {
                    step.Start();
                    ElementTransformUtils.CopyElements(from, left, to, Transform.Identity, new CopyPasteOptions());
                    step.Commit();
                    return null;
                }
                catch (Exception ex)
                {
                    if (step.GetStatus() == TransactionStatus.Started) step.RollBack();
                    IO.FileLogger.Log($"{left.Count} CAD drawing(s) of view '{from.Name}' not copied: {ex.Message}");
                    return $"The new view does not show the CAD drawing of '{from.Name}': copy it there with Paste > Aligned to Selected Views";
                }
            }
        }

        /// <summary>Places the plan and its legend. Returns how many pictures there are: 0 when Revit does not accept the plan.</summary>
        private static int PlacePictures(Document doc, View view, PlanDrawing drawing, double zM, XYZ legendAt)
        {
            double mToFt = UnitConversion.MetersToFeet;
            SheetImage plan = PlanSheet.Plan(drawing.Picture, drawing.Display, view.Scale, drawing.Speakers, drawing.SuggestedSpeakers);
            var corner = new XYZ(plan.X0 * mToFt, plan.Y0 * mToFt, zM * mToFt);
            double width = plan.Width * mToFt, height = plan.Height * mToFt;
            bool placed = TryPlace(doc, view, plan, $"{ImageTypePrefix}{drawing.Mode}_{drawing.Display}", corner, BoxPlacement.BottomLeft, image =>
            {
                // A picture follows the view's directions; the heatmap must follow the model's
                XYZ along = image.GetLocation(BoxPlacement.BottomRight) - image.GetLocation(BoxPlacement.BottomLeft);
                double angle = Math.Atan2(along.Y, along.X);
                if (Math.Abs(angle) > 1e-9)
                {
                    ElementTransformUtils.RotateElement(doc, image.Id, Line.CreateBound(corner, corner + XYZ.BasisZ), -angle);
                    doc.Regenerate();
                }
                image.SetLocation(corner, BoxPlacement.BottomLeft);
                doc.Regenerate();

                // Never leave a heatmap in the wrong place: check the opposite corner to 1 mm
                XYZ far = image.GetLocation(BoxPlacement.TopRight);
                if (Math.Abs(far.X - corner.X - width) > 0.003 || Math.Abs(far.Y - corner.Y - height) > 0.003)
                    throw new InvalidOperationException(
                        $"placed to ({far.X:F3}, {far.Y:F3}) ft instead of ({corner.X + width:F3}, {corner.Y + height:F3}) ft");
            });
            if (!placed) return 0;

            // Upper right of the plan as the view shows it, inside the view's crop
            SheetImage legend = PlanSheet.Legend(drawing.Picture, drawing.Display, view.Scale, drawing.Title, drawing.Notes);
            XYZ right = view.RightDirection, up = view.UpDirection;
            var corners = new[] { corner, corner + new XYZ(width, 0, 0), corner + new XYZ(0, height, 0), corner + new XYZ(width, height, 0) };
            double gap = 0.008 * view.Scale * mToFt, legendW = legend.Width * mToFt, legendH = legend.Height * mToFt;
            double x0 = corners.Min(c => c.DotProduct(right)), x1 = corners.Max(c => c.DotProduct(right)), y0 = corners.Min(c => c.DotProduct(up)), y1 = corners.Max(c => c.DotProduct(up));
            double x = x1 + gap, y = y1;
            if (view.CropBoxActive)
            {
                BoundingBoxXYZ crop = view.CropBox;
                XYZ a = crop.Transform.OfPoint(crop.Min), b = crop.Transform.OfPoint(crop.Max);
                x = Math.Max(Math.Min(a.DotProduct(right), b.DotProduct(right)) + gap, Math.Min(x, Math.Max(a.DotProduct(right), b.DotProduct(right)) - gap - legendW));
                y = Math.Max(Math.Min(a.DotProduct(up), b.DotProduct(up)) + gap + legendH, Math.Min(y, Math.Max(a.DotProduct(up), b.DotProduct(up)) - gap));
            }
            // Where the user has moved it, unless that is on the plan now
            if (legendAt != null)
            {
                double ox = legendAt.DotProduct(right), oy = legendAt.DotProduct(up);
                if (ox > x1 || ox + legendW < x0 || oy < y0 || oy - legendH > y1) { x = ox; y = oy; }
            }
            XYZ at = right * x + up * y;
            return TryPlace(doc, view, legend, $"{LegendTypePrefix}{drawing.Mode}_{drawing.Display}", new XYZ(at.X, at.Y, corner.Z), BoxPlacement.TopLeft, null) ? 2 : 1;
        }

        /// <summary>
        /// Places a picture stored in the project. Returns false, with nothing left behind, when Revit doesn't accept it.
        /// </summary>
        private static bool TryPlace(Document doc, View view, SheetImage picture, string name, XYZ at, BoxPlacement corner, Action<ImageInstance> adjust)
        {
            string path = Path.Combine(Path.GetTempPath(), $"{name}_{DateTime.Now:yyyyMMdd_HHmmssfff}.png");
            using (var step = new SubTransaction(doc))
            {
                try
                {
                    step.Start();
                    File.WriteAllBytes(path, picture.Png);
                    ImageType type = ImageType.Create(doc, new ImageTypeOptions(path, false, ImageTypeSource.Import));
                    ImageInstance image = ImageInstance.Create(doc, view, type.Id, new ImagePlacementOptions(at, corner));
                    // In front of the model: any visible floor would hide a picture behind it
                    image.DrawLayer = DrawLayer.Foreground;
                    image.LockProportions = false;
                    image.Width = picture.Width * UnitConversion.MetersToFeet;
                    image.Height = picture.Height * UnitConversion.MetersToFeet;
                    doc.Regenerate();
                    if (adjust != null) adjust(image);
                    else image.SetLocation(at, corner);
                    step.Commit();
                    return true;
                }
                catch (Exception ex)
                {
                    if (step.GetStatus() == TransactionStatus.Started) step.RollBack();
                    IO.FileLogger.Log($"Heatmap picture failed ({name}): {ex.Message}");
                    return false;
                }
                finally
                {
                    try { File.Delete(path); } catch { }
                }
            }
        }

        /// <summary>The upper left corner of the view's legend; null without one.</summary>
        private static XYZ LegendPlace(Document doc, View view)
        {
            using (var coll = new FilteredElementCollector(doc).OwnedByView(view.Id).OfClass(typeof(ImageInstance)))
                foreach (ImageInstance image in coll.Cast<ImageInstance>())
                    if (doc.GetElement(image.GetTypeId())?.Name.StartsWith(LegendTypePrefix, StringComparison.OrdinalIgnoreCase) == true)
                        return image.GetLocation(BoxPlacement.TopLeft);
            return null;
        }

        /// <summary>
        /// Draws one band as a single filled region. If Revit refuses it, each connected area gets its own region,
        /// and an area that is refused too is drawn as rectangles. Returns the number of regions created.
        /// </summary>
        private static int CreateBand(Document doc, View view, ElementId typeId, ElementId lineStyle,
            FilledRegionPlan plan, int band)
        {
            List<BandArea> areas = plan.Areas[band];
            if (areas.Count == 0) return 0;
            if (TryCreateRegion(doc, view, typeId, lineStyle, areas.SelectMany(a => a.Loops), plan.Z, $"band {band}"))
                return 1;

            int created = 0;
            foreach (BandArea area in areas)
            {
                if (areas.Count > 1 &&
                    TryCreateRegion(doc, view, typeId, lineStyle, area.Loops, plan.Z, $"band {band}, one area"))
                {
                    created++;
                    continue;
                }
                foreach (var (x0, y0, x1, y1, z) in area.Rectangles)
                {
                    var rect = new List<Vec2> { new Vec2(x0, y0), new Vec2(x1, y0), new Vec2(x1, y1), new Vec2(x0, y1) };
                    if (TryCreateRegion(doc, view, typeId, lineStyle, new[] { rect }, z, $"band {band}, rectangle"))
                        created++;
                }
            }
            return created;
        }

        private static bool TryCreateRegion(Document doc, View view, ElementId typeId, ElementId lineStyle,
            IEnumerable<List<Vec2>> outlines, double zM, string what)
        {
            try
            {
                double mToFt = UnitConversion.MetersToFeet;
                var loops = new List<CurveLoop>();
                foreach (List<Vec2> outline in outlines)
                {
                    List<XYZ> pts = outline.Select(p => new XYZ(p.X * mToFt, p.Y * mToFt, zM * mToFt)).ToList();
                    var loop = new CurveLoop();
                    for (int i = 0; i < pts.Count; i++)
                        loop.Append(Line.CreateBound(pts[i], pts[(i + 1) % pts.Count]));
                    loops.Add(loop);
                }

                FilledRegion region = FilledRegion.Create(doc, typeId, view.Id, loops);
                if (lineStyle != ElementId.InvalidElementId)
                    region.SetLineStyleId(lineStyle);
                return true;
            }
            catch (Exception ex)
            {
                IO.FileLogger.Log($"Heatmap region failed ({what}): {ex.Message}");
                return false;
            }
        }

        public void Clear(Document doc, View view)
        {
            using (Transaction tx = new Transaction(doc, "SoundCalcs: Clear Heatmap"))
            {
                tx.Start();
                try
                {
                    ClearOldRegions(doc, view);
                    tx.Commit();
                    Debug.WriteLine("[SoundCalcs] Heatmap cleared.");
                }
                catch (Exception ex)
                {
                    if (tx.GetStatus() == TransactionStatus.Started)
                        tx.RollBack();
                    Debug.WriteLine($"[SoundCalcs] Clear failed: {ex.Message}");
                    throw;
                }
            }
        }

        // -----------------------------------------------------------------------
        // FilledRegionType management
        // -----------------------------------------------------------------------

        /// <summary>Deletes the SoundCalcs pictures and regions of this view only: other views keep their heatmaps.
        /// Looks them up by owner, because a collector on the view leaves out what the view hides.</summary>
        private static void ClearOldRegions(Document doc, View view)
        {
            ClearOldImages(doc, view);

            HashSet<ElementId> scTypeIds = GetSoundCalcsRegionTypeIds(doc);
            if (scTypeIds.Count == 0) return;

            using (var coll = new FilteredElementCollector(doc).OwnedByView(view.Id))
            {
                List<ElementId> toDelete = coll
                    .OfClass(typeof(FilledRegion))
                    .Cast<FilledRegion>()
                    .Where(fr => scTypeIds.Contains(fr.GetTypeId()))
                    .Select(fr => fr.Id)
                    .ToList();

                if (toDelete.Count == 0) return;
                try
                {
                    doc.Delete(toDelete);   // one call: Revit regenerates once
                }
                catch (Exception)
                {
                    // One region that can't be deleted (e.g. borrowed by a colleague) must not keep the others
                    foreach (ElementId id in toDelete)
                    {
                        try { doc.Delete(id); }
                        catch { }
                    }
                }
            }
        }

        private static void ClearOldImages(Document doc, View view)
        {
            var types = new HashSet<ElementId>();
            using (var coll = new FilteredElementCollector(doc).OfClass(typeof(ImageType)))
                foreach (Element type in coll)
                    if (type.Name.StartsWith(ImageTypePrefix, StringComparison.OrdinalIgnoreCase)) types.Add(type.Id);
            if (types.Count == 0) return;

            List<ElementId> images;
            using (var coll = new FilteredElementCollector(doc).OwnedByView(view.Id).OfClass(typeof(ImageInstance)))
                images = coll.Where(i => types.Contains(i.GetTypeId())).Select(i => i.Id).ToList();
            foreach (ElementId id in images)
            {
                try { doc.Delete(id); }
                catch { }
            }

            // The picture itself is stored in the type: remove those that no view shows any more
            using (var coll = new FilteredElementCollector(doc).OfClass(typeof(ImageInstance)))
                foreach (Element image in coll) types.Remove(image.GetTypeId());
            foreach (ElementId id in types)
            {
                try { doc.Delete(id); }
                catch { }
            }
        }

        private static HashSet<ElementId> GetSoundCalcsRegionTypeIds(Document doc)
        {
            var ids = new HashSet<ElementId>();
            using (var coll = new FilteredElementCollector(doc))
            {
                foreach (FilledRegionType frt in coll
                    .OfClass(typeof(FilledRegionType))
                    .Cast<FilledRegionType>())
                {
                    if (IsSoundCalcsType(frt.Name))
                        ids.Add(frt.Id);
                }
            }
            return ids;
        }

        /// <summary>The filled region type of each colour, made when the project has none yet.</summary>
        private static ElementId[] EnsureRegionTypes(Document doc, ColourBands colours, VisualizationMode mode)
        {
            List<FilledRegionType> all;
            using (var coll = new FilteredElementCollector(doc))
                all = coll.OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>().ToList();

            // Any type that is not ours can be copied
            FilledRegionType template = all.FirstOrDefault(t => !IsSoundCalcsType(t.Name));
            if (template == null)
                throw new InvalidOperationException("The project has no filled region type to copy. Make one in Revit and try again.");

            ElementId solidFillId = GetSolidFillPatternId(doc);
            var ids = new ElementId[colours.Colours.Length];
            for (int i = 0; i < ids.Length; i++)
            {
                string name = colours.RegionTypeName(mode, i);
                FilledRegionType type = all.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))
                    ?? template.Duplicate(name) as FilledRegionType;
                ids[i] = type?.Id ?? ElementId.InvalidElementId;
                if (type == null) continue;
                try
                {
                    Rgba c = colours.Colours[i];
                    if (solidFillId != ElementId.InvalidElementId) type.ForegroundPatternId = solidFillId;
                    type.ForegroundPatternColor = new Color(c.R, c.G, c.B);
                    type.IsMasking = false;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[SoundCalcs] Region type styling ({name}): {ex.Message}");
                }
            }
            return ids;
        }

        /// <summary>
        /// Returns true if a FilledRegionType name belongs to SoundCalcs.
        /// </summary>
        private static bool IsSoundCalcsType(string name)
        {
            return name.StartsWith(RegionTypePrefix, StringComparison.OrdinalIgnoreCase)
                || name.StartsWith(StiRegionTypePrefix, StringComparison.OrdinalIgnoreCase);
        }

        private static ElementId GetSolidFillPatternId(Document doc)
        {
            // Not cached across calls: element ids belong to one document

            using (var coll = new FilteredElementCollector(doc))
            {
                foreach (FillPatternElement fpe in coll
                    .OfClass(typeof(FillPatternElement))
                    .Cast<FillPatternElement>())
                {
                    FillPattern fp = fpe.GetFillPattern();
                    if (fp != null && fp.IsSolidFill)
                    {
                        return fpe.Id;
                    }
                }
            }

            return ElementId.InvalidElementId;
        }

        /// <summary>
        /// Find the built-in "&lt;Invisible lines&gt;" GraphicsStyle element.
        /// Cached across render calls within a session.
        /// </summary>
        private static ElementId GetInvisibleLinesStyleId(Document doc)
        {
            // Not cached across calls: element ids belong to one document

            using (var coll = new FilteredElementCollector(doc))
            {
                foreach (GraphicsStyle gs in coll
                    .OfClass(typeof(GraphicsStyle))
                    .Cast<GraphicsStyle>())
                {
                    if (gs.GraphicsStyleCategory != null &&
                        gs.GraphicsStyleCategory.Name.IndexOf("Invisible", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return gs.Id;
                    }
                }
            }

            Debug.WriteLine("[SoundCalcs] 'Invisible lines' style not found; boundaries will remain visible.");
            return ElementId.InvalidElementId;
        }
    }
}
