using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Autodesk.Revit.DB;
using SoundCalcs.Domain;
using SoundCalcs.Revit;
using SoundCalcs.UI.ViewModels;

namespace SoundCalcs.Visualization
{
    /// <summary>
    /// Renders acoustic analysis results as colored FilledRegion elements in the active Revit
    /// plan view.  Each dB band gets its own FilledRegionType with a solid fill color and
    /// one FilledRegion holding the outlines of all its areas, so a heatmap is at most eight elements
    /// however many rooms it covers.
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

        public void Render(Document doc, View view, AcousticJobOutput output,
            VisualizationMode mode = VisualizationMode.SPL,
            double? minSplThreshold = null)
        {
            if (output == null || output.Results.Count == 0)
            {
                Debug.WriteLine("[SoundCalcs] No results to visualize.");
                return;
            }

            // Range, per-receiver bands and band outlines are decided in pure
            // code (HeatmapMath) so the headless harness can verify them.
            FilledRegionPlan plan = HeatmapMath.PlanFilledRegions(output.Results, mode, minSplThreshold);
            if (plan == null)
            {
                Debug.WriteLine("[SoundCalcs] All points below SPL threshold — nothing to render.");
                return;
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

            Stopwatch clock = Stopwatch.StartNew();
            using (Transaction tx = new Transaction(doc, "SoundCalcs: Render Heatmap"))
            {
                tx.Start();
                try
                {
                    ClearOldRegions(doc, view);

                    ElementId[] regionTypeIds;
                    if (mode == VisualizationMode.STI)
                        regionTypeIds = EnsureStiFilledRegionTypes(doc, minVal, maxVal);
                    else if (isPerBand)
                        regionTypeIds = EnsureBandFilledRegionTypes(doc, minVal, maxVal, octaveBandIdx);
                    else
                        regionTypeIds = EnsureFilledRegionTypes(doc, minVal, maxVal);
                    // SPL_A and C80 reuse the broadband FilledRegionTypes (same color ramp)

                    int created = 0;
                    ElementId invisibleStyle = GetInvisibleLinesStyleId(doc);

                    for (int band = 0; band < numBands; band++)
                    {
                        ElementId typeId = regionTypeIds[band];
                        if (typeId == ElementId.InvalidElementId) continue;
                        created += CreateBand(doc, view, typeId, invisibleStyle, plan, band);
                    }

                    if (created == 0)
                        throw new InvalidOperationException("No heatmap region could be created in this view (details in the log).");
                    tx.Commit();
                    IO.FileLogger.Log($"Heatmap drawn: {output.Results.Count} points, {created} filled regions, {clock.ElapsedMilliseconds} ms");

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
                }
            }
        }

        // -----------------------------------------------------------------------
        // FilledRegionType management
        // -----------------------------------------------------------------------

        /// <summary>Deletes the SoundCalcs regions of this view only: other views keep their heatmaps.</summary>
        private static void ClearOldRegions(Document doc, View view)
        {
            HashSet<ElementId> scTypeIds = GetSoundCalcsRegionTypeIds(doc);
            if (scTypeIds.Count == 0) return;

            using (var coll = new FilteredElementCollector(doc, view.Id))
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
