using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;
using SoundCalcs.Domain;
using SoundCalcs.Report;

namespace SoundCalcs.Visualization
{
    /// <summary>A picture for a Revit view and its size in the model.</summary>
    public sealed class SheetImage
    {
        public byte[] Png { get; internal set; }
        /// <summary>Lower left corner, metres. A legend has none: it goes beside the plan.</summary>
        public double X0 { get; internal set; }
        public double Y0 { get; internal set; }
        /// <summary>Metres in the model.</summary>
        public double Width { get; internal set; }
        public double Height { get; internal set; }
    }

    /// <summary>
    /// The result as pictures for a Revit plan view: the plan, see-through so the model's lines stay visible, and its legend.
    /// Lines and text are as large on paper as the view's scale asks for. The harness draws with it too.
    /// </summary>
    public static class PlanSheet
    {
        /// <summary>What the plan viewer draws one pixel large, millimetres on paper: isolines 0.25 mm, room names 3 mm.</summary>
        const double UnitMm = 0.25;
        /// <summary>300 dots per inch on paper, unless the picture would become too large for Revit to handle well.</summary>
        const double PixelsPerMm = 300 / 25.4;
        const double MostPixels = 12e6, LongestSide = 6000;
        /// <summary>The colours let the model's lines through.</summary>
        const double Opacity = 0.72;

        static double Scale(int viewScale) => Math.Max(1, viewScale);

        /// <summary>The plan at 1:<paramref name="viewScale"/>. <paramref name="speakers"/> (metres) are kept clear of text.</summary>
        public static SheetImage Plan(PlanPicture picture, PlanDisplay display, int viewScale, IEnumerable<Vec2> speakers)
        {
            if (picture.Surfaces.Count == 0) return null;
            double unitM = UnitMm / 1000 * Scale(viewScale), margin = 2 * unitM;
            double x0 = picture.Surfaces.Min(s => s.Rings.Min(r => r.Min(p => p.X))) - margin, x1 = picture.Surfaces.Max(s => s.Rings.Max(r => r.Max(p => p.X))) + margin;
            double y0 = picture.Surfaces.Min(s => s.Rings.Min(r => r.Min(p => p.Y))) - margin, y1 = picture.Surfaces.Max(s => s.Rings.Max(r => r.Max(p => p.Y))) + margin;
            double zoom = new[] { PixelsPerMm * 1000 / Scale(viewScale), Math.Sqrt(MostPixels / ((x1 - x0) * (y1 - y0))), LongestSide / Math.Max(x1 - x0, y1 - y0) }.Min();
            int w = Math.Max(1, (int)Math.Round((x1 - x0) * zoom)), h = Math.Max(1, (int)Math.Round((y1 - y0) * zoom));
            // Whole pixels: the picture then covers exactly what it says
            x1 = x0 + w / zoom;
            y1 = y0 + h / zoom;
            float unit = (float)(unitM * zoom);
            var view = new PlanOnCanvas(zoom, -x0 * zoom, y1 * zoom);
            var clear = (speakers ?? new Vec2[0]).Select(p => new KeepClear { At = p, HalfWidth = 9 * unit, HalfHeight = 9 * unit });
            using (var painter = new PlanPainter(picture))
                return Paint(w, h, canvas =>
                {
                    painter.DrawSurfaces(canvas, view, display, unit, Opacity);
                    painter.DrawTexts(canvas, view, display, unit, clear);
                }, x0, y0, x1 - x0, y1 - y0);
        }

        /// <summary>The legend as large on paper as the plan's text. <paramref name="notes"/> go under the colours.</summary>
        public static SheetImage Legend(PlanPicture picture, PlanDisplay display, int viewScale, string title = null, IEnumerable<string> notes = null)
        {
            float unit = (float)(UnitMm * PixelsPerMm);
            var legend = new LegendPainter(picture, display, title, notes);
            SKSize size = legend.Measure(unit);
            int w = (int)Math.Ceiling(size.Width + 2 * unit), h = (int)Math.Ceiling(size.Height + 2 * unit);
            double m = Scale(viewScale) / (1000 * PixelsPerMm);                 // of a pixel
            return Paint(w, h, canvas =>
            {
                legend.Draw(canvas, unit, unit, unit);
                using (var edge = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 0.6f * unit, Color = legend.Dim, IsAntialias = true })
                    canvas.DrawRoundRect(SKRect.Create(unit, unit, size.Width, size.Height), 6 * unit, 6 * unit, edge);
            }, 0, 0, w * m, h * m);
        }

        static SheetImage Paint(int w, int h, Action<SKCanvas> draw, double x0, double y0, double width, double height)
        {
            // Not premultiplied when saved: PNG keeps the colours of see-through pixels as they are
            using (var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul)))
            {
                using (var canvas = new SKCanvas(bitmap))
                {
                    canvas.Clear(SKColors.Transparent);
                    draw(canvas);
                    canvas.Flush();
                }
                using (SKImage image = SKImage.FromBitmap(bitmap))
                using (SKData data = image.Encode(SKEncodedImageFormat.Png, 100))
                    return new SheetImage { Png = data.ToArray(), X0 = x0, Y0 = y0, Width = width, Height = height };
            }
        }
    }
}
