using System;
using System.IO;
using SkiaSharp;
using SoundCalcs.Domain;
using SoundCalcs.Report;
using SoundCalcs.Report.Pdf;

namespace SoundCalcs.Harness
{
    /// <summary>
    /// The polar diagrams of the speakers that come with SoundCalcs on one picture, as the library window draws them: a
    /// mistyped opening angle shows at a glance.
    /// </summary>
    static class LibraryImages
    {
        public static void Write(string path)
        {
            const int columns = 5;
            const float scale = 1.6f, width = 170, gap = 14, title = 12;
            float height = SpeakerPolarPainter.HeightFor(width) + title;
            int rows = (SpeakerCatalogue.All.Count + columns - 1) / columns;
            var colours = new SpeakerPolarColours
            {
                Grid = SKColor.Parse("#C8C8CE"), Text = SKColor.Parse("#5F5F66"), Behind = SKColors.White, Legend = SKColor.Parse("#1D1D1F"), Low = SKColor.Parse("#5F5F66"),
                High = new[] { SKColor.Parse("#257DE0"), SKColor.Parse("#F47230"), SKColor.Parse("#00B894"), SKColor.Parse("#F2A600") }
            };
            var info = new SKImageInfo((int)((columns * (width + gap) + gap) * scale), (int)((rows * (height + gap) + gap) * scale));
            using (SKSurface surface = SKSurface.Create(info))
            using (SKTypeface font = SkiaReportPainter.ResolveTypeface(SKFontStyle.Normal))
            using (var name = new SKPaint { Typeface = font, TextSize = 9, Color = colours.Legend, IsAntialias = true })
            {
                SKCanvas c = surface.Canvas;
                c.Clear(SKColors.White);
                c.Scale(scale);
                for (int i = 0; i < SpeakerCatalogue.All.Count; i++)
                {
                    SpeakerLibraryEntry e = SpeakerCatalogue.All[i];
                    float x = gap + i % columns * (width + gap), y = gap + i / columns * (height + gap);
                    c.DrawText(e.Name, x, y + 7, name);
                    SpeakerPolarPainter.Paint(c, SpeakerPolar.Of(e.Data), SKRect.Create(x, y + title, width, height - title), colours, font);
                }
                using (SKImage image = surface.Snapshot())
                using (SKData data = image.Encode(SKEncodedImageFormat.Png, 100))
                    File.WriteAllBytes(path, data.ToArray());
            }
            Console.WriteLine($"Speaker library: {path} ({SpeakerCatalogue.All.Count} speakers)");
        }
    }
}
