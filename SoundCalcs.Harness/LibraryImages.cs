using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiaSharp;
using SoundCalcs.Domain;
using SoundCalcs.Report;
using SoundCalcs.Report.Pdf;
using SoundCalcs.Visualization;

namespace SoundCalcs.Harness
{
    /// <summary>
    /// The polar diagrams of the speakers that come with SoundCalcs, one picture for each maker, as the library window draws
    /// them: a mistyped opening angle shows at a glance.
    /// </summary>
    static class LibraryImages
    {
        /// <param name="path">"speaker_library.png" gives "speaker_library_Bosch.png" and so on.</param>
        public static void Write(string path)
        {
            foreach (IGrouping<string, SpeakerLibraryEntry> maker in SpeakerCatalogue.All.GroupBy(e => e.Manufacturer))
                Write(Path.ChangeExtension(path, null) + "_" + maker.Key + ".png", maker.ToList());
        }

        static void Write(string path, List<SpeakerLibraryEntry> speakers)
        {
            const int columns = 8;
            const float scale = 1.4f, width = 170, gap = 14, title = 12;
            float height = SpeakerPolarPainter.HeightFor(width) + title;
            int rows = (speakers.Count + columns - 1) / columns;
            var colours = new SpeakerPolarColours
            {
                Grid = SKColor.Parse("#C8C8CE"), Text = SKColor.Parse("#5F5F66"), Behind = SKColors.White, Legend = SKColor.Parse("#1D1D1F"), Low = SKColor.Parse("#5F5F66"),
                High = new[] { SKColor.Parse("#257DE0"), SKColor.Parse("#F47230"), SKColor.Parse("#00B894"), SKColor.Parse("#F2A600") }
            };
            var info = new SKImageInfo((int)((columns * (width + gap) + gap) * scale), (int)((rows * (height + gap) + gap) * scale));
            using (SKSurface surface = SKSurface.Create(info))
            using (var name = new SKPaint { Typeface = PlanFonts.Regular, TextSize = 9, Color = colours.Legend, IsAntialias = true })
            {
                SKCanvas c = surface.Canvas;
                c.Clear(SKColors.White);
                c.Scale(scale);
                for (int i = 0; i < speakers.Count; i++)
                {
                    SpeakerLibraryEntry e = speakers[i];
                    float x = gap + i % columns * (width + gap), y = gap + i / columns * (height + gap);
                    c.DrawText(e.Name, x, y + 7, name);
                    SpeakerPolarPainter.Paint(c, SpeakerPolar.Of(e.Data), SKRect.Create(x, y + title, width, height - title), colours, PlanFonts.Regular);
                }
                using (SKImage image = surface.Snapshot())
                using (SKData data = image.Encode(SKEncodedImageFormat.Png, 100))
                    File.WriteAllBytes(path, data.ToArray());
            }
            Console.WriteLine($"Speaker library: {path} ({speakers.Count} speakers)");
        }
    }
}
