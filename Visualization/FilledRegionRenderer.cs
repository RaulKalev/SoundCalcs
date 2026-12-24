using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;
using Autodesk.Revit.DB;
using SoundCalcs.Domain;
using SoundCalcs.Revit;
using SoundCalcs.UI.ViewModels;
using PixelFormats = System.Windows.Media.PixelFormats;

namespace SoundCalcs.Visualization
{
    /// <summary>
    /// Renders acoustic analysis results as colored FilledRegion elements in the active Revit
    /// plan view.  The heatmap is one picture element, because Revit takes seconds to
    /// save the thousands of outline lines of filled regions. If the picture can't be placed or the view
    /// hides pictures, each
    /// dB band is drawn as one FilledRegion holding the outlines of all its areas.
    ///
    /// Must be called on the Revit API thread inside a Transaction.
    /// </summary>
    public class FilledRegionRenderer
    {
        // -----------------------------------------------------------------------
        // Color palette – 8 bands quiet (red) → loud (green). Defined in HeatmapMath
        // so the headless harness and tests use exactly the same colours.
        // -----------------------------------------------------------------------
        private static readonly (string Name, byte R, byte G, byte B)[] BandColors =
            HeatmapMath.RevitBandColors;

        private const string RegionTypePrefix = "SC_SPL_";
        private const string StiRegionTypePrefix = "SC_STI_";
        private const string ImageTypePrefix = "SC_Heatmap_";

        // Cached across calls within a session so we don't re-query the pattern every render

        // -----------------------------------------------------------------------
        // Public API
        // -----------------------------------------------------------------------

        /// <summary>
        /// Get the band info for building a UI legend.
        /// Returns (bandIndex, colorHex, labelText) for each band.
        /// </summary>
        public static List<(int Band, string ColorHex, string Label)> GetLegendBands(
            double minSpl, double maxSpl, string suffix = " dB")
            => HeatmapMath.GetLegendBands(minSpl, maxSpl, suffix);

        /// <summary>
        /// Get the band info for building a STI legend.
        /// Returns (bandIndex, colorHex, labelText) for each band.
        /// </summary>
        public static List<(int Band, string ColorHex, string Label)> GetStiLegendBands(
            double minSti, double maxSti)
            => HeatmapMath.GetStiLegendBands(minSti, maxSti);

        /// <summary>
        /// Draws the heatmap in a plan view. Returns a note for the user when it had to be drawn the slow way, else null.
        /// </summary>
        public string Render(Document doc, View view, AcousticJobOutput output,
            VisualizationMode mode = VisualizationMode.SPL,
            double? minSplThreshold = null)
        {
            if (output == null || output.Results.Count == 0)
            {
                Debug.WriteLine("[SoundCalcs] No results to visualize.");
                return null;
            }

            // Range, per-receiver bands and band outlines are decided in pure
            // code (HeatmapMath) so the headless harness can verify them.
            FilledRegionPlan plan = HeatmapMath.PlanFilledRegions(output.Results, mode, minSplThreshold);
            if (plan == null)
            {
                Debug.WriteLine("[SoundCalcs] All points below SPL threshold — nothing to render.");
                return null;
            }

            int octaveBandIdx = plan.OctaveBandIndex;
            bool isPerBand = octaveBandIdx >= 0;
            double minVal = plan.MinVal;
            double maxVal = plan.MaxVal;
            int numBands = plan.NumBands;

            // Filled regions are drawn in the view's plane: plan views only (3D views can't hold them, and a
            // section's plane is vertical)
            if (!(view is ViewPlan))
                throw new InvalidOperationException("Heatmaps can be drawn in plan views (floor or ceiling plans) only. Open a plan view and try again.");

            // View templates often hide pictures: one placed there would never be seen
            bool picturesHidden = IsHidden(view, BuiltInCategory.OST_RasterImages);
            if (picturesHidden && IsHidden(view, BuiltInCategory.OST_DetailComponents))
                throw new InvalidOperationException(
                    "This view hides both Raster Images and Detail Items, so a heatmap would not be visible. " +
                    "Turn one of them on in Visibility/Graphics (or in the view template) and try again.");

            Stopwatch clock = Stopwatch.StartNew();
            using (Transaction tx = new Transaction(doc, "SoundCalcs: Render Heatmap"))
            {
                tx.Start();
                try
                {
                    ClearOldRegions(doc, view);

                    int created = 0;
                    if (!picturesHidden && TryPlaceImage(doc, view, plan, mode))
                        created = 1;
                    else
                    {
                        ElementId[] regionTypeIds;
                        if (mode == VisualizationMode.STI)
                            regionTypeIds = EnsureStiFilledRegionTypes(doc, minVal, maxVal);
                        else if (isPerBand)
                            regionTypeIds = EnsureBandFilledRegionTypes(doc, minVal, maxVal, octaveBandIdx);
                        else
                            regionTypeIds = EnsureFilledRegionTypes(doc, minVal, maxVal);
                        // SPL_A and C80 reuse the broadband FilledRegionTypes (same color ramp)

                        ElementId invisibleStyle = GetInvisibleLinesStyleId(doc);

                        for (int band = 0; band < numBands; band++)
                        {
                            ElementId typeId = regionTypeIds[band];
                            if (typeId == ElementId.InvalidElementId) continue;
                            created += CreateBand(doc, view, typeId, invisibleStyle, plan, band);
                        }
                    }

                    if (created == 0)
                        throw new InvalidOperationException("No heatmap region could be created in this view (details in the log).");
                    tx.Commit();
                    IO.FileLogger.Log($"Heatmap drawn: {output.Results.Count} points, {created} element(s), {clock.ElapsedMilliseconds} ms");

                    // Write back the exact range used so the UI legend matches.
                    output.RenderedMinVal = minVal;
                    output.RenderedMaxVal = maxVal;
                    output.RenderedMode = mode.ToString();

                    string modeLabel;
                    if (mode == VisualizationMode.STI)
                        modeLabel = "STI";
                    else if (mode == VisualizationMode.SPL_A)
                        modeLabel = "SPL (A-weighted, dBA)";
                    else if (mode == VisualizationMode.C80)
                        modeLabel = "Clarity C80";
                    else if (isPerBand)
                        modeLabel = $"SPL @{OctaveBands.Labels[octaveBandIdx]} Hz";
                    else
                        modeLabel = "SPL";
                    Debug.WriteLine($"[SoundCalcs] {modeLabel} heatmap rendered. " +
                        $"{output.Results.Count} pts, range {minVal:F2}\u2013{maxVal:F2}");
                    return picturesHidden
                        ? "Drawn as filled regions, because this view hides Raster Images. Turn them on in Visibility/Graphics for faster drawing."
                        : null;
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
        /// Places the heatmap as one picture stored in the project. Returns false, with nothing left behind, when Revit
        /// doesn't accept it.
        /// </summary>
        private static bool TryPlaceImage(Document doc, View view, FilledRegionPlan plan, VisualizationMode mode)
        {
            string path = Path.Combine(Path.GetTempPath(), $"{ImageTypePrefix}{mode}_{DateTime.Now:yyyyMMdd_HHmmssfff}.png");
            using (var step = new SubTransaction(doc))
            {
                try
                {
                    step.Start();
                    BandImage img = HeatmapMath.BuildBandImage(plan);
                    SavePng(img, path);

                    double mToFt = UnitConversion.MetersToFeet;
                    var corner = new XYZ(img.X0 * mToFt, img.Y0 * mToFt, plan.Z * mToFt);
                    double width = (img.X1 - img.X0) * mToFt, height = (img.Y1 - img.Y0) * mToFt;

                    ImageType type = ImageType.Create(doc, new ImageTypeOptions(path, false, ImageTypeSource.Import));
                    ImageInstance image = ImageInstance.Create(doc, view, type.Id,
                        new ImagePlacementOptions(corner, BoxPlacement.BottomLeft));
                    // In front of the model: any visible floor would hide a picture behind it
                    image.DrawLayer = DrawLayer.Foreground;
                    image.LockProportions = false;
                    image.Width = width;
                    image.Height = height;
                    doc.Regenerate();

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
                    step.Commit();
                    return true;
                }
                catch (Exception ex)
                {
                    if (step.GetStatus() == TransactionStatus.Started) step.RollBack();
                    IO.FileLogger.Log($"Heatmap picture failed, drawing filled regions instead: {ex.Message}");
                    return false;
                }
                finally
                {
                    try { File.Delete(path); } catch { }
                }
            }
        }

        private static void SavePng(BandImage img, string path)
        {
            var bytes = new byte[img.Pixels.Length * 4];
            for (int i = 0; i < img.Pixels.Length; i++)
            {
                Rgba p = img.Pixels[i];
                bytes[i * 4] = p.B; bytes[i * 4 + 1] = p.G; bytes[i * 4 + 2] = p.R; bytes[i * 4 + 3] = p.A;
            }
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(
                img.Width, img.Height, 96, 96, PixelFormats.Bgra32, null, bytes, img.Width * 4)));
            using (FileStream file = File.Create(path))
                encoder.Save(file);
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

        private static ElementId[] EnsureFilledRegionTypes(Document doc, double minSpl, double maxSpl)
        {
            int numBands = BandColors.Length;
            double range = maxSpl - minSpl;
            double step = numBands > 0 && range > 0 ? range / numBands : 0;

            // Build display names with dB ranges
            var bandNames = new string[numBands];
            for (int i = 0; i < numBands; i++)
            {
                double lo = minSpl + i * step;
                double hi = minSpl + (i + 1) * step;
                bandNames[i] = $"{RegionTypePrefix}{lo:F1}-{hi:F1} dB #{i + 1}";   // the index keeps names unique in narrow ranges
            }

            // Pick any non-SC type as a duplication template
            FilledRegionType template = null;
            using (var coll = new FilteredElementCollector(doc))
            {
                template = coll
                    .OfClass(typeof(FilledRegionType))
                    .Cast<FilledRegionType>()
                    .FirstOrDefault(frt =>
                        !frt.Name.StartsWith(RegionTypePrefix, StringComparison.OrdinalIgnoreCase));
            }

            if (template == null)
                throw new InvalidOperationException(
                    "[SoundCalcs] No FilledRegionType in document to use as template.");

            // Catalogue existing SC types
            var existing = new Dictionary<string, FilledRegionType>(StringComparer.OrdinalIgnoreCase);
            using (var coll = new FilteredElementCollector(doc))
            {
                foreach (FilledRegionType frt in coll
                    .OfClass(typeof(FilledRegionType))
                    .Cast<FilledRegionType>())
                {
                    if (frt.Name.StartsWith(RegionTypePrefix, StringComparison.OrdinalIgnoreCase))
                        existing[frt.Name] = frt;
                }
            }

            ElementId solidFillId = GetSolidFillPatternId(doc);
            var typeIds = new ElementId[BandColors.Length];

            for (int i = 0; i < BandColors.Length; i++)
            {
                string name = bandNames[i];
                (string _, byte r, byte g, byte b) = BandColors[i];

                FilledRegionType frt = existing.TryGetValue(name, out FilledRegionType found)
                    ? found
                    : template.Duplicate(name) as FilledRegionType;
                if (frt != null) existing[name] = frt;

                if (frt == null)
                {
                    typeIds[i] = ElementId.InvalidElementId;
                    continue;
                }

                try
                {
                    if (solidFillId != ElementId.InvalidElementId)
                        frt.ForegroundPatternId = solidFillId;
                    frt.ForegroundPatternColor = new Color(r, g, b);
                    frt.IsMasking = false;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[SoundCalcs] Region type styling ({name}): {ex.Message}");
                }

                typeIds[i] = frt.Id;
            }

            return typeIds;
        }

        private static ElementId[] EnsureStiFilledRegionTypes(Document doc, double minSti, double maxSti)
        {
            int numBands = BandColors.Length;
            double range = maxSti - minSti;
            double step = numBands > 0 && range > 0 ? range / numBands : 0;

            var bandNames = new string[numBands];
            for (int i = 0; i < numBands; i++)
            {
                double lo = minSti + i * step;
                double hi = minSti + (i + 1) * step;
                string quality = HeatmapMath.StiQuality((lo + hi) / 2);
                bandNames[i] = $"{StiRegionTypePrefix}{lo:F2}-{hi:F2} ({quality}) #{i + 1}";
            }

            FilledRegionType template = null;
            using (var coll = new FilteredElementCollector(doc))
            {
                template = coll
                    .OfClass(typeof(FilledRegionType))
                    .Cast<FilledRegionType>()
                    .FirstOrDefault(frt =>
                        !frt.Name.StartsWith(RegionTypePrefix, StringComparison.OrdinalIgnoreCase)
                        && !frt.Name.StartsWith(StiRegionTypePrefix, StringComparison.OrdinalIgnoreCase));
            }

            if (template == null)
                throw new InvalidOperationException(
                    "[SoundCalcs] No FilledRegionType in document to use as template.");

            var existing = new Dictionary<string, FilledRegionType>(StringComparer.OrdinalIgnoreCase);
            using (var coll = new FilteredElementCollector(doc))
            {
                foreach (FilledRegionType frt in coll
                    .OfClass(typeof(FilledRegionType))
                    .Cast<FilledRegionType>())
                {
                    if (frt.Name.StartsWith(StiRegionTypePrefix, StringComparison.OrdinalIgnoreCase))
                        existing[frt.Name] = frt;
                }
            }

            ElementId solidFillId = GetSolidFillPatternId(doc);
            var typeIds = new ElementId[numBands];

            for (int i = 0; i < numBands; i++)
            {
                string name = bandNames[i];
                (string _, byte r, byte g, byte b) = BandColors[i];

                FilledRegionType frt = existing.TryGetValue(name, out FilledRegionType found)
                    ? found
                    : template.Duplicate(name) as FilledRegionType;
                if (frt != null) existing[name] = frt;

                if (frt == null)
                {
                    typeIds[i] = ElementId.InvalidElementId;
                    continue;
                }

                try
                {
                    if (solidFillId != ElementId.InvalidElementId)
                        frt.ForegroundPatternId = solidFillId;
                    frt.ForegroundPatternColor = new Color(r, g, b);
                    frt.IsMasking = false;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[SoundCalcs] STI region type styling ({name}): {ex.Message}");
                }

                typeIds[i] = frt.Id;
            }

            return typeIds;
        }

        /// <summary>
        /// Ensures per-octave-band FilledRegionTypes exist for a specific frequency band.
        /// Uses prefix "SC_SPL_{freq}_" to distinguish from broadband and STI types.
        /// </summary>
        private static ElementId[] EnsureBandFilledRegionTypes(Document doc, double minSpl, double maxSpl, int bandIndex)
        {
            string freq = OctaveBands.Labels[bandIndex];
            string prefix = $"SC_SPL_{freq}_";

            int numBands = BandColors.Length;
            double range = maxSpl - minSpl;
            double step = numBands > 0 && range > 0 ? range / numBands : 0;

            var bandNames = new string[numBands];
            for (int i = 0; i < numBands; i++)
            {
                double lo = minSpl + i * step;
                double hi = minSpl + (i + 1) * step;
                bandNames[i] = $"{prefix}{lo:F1}-{hi:F1} dB #{i + 1}";
            }

            FilledRegionType template = null;
            using (var coll = new FilteredElementCollector(doc))
            {
                template = coll
                    .OfClass(typeof(FilledRegionType))
                    .Cast<FilledRegionType>()
                    .FirstOrDefault(frt => !IsSoundCalcsType(frt.Name));
            }

            if (template == null)
                throw new InvalidOperationException(
                    "[SoundCalcs] No FilledRegionType in document to use as template.");

            var existing = new Dictionary<string, FilledRegionType>(StringComparer.OrdinalIgnoreCase);
            using (var coll = new FilteredElementCollector(doc))
            {
                foreach (FilledRegionType frt in coll
                    .OfClass(typeof(FilledRegionType))
                    .Cast<FilledRegionType>())
                {
                    if (frt.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        existing[frt.Name] = frt;
                }
            }

            ElementId solidFillId = GetSolidFillPatternId(doc);
            var typeIds = new ElementId[numBands];

            for (int i = 0; i < numBands; i++)
            {
                string name = bandNames[i];
                (string _, byte r, byte g, byte b) = BandColors[i];

                FilledRegionType frt = existing.TryGetValue(name, out FilledRegionType found)
                    ? found
                    : template.Duplicate(name) as FilledRegionType;
                if (frt != null) existing[name] = frt;

                if (frt == null)
                {
                    typeIds[i] = ElementId.InvalidElementId;
                    continue;
                }

                try
                {
                    if (solidFillId != ElementId.InvalidElementId)
                        frt.ForegroundPatternId = solidFillId;
                    frt.ForegroundPatternColor = new Color(r, g, b);
                    frt.IsMasking = false;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[SoundCalcs] Band region type styling ({name}): {ex.Message}");
                }

                typeIds[i] = frt.Id;
            }

            return typeIds;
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
