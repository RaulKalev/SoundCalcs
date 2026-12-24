using System;
using System.Globalization;
using System.Linq;
using SkiaSharp;

namespace SoundCalcs.Report.Pdf
{
    /// <summary>Colours of a polar diagram; the window's follow its theme.</summary>
    public class SpeakerPolarColours
    {
        public SKColor Grid { get; set; }
        public SKColor Text { get; set; }
        public SKColor Legend { get; set; }
        /// <summary>Background, drawn around the labels.</summary>
        public SKColor Behind { get; set; }
        /// <summary>500 Hz.</summary>
        public SKColor Low { get; set; }
        /// <summary>1, 2, 4 and 8 kHz.</summary>
        public SKColor[] High { get; set; }
    }

    /// <summary>
    /// Draws a speaker's polar diagram (<see cref="SpeakerPolar"/>): the axis points up, one ring every 6 dB. A speaker with two
    /// planes shows the horizontal one on the left half and the vertical one on the right.
    /// </summary>
    public static class SpeakerPolarPainter
    {
        /// <summary>Space for the angles around the circle.</summary>
        const float Rim = 13;
        public const float LegendHeight = 16;

        /// <summary>Height for a width; the whole circle is drawn.</summary>
        public static float HeightFor(float width) => width + LegendHeight;

        public static void Paint(SKCanvas c, SpeakerPolar polar, SKRect box, SpeakerPolarColours colours, SKTypeface font)
        {
            float r = Math.Min(box.Width, box.Height - LegendHeight) / 2 - Rim;
            if (r <= 0) return;
            var o = new SKPoint(box.MidX, box.Top + Rim + r);
            SKPoint At(double deg, double db)
            {
                double a = deg * Math.PI / 180, d = Math.Max(0, 1 - db / SpeakerPolar.CentreDb) * r;
                return new SKPoint(o.X + (float)(Math.Sin(a) * d), o.Y - (float)(Math.Cos(a) * d));
            }

            using (var grid = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 0.5f, Color = colours.Grid, IsAntialias = true })
            {
                for (double db = 0; db > SpeakerPolar.CentreDb; db -= SpeakerPolar.RingDb)
                    c.DrawCircle(o, (float)(1 - db / SpeakerPolar.CentreDb) * r, grid);
                for (int g = 0; g < 360; g += 30) c.DrawLine(o, At(g, 0), grid);
            }

            // Where bands coincide (all round at low frequencies, behind the speaker) they take turns along the line, so that
            // none hides the others
            const double same = 0.25;
            const int turn = 3;
            int n = polar.Curves[0].AttenuationDb.Length;
            double[] Db(int curve, int side) => side > 0 && polar.Curves[curve].VerticalDb != null ? polar.Curves[curve].VerticalDb : polar.Curves[curve].AttenuationDb;
            for (int own = 0; own < polar.Curves.Count; own++)
                using (SKPaint line = Line(polar.Curves[own], colours, 1.5f))
                using (var path = new SKPath())
                {
                    foreach (int side in new[] { -1, 1 })
                    {
                        double[] db = Db(own, side);
                        for (int i = 0; i < n - 1; i++)
                        {
                            var together = Enumerable.Range(0, polar.Curves.Count)
                                .Where(k => Math.Abs(Db(k, side)[i] - db[i]) < same && Math.Abs(Db(k, side)[i + 1] - db[i + 1]) < same).ToList();
                            if (together[i / turn % together.Count] != own) continue;
                            SKPoint from = At(side * i * SpeakerPolar.StepDeg, db[i]);
                            if (path.IsEmpty || path.LastPoint != from) path.MoveTo(from);
                            path.LineTo(At(side * (i + 1) * SpeakerPolar.StepDeg, db[i + 1]));
                        }
                    }
                    c.DrawPath(path, line);
                }

            using (SKPaint p = Text(font, 6.6f, colours.Text))
            using (SKPaint halo = Text(font, 6.6f, colours.Behind))
            {
                halo.Style = SKPaintStyle.Stroke;
                halo.StrokeWidth = 2f;
                void Label(string s, float x, float y) { c.DrawText(s, x - p.MeasureText(s) / 2, y, halo); c.DrawText(s, x - p.MeasureText(s) / 2, y, p); }
                foreach (int g in new[] { 0, 30, 60, 90, 120, 150, 180 })
                    foreach (int sign in g % 180 == 0 ? new[] { 1 } : new[] { -1, 1 })
                    {
                        double a = g * sign * Math.PI / 180, d = r + 7;
                        Label(g + "°", o.X + (float)(Math.Sin(a) * (d + 1)), o.Y - (float)(Math.Cos(a) * d) + 2.4f);
                    }
                // Between two rays, where the curves cross them least
                for (double db = 0; db > SpeakerPolar.CentreDb; db -= SpeakerPolar.RingDb)
                {
                    SKPoint at = At(165, db);
                    Label((db < 0 ? "−" + (-db).ToString("0", CultureInfo.InvariantCulture) : "0 dB"), at.X, at.Y + 2.4f);
                }
            }

            if (polar.HasTwoPlanes)
                using (SKPaint p = Text(font, 7f, colours.Legend))
                {
                    // In the corners the circle leaves free
                    const string left = "Horizontal", right = "Vertical";
                    c.DrawText(left, o.X - r - Rim, box.Top + 7, p);
                    c.DrawText(right, o.X + r + Rim - p.MeasureText(right), box.Top + 7, p);
                }

            using (SKPaint p = Text(font, 7f, colours.Legend))
            {
                const float mark = 11, gap = 3, between = 9;
                string Name(int i) => polar.Curves[i].Label + (i == 0 ? " Hz" : "");
                float words = Enumerable.Range(0, polar.Curves.Count).Sum(i => p.MeasureText(Name(i)) + mark + gap) + between * (polar.Curves.Count - 1);
                float x = box.MidX - words / 2, y = o.Y + r + Rim + LegendHeight - 5;
                for (int i = 0; i < polar.Curves.Count; i++)
                {
                    using (SKPaint line = Line(polar.Curves[i], colours, 1.8f)) c.DrawLine(x, y - 2.5f, x + mark, y - 2.5f, line);
                    c.DrawText(Name(i), x + mark + gap, y, p);
                    x += mark + gap + p.MeasureText(Name(i)) + between;
                }
            }
        }

        static SKPaint Line(SpeakerPolarCurve k, SpeakerPolarColours colours, float width)
        {
            return new SKPaint
            {
                Style = SKPaintStyle.Stroke, StrokeWidth = width, IsAntialias = true, StrokeJoin = SKStrokeJoin.Round,
                Color = k.Band < 3 ? colours.Low : colours.High[(k.Band - 3) % colours.High.Length]
            };
        }

        static SKPaint Text(SKTypeface tf, float size, SKColor color) =>
            new SKPaint { Typeface = tf, TextSize = size, Color = color, IsAntialias = true, SubpixelText = true };
    }
}
