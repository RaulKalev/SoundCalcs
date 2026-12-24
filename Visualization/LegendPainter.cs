using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;
using SoundCalcs.Report;

namespace SoundCalcs.Visualization
{
    /// <summary>
    /// The legend of a plan as a small panel: what is shown, its colours with their values, and how far apart the calculated
    /// points are. The same in the plan viewer, the Revit view and the harness. Sizes are in screen pixels at 100 %, times
    /// <c>unit</c>.
    /// </summary>
    public sealed class LegendPainter
    {
        const float Pad = 10, TitleSize = 11.5f, TextSize = 11, NoteSize = 10, Swatch = 16, Row = 16, GroupGap = 4;

        readonly string _title;
        readonly List<string> _notes;
        readonly List<LegendEntry> _entries;
        readonly bool _tinted;

        public SKColor Panel = SKColors.White, Text = new SKColor(0x14, 0x16, 0x1A), Dim = new SKColor(0x5F, 0x64, 0x6C);

        /// <param name="title">What the plan shows.</param>
        /// <param name="notes">Lines under the colours, small.</param>
        public LegendPainter(PlanPicture picture, PlanDisplay display, string title = null, IEnumerable<string> notes = null)
        {
            _title = title ?? picture.Title;
            _entries = display == PlanDisplay.Isolines && !picture.IsCriteria ? new List<LegendEntry>() : picture.Legend;
            _tinted = display == PlanDisplay.Values;
            _notes = (notes ?? new string[0]).Where(n => !string.IsNullOrEmpty(n)).ToList();
        }

        /// <summary>Whether an entry begins a new group (another STI category than the one above).</summary>
        bool BeginsGroup(int i) => _entries[i].Note.Length > 0 && (i == 0 || _entries[i - 1].Note != _entries[i].Note);

        public SKSize Measure(float unit) => Lay(null, 0, 0, unit);

        /// <summary>Draws the panel with its upper left corner at (<paramref name="x"/>, <paramref name="y"/>).</summary>
        public SKSize Draw(SKCanvas canvas, float x, float y, float unit) => Lay(canvas, x, y, unit);

        SKSize Lay(SKCanvas canvas, float x, float y, float unit)
        {
            using (SKPaint title = PlanFonts.Text(PlanFonts.Bold, TitleSize * unit, Text))
            using (SKPaint text = PlanFonts.Text(PlanFonts.Regular, TextSize * unit, Text))
            using (SKPaint group = PlanFonts.Text(PlanFonts.Regular, TextSize * unit, Dim))
            using (SKPaint note = PlanFonts.Text(PlanFonts.Regular, NoteSize * unit, Dim))
            {
                float labels = _entries.Count == 0 ? 0 : _entries.Max(e => text.MeasureText(e.Label)), groups = _entries.Count == 0 ? 0 : _entries.Max(e => e.Note.Length == 0 ? 0 : 10 * unit + group.MeasureText(e.Note));
                float inner = new[] { title.MeasureText(_title), _entries.Count == 0 ? 0 : (Swatch + 7) * unit + labels + groups }.Concat(_notes.Select(n => note.MeasureText(n))).Max();
                float rows = _entries.Count * Row + Enumerable.Range(0, _entries.Count).Count(i => i > 0 && BeginsGroup(i)) * GroupGap;
                float height = (Pad + TitleSize + (_entries.Count > 0 ? 8 + rows : 0) + (_notes.Count > 0 ? 5 + _notes.Count * NoteSize * 1.35f : 0) + Pad) * unit;
                var size = new SKSize(inner + 2 * Pad * unit, height);
                if (canvas == null) return size;

                using (var back = new SKPaint { Color = Panel, IsAntialias = true })
                    canvas.DrawRoundRect(SKRect.Create(x, y, size.Width, size.Height), 6 * unit, 6 * unit, back);
                float left = x + Pad * unit, at = y + (Pad + TitleSize) * unit;
                canvas.DrawText(_title, left, at - TitleSize * 0.12f * unit, title);
                at += 8 * unit;
                using (var fill = new SKPaint { IsAntialias = false })
                    for (int i = 0; i < _entries.Count; i++)
                    {
                        if (i > 0 && BeginsGroup(i)) at += GroupGap * unit;
                        var box = SKRect.Create(left, at, Swatch * unit, Row * unit);
                        if (_tinted) { fill.Color = PlanPainter.Sk(ColourBands.Paper); canvas.DrawRect(box, fill); }
                        fill.Color = PlanPainter.Sk(_entries[i].Color).WithAlpha(_tinted ? PlanPainter.TintAlpha : (byte)255);
                        canvas.DrawRect(box, fill);
                        float line = at + (Row / 2 + TextSize * 0.36f) * unit;
                        canvas.DrawText(_entries[i].Label, left + (Swatch + 7) * unit, line, text);
                        if (BeginsGroup(i)) canvas.DrawText(_entries[i].Note, left + (Swatch + 17) * unit + labels, line, group);
                        at += Row * unit;
                    }
                if (_notes.Count > 0) at += (_entries.Count > 0 ? 5 : -3) * unit;
                foreach (string n in _notes)
                {
                    at += NoteSize * 1.35f * unit;
                    canvas.DrawText(n, left, at - NoteSize * 0.3f * unit, note);
                }
                return size;
            }
        }
    }
}
