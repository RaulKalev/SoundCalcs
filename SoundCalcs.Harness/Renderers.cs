using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiaSharp;
using SoundCalcs.Domain;
using SoundCalcs.Report;
using SoundCalcs.UI.ViewModels;
using SoundCalcs.Visualization;

namespace SoundCalcs.Harness
{
    /// <summary>What both pictures of a scenario need: where the plan goes on them, and the PNG file.</summary>
    static class Pictures
    {
        public static List<Vec2> ContentPoints(AcousticJobInput input, AcousticJobOutput output) =>
            input.Walls.SelectMany(w => new[] { w.Start, w.End })
                .Concat(input.Sources.Select(s => new Vec2(s.Position.X, s.Position.Y)))
                .Concat(output.Results.Select(r => new Vec2(r.Position.X, r.Position.Y))).DefaultIfEmpty(Vec2.Zero).ToList();

        /// <summary>The whole plan in the middle of a rectangle (as AcousticViewerControl.FitView).</summary>
        public static PlanOnCanvas Fit(List<Vec2> points, SKRect into)
        {
            double x0 = points.Min(p => p.X), x1 = points.Max(p => p.X), y0 = points.Min(p => p.Y), y1 = points.Max(p => p.Y);
            double zoom = Math.Min(into.Width / Math.Max(x1 - x0, 0.1), into.Height / Math.Max(y1 - y0, 0.1));
            return new PlanOnCanvas(zoom, into.MidX - (x0 + x1) / 2 * zoom, into.MidY + (y0 + y1) / 2 * zoom);
        }

        public static void Save(string path, int width, int height, SKColor paper, Action<SKCanvas> draw)
        {
            using (var bitmap = new SKBitmap(width, height))
            {
                using (var canvas = new SKCanvas(bitmap)) { canvas.Clear(paper); draw(canvas); }
                using (SKImage image = SKImage.FromBitmap(bitmap))
                using (SKData data = image.Encode(SKEncodedImageFormat.Png, 100))
                using (FileStream file = File.Create(path)) data.SaveTo(file);
            }
        }
    }

    /// <summary>
    /// Draws what the plan viewer (AcousticViewerControl) shows, with the plugin's own <see cref="PlanPainter"/>: the result, its
    /// isolines and room names, and the legend. Walls and speakers are drawn here in the viewer's colours.
    /// </summary>
    public static class ViewerImage
    {
        static readonly SKColor Canvas = new SKColor(0x1A, 0x1A, 0x1C), WallColour = new SKColor(0xAE, 0xB9, 0xC6), Bright = new SKColor(0xF2, 0xF2, 0xF5), Dim = new SKColor(0xA8, 0xA8, 0xB0),
            SpeakerColour = new SKColor(0x1F, 0x6F, 0xE5);
        const float Unit = 1.5f;
        const int Width = 1500, Height = 1080;

        public static void Render(AcousticJobInput input, AcousticJobOutput output, PlanPicture picture, PlanDisplay display, string title, string path)
        {
            LegendPainter legend = Legend(picture, display);
            float legendW = legend.Measure(Unit).Width;
            PlanOnCanvas view = Pictures.Fit(Pictures.ContentPoints(input, output), new SKRect(40 * Unit, 56 * Unit, Width - legendW - 32 * Unit, Height - 40 * Unit));
            Pictures.Save(path, Width, Height, Canvas, canvas =>
            {
                DrawPlan(canvas, view, picture, display, input);
                legend.Draw(canvas, Width - legendW - 12 * Unit, 36 * Unit, Unit);
                Head(canvas, 0, 0, title, $"Plan viewer, {display}, {output.Results.Count} points");
            });
        }

        /// <summary>
        /// The viewer comparing two layouts: both plans in the same colours, next to or above each other, or the difference map
        /// with rings where speakers stood before. The pictures, the panes and the fit are the plugin's own.
        /// </summary>
        public static void RenderComparison(AreaComparison c, AcousticJobInput input, VisualizationMode mode, bool difference, string path)
        {
            const PlanDisplay display = PlanDisplay.Colours;
            const float gap = 2;
            var (now, other) = difference ? (PlanPicture.OfDifference(input, c, mode), null) : PlanPicture.SideBySide(input, c, mode);
            LegendPainter legend = Legend(now, display);
            SKSize panel = legend.Measure(Unit);
            List<Vec2> points = Pictures.ContentPoints(input, c.Output);
            if (!difference) points.AddRange(Pictures.ContentPoints(c.OtherInput, c.OtherOutput));
            double x0 = points.Min(p => p.X), x1 = points.Max(p => p.X), y0 = points.Min(p => p.Y), y1 = points.Max(p => p.Y);
            bool beside = HeatmapMath.SplitSideBySide(x1 - x0, y1 - y0, Width, Height, gap);
            float w = difference || !beside ? Width : (Width - gap) / 2, h = difference || beside ? Height : (Height - gap) / 2;
            var fit = HeatmapMath.FitClearOfLegend(x1 - x0, y1 - y0, w, h, 28 * Unit, 60 * Unit, 44 * Unit, panel.Width + 10 * Unit, panel.Height + 10 * Unit);
            var view = new PlanOnCanvas(fit.Scale, fit.X - (x0 + x1) / 2 * fit.Scale, fit.Y + (y0 + y1) / 2 * fit.Scale);

            Pictures.Save(path, Width, Height, Canvas, canvas =>
            {
                void Pane(float left, float top, PlanPicture picture, AcousticJobInput job, string name, string what)
                {
                    int saved = canvas.Save();
                    canvas.ClipRect(SKRect.Create(left, top, w, h));
                    canvas.Translate(left, top);
                    DrawPlan(canvas, view, picture, display, job, difference ? c.Changes.Moved.Select(m => m.From).Concat(c.Changes.Removed) : null);
                    Head(canvas, 0, 0, name, what);
                    canvas.RestoreToCount(saved);
                }
                if (difference) Pane(0, 0, now, input, $"Change from {c.OtherName} to {c.Name}", $"{c.DifferenceSummary(mode).Average}. {c.DifferenceSummary(mode).Shares}");
                else
                {
                    Pane(0, 0, other, c.OtherInput, c.OtherName, $"{c.OtherOutput.Results.Count} points");
                    Pane(beside ? w + gap : 0, beside ? 0 : h + gap, now, input, c.Name, $"{c.Output.Results.Count} points");
                    using (var line = new SKPaint { Color = Dim }) canvas.DrawRect(beside ? SKRect.Create(w, 0, gap, Height) : SKRect.Create(0, h, Width, gap), line);
                }
                legend.Draw(canvas, Width - panel.Width - 10 * Unit, 10 * Unit, Unit);
            });
        }

        /// <summary>
        /// Where suggested speakers were placed: the ceilings' tiles, what is in them, and each speaker with the ring it was suggested at.
        /// </summary>
        public static void RenderPlacement(AcousticJobInput input, IEnumerable<(RoomPolygon Room, TileGrid Tiles)> ceilings, IEnumerable<CeilingItem> items,
            IEnumerable<Vec3> suggested, IEnumerable<Vec3> placed, string title, string path)
        {
            PlanOnCanvas view = Pictures.Fit(input.Walls.SelectMany(w => new[] { w.Start, w.End }).ToList(), new SKRect(40 * Unit, 56 * Unit, Width - 40 * Unit, Height - 40 * Unit));
            Pictures.Save(path, Width, Height, Canvas, canvas =>
            {
                using (var line = new SKPaint { Color = new SKColor(0x55, 0x55, 0x5E), StrokeWidth = Unit, IsAntialias = true })
                    foreach (var (room, t) in ceilings)
                    {
                        using (var outline = new SKPath())
                        {
                            outline.AddPoly(room.Vertices.Select(view.At).ToArray());
                            int saved = canvas.Save();
                            canvas.ClipPath(outline, SKClipOperation.Intersect, true);
                            for (int i = -200; i <= 200; i++)
                            {
                                canvas.DrawLine(view.At(t.ToWorld(i * t.SizeAlong, -100)), view.At(t.ToWorld(i * t.SizeAlong, 100)), line);
                                canvas.DrawLine(view.At(t.ToWorld(-100, i * t.SizeAcross)), view.At(t.ToWorld(100, i * t.SizeAcross)), line);
                            }
                            canvas.RestoreToCount(saved);
                        }
                    }
                using (var item = new SKPaint { Color = new SKColor(0xC9, 0xB4, 0x58, 0xA0) })
                    foreach (CeilingItem i in items)
                    {
                        SKPoint a = view.At(i.Min), b = view.At(i.Max);
                        canvas.DrawRect(new SKRect(a.X + 2, b.Y + 2, b.X - 2, a.Y - 2), item);
                    }
                using (var wall = new SKPaint { Color = WallColour, StrokeWidth = 3 * Unit, IsAntialias = true })
                    foreach (ComputeWall w in input.Walls) canvas.DrawLine(view.At(w.Start), view.At(w.End), wall);
                float r = 6 * Unit;
                using (var ring = new SKPaint { Color = Bright, Style = SKPaintStyle.Stroke, StrokeWidth = Unit, IsAntialias = true })
                using (var fill = new SKPaint { Color = SpeakerColour, IsAntialias = true })
                    foreach (var (from, to) in suggested.Zip(placed, (a, b) => (view.At(new Vec2(a.X, a.Y)), view.At(new Vec2(b.X, b.Y)))))
                    {
                        canvas.DrawLine(from, to, ring);
                        canvas.DrawCircle(from, r, ring);
                        canvas.DrawCircle(to, r, fill);
                    }
                Head(canvas, 0, 0, title, "Rings: as suggested. Blue: as placed. Yellow: luminaires.");
            });
        }

        static LegendPainter Legend(PlanPicture picture, PlanDisplay display) =>
            new LegendPainter(picture, display, null, new[] { string.Format(new ReportText(ReportLanguage.English).PointsEvery, picture.Spacing) })
                { Panel = new SKColor(0x24, 0x24, 0x27, 0xE0), Text = Bright, Dim = Dim };

        static void Head(SKCanvas canvas, float x, float y, string title, string what)
        {
            using (SKPaint head = PlanFonts.Text(PlanFonts.Bold, 13 * Unit, Bright)) canvas.DrawText(title, x + 12 * Unit, y + 20 * Unit, head);
            using (SKPaint text = PlanFonts.Text(PlanFonts.Regular, 10 * Unit, Dim)) canvas.DrawText(what, x + 12 * Unit, y + 36 * Unit, text);
        }

        /// <summary>The picture, walls and speakers of one plan; <paramref name="former"/> are speakers of the other layout that are gone from there.</summary>
        static void DrawPlan(SKCanvas canvas, PlanOnCanvas view, PlanPicture picture, PlanDisplay display, AcousticJobInput input, IEnumerable<Vec3> former = null)
        {
            List<Vec3> gone = former?.ToList() ?? new List<Vec3>();
            using (var painter = new PlanPainter(picture))
            {
                painter.DrawSurfaces(canvas, view, display, Unit);
                painter.OnAndBeside(canvas, view, WallColour, ink =>
                {
                    using (var wall = new SKPaint { Color = ink, StrokeWidth = 2 * Unit, IsAntialias = true })
                        foreach (ComputeWall w in input.Walls) canvas.DrawLine(view.At(w.Start), view.At(w.End), wall);
                });
                float r = 8 * Unit;
                using (var fill = new SKPaint { Color = SpeakerColour, IsAntialias = true })
                using (var ring = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f * Unit, IsAntialias = true })
                using (var aim = new SKPaint { Color = SpeakerColour, Style = SKPaintStyle.Stroke, StrokeWidth = 2 * Unit, IsAntialias = true })
                {
                    foreach (Vec3 p in gone)
                    {
                        canvas.DrawCircle(view.At(new Vec2(p.X, p.Y)), r * 0.75f, ring);
                        canvas.DrawCircle(view.At(new Vec2(p.X, p.Y)), r * 0.75f, aim);
                    }
                    foreach (ComputeSource s in input.Sources)
                    {
                        SKPoint at = view.At(new Vec2(s.Position.X, s.Position.Y));
                        double h = Math.Sqrt(s.FacingDirection.X * s.FacingDirection.X + s.FacingDirection.Y * s.FacingDirection.Y);
                        if (h > 0.15) canvas.DrawLine(at, new SKPoint(at.X + (float)(s.FacingDirection.X / h) * r * 2.5f, at.Y - (float)(s.FacingDirection.Y / h) * r * 2.5f), aim);
                        canvas.DrawCircle(at, r * 0.75f, fill);
                        canvas.DrawCircle(at, r * 0.75f, ring);
                    }
                }
                painter.DrawTexts(canvas, view, display, Unit, input.Sources.Select(s => s.Position).Concat(gone).Select(p => new KeepClear { At = new Vec2(p.X, p.Y), HalfWidth = r, HalfHeight = r }));
            }
        }
    }

    /// <summary>
    /// Draws what FilledRegionRenderer puts into a Revit plan view: the pictures of <see cref="PlanSheet"/>, see-through over the
    /// plan's own lines, with the legend beside it. Returns the pictures.
    /// </summary>
    public static class RevitImage
    {
        const int Width = 1500, Height = 1080;

        public static (SheetImage Plan, SheetImage Legend) Render(AcousticJobInput input, AcousticJobOutput output, PlanPicture picture, PlanDisplay display, string title, string path)
        {
            List<Vec2> content = Pictures.ContentPoints(input, output);
            double longest = Math.Max(content.Max(p => p.X) - content.Min(p => p.X), content.Max(p => p.Y) - content.Min(p => p.Y));
            int scale = longest <= 12 ? 50 : longest <= 40 ? 100 : longest <= 80 ? 200 : 500;
            var text = new ReportText(ReportLanguage.English);
            List<Vec2> suggested = input.Sources.Where(s => s.ElementId < 0).Select(s => new Vec2(s.Position.X, s.Position.Y)).ToList();
            SheetImage plan = PlanSheet.Plan(picture, display, scale, input.Sources.Select(s => new Vec2(s.Position.X, s.Position.Y)), suggested);
            SheetImage legend = PlanSheet.Legend(picture, display, scale, null, new[] { string.Format(text.PointsEvery, picture.Spacing), suggested.Count > 0 ? text.SuggestedDots : "" });
            // Room for the legend at the right, as wide as it is on the same scale
            double x1 = content.Max(p => p.X), y1 = content.Max(p => p.Y), gap = scale * 0.008;
            content.Add(new Vec2(x1 + gap + legend.Width, y1 - legend.Height));
            PlanOnCanvas view = Pictures.Fit(content, new SKRect(30, 60, Width - 30, Height - 30));
            Pictures.Save(path, Width, Height, SKColors.White, canvas =>
            {
                using (var line = new SKPaint { Color = new SKColor(0x20, 0x20, 0x20), StrokeWidth = 2.5f, IsAntialias = true, Style = SKPaintStyle.Stroke })
                {
                    foreach (ComputeWall w in input.Walls) canvas.DrawLine(view.At(w.Start), view.At(w.End), line);
                    foreach (ComputeSource s in input.Sources.Where(s => s.ElementId >= 0)) canvas.DrawCircle(view.At(new Vec2(s.Position.X, s.Position.Y)), 7, line);
                }
                Place(canvas, view, plan, plan.X0, plan.Y0);
                Place(canvas, view, legend, x1 + gap, y1 - legend.Height);
                using (SKPaint head = PlanFonts.Text(PlanFonts.Bold, 20, SKColors.Black)) canvas.DrawText($"{title}, Revit view 1:{scale}, {display}", 16, 30, head);
            });
            return (plan, legend);
        }

        static void Place(SKCanvas canvas, PlanOnCanvas view, SheetImage image, double x, double y)
        {
            using (SKBitmap bitmap = SKBitmap.Decode(image.Png))
            using (var paint = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true })
            {
                SKPoint a = view.At(new Vec2(x, y + image.Height)), b = view.At(new Vec2(x + image.Width, y));
                canvas.DrawBitmap(bitmap, new SKRect(a.X, a.Y, b.X, b.Y), paint);
            }
        }
    }
}
