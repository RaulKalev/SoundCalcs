using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;
using SoundCalcs.Domain;
using SoundCalcs.Report;

namespace SoundCalcs.Visualization
{
    /// <summary>Where the plan is on a canvas: right = X · <see cref="Zoom"/> + <see cref="PanX"/>, down = <see cref="PanY"/> − Y · Zoom.</summary>
    public struct PlanOnCanvas
    {
        public double Zoom, PanX, PanY;
        public PlanOnCanvas(double zoom, double panX, double panY) { Zoom = zoom; PanX = panX; PanY = panY; }
        public SKPoint At(Vec2 p) => new SKPoint((float)(p.X * Zoom + PanX), (float)(PanY - p.Y * Zoom));
        public Vec2 World(float x, float y) => new Vec2((x - PanX) / Zoom, (PanY - y) / Zoom);
    }

    /// <summary>A place on the plan that text keeps clear of (a speaker); its size is in canvas units.</summary>
    public struct KeepClear
    {
        public Vec2 At;
        public float HalfWidth, HalfHeight;
    }

    /// <summary>The fonts of plans and reports: the first installed family that reads well (Segoe UI on Windows).</summary>
    public static class PlanFonts
    {
        public static SKTypeface Regular { get; } = Resolve(SKFontStyle.Normal);
        public static SKTypeface Bold { get; } = Resolve(SKFontStyle.Bold);

        static SKTypeface Resolve(SKFontStyle style)
        {
            foreach (string family in new[] { "Segoe UI", "Inter", "DejaVu Sans", "Arial", "Liberation Sans", "Helvetica" })
            {
                SKTypeface tf = SKTypeface.FromFamilyName(family, style);
                if (tf != null && string.Equals(tf.FamilyName, family, StringComparison.OrdinalIgnoreCase)) return tf;
                tf?.Dispose();
            }
            return SKTypeface.FromFamilyName(null, style) ?? SKTypeface.Default;
        }

        public static SKPaint Text(SKTypeface face, float size, SKColor colour) =>
            new SKPaint { Typeface = face, TextSize = size, Color = colour, IsAntialias = true, SubpixelText = true };
    }

    /// <summary>
    /// Draws a <see cref="PlanPicture"/>: colours in steps with isolines, isolines on pale paper, the values as numbers, or which
    /// rooms meet the criteria. The plan viewer, the Revit view, the report and the harness all draw with it. Call
    /// <see cref="DrawSurfaces"/>, draw the walls and speakers, then call <see cref="DrawTexts"/>. <c>unit</c> is the size of a screen
    /// pixel at 100 % in canvas units.
    /// </summary>
    public sealed class PlanPainter : IDisposable
    {
        const float LabelHeight = 8f, LabelEvery = 260f, ValueSize = 10.5f, NameSize = 12f;
        /// <summary>How strong the colours are under the numbers of <see cref="PlanDisplay.Values"/>.</summary>
        internal const byte TintAlpha = 100;
        /// <summary>The calculation points are shown when they are at least this far apart on the screen.</summary>
        const float PointsFrom = 24f;

        static readonly SKColor Ink = new SKColor(0x14, 0x16, 0x1A);
        static readonly SKColor PassInk = new SKColor(0x1B, 0x7A, 0x34), FailInk = new SKColor(0xB3, 0x26, 0x1E), MutedInk = new SKColor(0x6B, 0x70, 0x78);

        sealed class Drawn
        {
            public PlanSurface Surface;
            public Vec2 Origin;                                              // paths are drawn from here, so far-off coordinates stay exact
            public SKPath Outline;
            public readonly List<(SKPath Path, SKColor Colour)> Bands = new List<(SKPath, SKColor)>();
            public readonly List<(SKPath Path, FigureIsoline Line)> Lines = new List<(SKPath, FigureIsoline)>();
        }

        /// <summary>A room's name and notes where they fit.</summary>
        sealed class Name
        {
            public Vec2 At;
            public float HalfWidth, HalfHeight, Size;
            public List<string> Lines;
            public RoomOutcome? Outcome;
            public bool HasTitle;
        }

        readonly List<Drawn> _drawn = new List<Drawn>();
        List<(LineLabel Label, FigureIsoline Line)> _labels;
        List<Name> _names;
        double _placedZoom, _placedUnit;

        public PlanPicture Picture { get; }

        /// <summary>Whether rooms are labelled with their name and range or verdict.</summary>
        public bool ShowsNames { get; set; } = true;

        /// <summary>Whether isolines are drawn over the colours.</summary>
        public bool ShowsLines { get; set; } = true;

        public PlanPainter(PlanPicture picture)
        {
            Picture = picture;
            foreach (PlanSurface s in picture.Surfaces)
            {
                Vec2 o = s.Rings[0][0];
                var d = new Drawn { Surface = s, Origin = o, Outline = Closed(s.Rings, o) };
                if (s.Gaps.Count > 0)
                    using (SKPath gaps = Closed(s.Gaps, o))
                    {
                        SKPath left = d.Outline.Op(gaps, SKPathOp.Difference);
                        if (left != null) { d.Outline.Dispose(); d.Outline = left; }
                    }
                foreach (PlanBand b in s.Bands) d.Bands.Add((Closed(b.Rings, o), Sk(b.Colour)));
                foreach (FigureIsoline l in s.Lines)
                {
                    var path = new SKPath();
                    foreach (List<Vec2> line in l.Lines) path.AddPoly(line.Select(p => Point(p, o)).ToArray(), false);
                    d.Lines.Add((path, l));
                }
                _drawn.Add(d);
            }
        }

        static SKPoint Point(Vec2 p, Vec2 o) => new SKPoint((float)(p.X - o.X), (float)(p.Y - o.Y));
        internal static SKColor Sk(Rgba c) => new SKColor(c.R, c.G, c.B, c.A);

        static SKPath Closed(List<List<Vec2>> rings, Vec2 o)
        {
            var path = new SKPath { FillType = SKPathFillType.EvenOdd };
            foreach (List<Vec2> r in rings) if (r.Count >= 3) path.AddPoly(r.Select(p => Point(p, o)).ToArray(), true);
            return path;
        }

        // ------------------------------------------------------------------ colours and lines

        /// <summary>
        /// Draws the rooms' colours, isolines and calculation points. <paramref name="opacity"/> is that of the colours only: lines
        /// stay as strong.
        /// </summary>
        public void DrawSurfaces(SKCanvas canvas, PlanOnCanvas view, PlanDisplay display, float unit, double opacity = 1)
        {
            bool colours = display != PlanDisplay.Isolines;
            using (var fill = new SKPaint { IsAntialias = true })
            {
                // One layer for all: colours lie over each other and must not add up when seen through
                bool layer = opacity < 1;
                if (layer) using (var p = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(255 * opacity)) }) canvas.SaveLayer(p);
                foreach (Drawn d in _drawn)
                {
                    int saved = Place(canvas, view, d.Origin);
                    if (display == PlanDisplay.Isolines || display == PlanDisplay.Values)
                    {
                        fill.Color = Sk(ColourBands.Paper);
                        canvas.DrawPath(d.Outline, fill);
                    }
                    if (colours)
                    {
                        byte alpha = display == PlanDisplay.Values ? TintAlpha : (byte)255;
                        canvas.ClipPath(d.Outline, SKClipOperation.Intersect, true);
                        // In a layer the edge is smoothed once, for the finished colours; else the lower ones show through at it
                        using (var p = new SKPaint { Color = SKColors.White.WithAlpha(alpha) }) canvas.SaveLayer(p);
                        canvas.DrawColor(Sk(d.Surface.Lowest));
                        foreach (var b in d.Bands) { fill.Color = b.Colour; canvas.DrawPath(b.Path, fill); }
                    }
                    canvas.RestoreToCount(saved);
                }
                if (layer) canvas.Restore();
            }

            if (ShowsLines && display != PlanDisplay.Values)
                using (var line = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Butt })
                    foreach (Drawn d in _drawn)
                    {
                        int saved = Place(canvas, view, d.Origin);
                        foreach (var l in d.Lines)
                        {
                            line.StrokeWidth = (float)((l.Line.IsStrong ? 2f : 1f) * unit / view.Zoom);
                            line.Color = colours && l.Line.IsOnDark ? SKColors.White : Ink;
                            canvas.DrawPath(l.Path, line);
                        }
                        canvas.RestoreToCount(saved);
                    }
            if (display != PlanDisplay.Values) DrawPoints(canvas, view, unit);
        }

        static int Place(SKCanvas c, PlanOnCanvas v, Vec2 origin)
        {
            int saved = c.Save();
            c.Translate((float)(origin.X * v.Zoom + v.PanX), (float)(v.PanY - origin.Y * v.Zoom));
            c.Scale((float)v.Zoom, -(float)v.Zoom);
            return saved;
        }

        /// <summary>The calculation points, once the plan is large enough: they show how much of the picture was calculated.</summary>
        void DrawPoints(SKCanvas canvas, PlanOnCanvas view, float unit)
        {
            if (Picture.Spacing * view.Zoom < PointsFrom * unit) return;
            SKRect seen = canvas.LocalClipBounds;
            SKPoint[] points = _drawn.SelectMany(d => d.Surface.Values).Where(v => !double.IsNaN(v.Value)).Select(v => view.At(v.Position)).Where(seen.Contains).ToArray();
            using (var dot = new SKPaint { IsAntialias = true, Color = Ink.WithAlpha(80), StrokeWidth = 2.2f * unit, StrokeCap = SKStrokeCap.Round })
                canvas.DrawPoints(SKPointMode.Points, points, dot);
        }

        /// <summary>
        /// Draws what lies partly on the coloured rooms and partly beside them (walls) once for each, in the ink that shows there.
        /// </summary>
        public void OnAndBeside(SKCanvas canvas, PlanOnCanvas view, SKColor beside, Action<SKColor> draw)
        {
            using (var surfaces = new SKPath())
            {
                foreach (Drawn d in _drawn)
                {
                    // Down the canvas is minus Y
                    var place = new SKMatrix((float)view.Zoom, 0, (float)(d.Origin.X * view.Zoom + view.PanX), 0, -(float)view.Zoom, (float)(view.PanY - d.Origin.Y * view.Zoom), 0, 0, 1);
                    surfaces.AddPath(d.Outline, ref place);
                }
                foreach (bool on in new[] { true, false })
                {
                    int saved = canvas.Save();
                    canvas.ClipPath(surfaces, on ? SKClipOperation.Intersect : SKClipOperation.Difference, true);
                    draw(on ? Ink : beside);
                    canvas.RestoreToCount(saved);
                }
            }
        }

        // ------------------------------------------------------------------ text

        /// <summary>
        /// Draws the values along the isolines or at the points, and the rooms' names. While <paramref name="isMoving"/> they keep
        /// their places in the rooms.
        /// </summary>
        public void DrawTexts(SKCanvas canvas, PlanOnCanvas view, PlanDisplay display, float unit, IEnumerable<KeepClear> keepClear = null, bool isMoving = false)
        {
            // Where they go depends on the zoom only, so moving the plan does not make them jump
            if (_labels == null || !isMoving && (_placedZoom != view.Zoom || _placedUnit != unit))
            {
                List<KeepClear> clear = keepClear?.ToList() ?? new List<KeepClear>();
                _names = ShowsNames ? PlaceNames(view.Zoom, unit, clear) : new List<Name>();
                _labels = PlaceLabels(view.Zoom, unit, clear.Concat(_names.Select(n => new KeepClear { At = n.At, HalfWidth = n.HalfWidth, HalfHeight = n.HalfHeight })).ToList());
                _placedZoom = view.Zoom;
                _placedUnit = unit;
            }
            if (display == PlanDisplay.Values) DrawValues(canvas, view, unit, keepClear?.ToList() ?? new List<KeepClear>());
            else if (ShowsLines) DrawLabels(canvas, view, display != PlanDisplay.Isolines, unit);
            // The numbers say it all, and names would hide some of them
            if (display != PlanDisplay.Values) DrawNames(canvas, view, unit);
        }

        void DrawLabels(SKCanvas canvas, PlanOnCanvas view, bool colours, float unit)
        {
            using (var dark = new SKPath())
            using (var light = new SKPath())
            {
                SKRect seen = canvas.LocalClipBounds;
                seen.Inflate(40 * unit, 40 * unit);
                foreach (var l in _labels)
                {
                    SKPoint at = view.At(l.Label.At);
                    if (seen.Contains(at)) Write(colours && l.Line.IsOnDark ? light : dark, l.Line.Label, at, LabelHeight * unit, -l.Label.Angle);
                }
                using (var ink = Pen(1.1f * unit, Ink)) canvas.DrawPath(dark, ink);
                using (var ink = Pen(1.1f * unit, SKColors.White)) canvas.DrawPath(light, ink);
            }
        }

        static SKPaint Pen(float width, SKColor colour) => new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, Color = colour, StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round };

        List<(LineLabel, FigureIsoline)> PlaceLabels(double zoom, float unit, List<KeepClear> clear)
        {
            var labels = new List<(LineLabel, FigureIsoline)>();
            var taken = new List<(Vec2 At, double Radius, string Text)>();
            double height = LabelHeight * unit / zoom;
            foreach (Drawn d in _drawn)
                // The highest first: their lines are the shortest and have the fewest places
                foreach (FigureIsoline l in Enumerable.Reverse(d.Surface.Lines))
                {
                    double width = StrokeFont.Width(l.Label) * height;
                    foreach (List<Vec2> line in l.Lines)
                        foreach (LineLabel label in LineLabels.Along(line, width, height, LabelEvery * unit / zoom, (p, end) =>
                            Holds(d.Surface, p, end, height / 2)
                            && !taken.Any(t => Vec2.Distance(t.At, p) < t.Radius + width / 2 + (t.Text == l.Label ? LabelEvery * 0.2 * unit / zoom : 0))
                            && !clear.Any(k => Math.Abs(k.At.X - p.X) < k.HalfWidth / zoom + Math.Abs(end.X) + height / 2 && Math.Abs(k.At.Y - p.Y) < k.HalfHeight / zoom + Math.Abs(end.Y) + height / 2)))
                        {
                            labels.Add((label, l));
                            taken.Add((label.At, width / 2 + height * 0.5, l.Label));
                        }
                }
            return labels;
        }

        /// <summary>Whether a label is on the surface with all four corners.</summary>
        static bool Holds(PlanSurface s, Vec2 at, Vec2 end, double halfHeight)
        {
            Vec2 up = new Vec2(-end.Y, end.X).Normalized() * halfHeight;
            return s.Contains(at + end + up) && s.Contains(at + end - up) && s.Contains(at - end + up) && s.Contains(at - end - up);
        }

        /// <summary>Adds a number to a path, its middle at <paramref name="at"/>.</summary>
        static void Write(SKPath path, string text, SKPoint at, float height, double angle)
        {
            double cos = Math.Cos(angle) * height, sin = Math.Sin(angle) * height, left = StrokeFont.Width(text) / 2;
            foreach (List<Vec2> stroke in StrokeFont.Strokes(text))
                path.AddPoly(stroke.Select(p =>
                {
                    double x = p.X - left, y = 0.5 - p.Y;
                    return new SKPoint((float)(at.X + x * cos - y * sin), (float)(at.Y + x * sin + y * cos));
                }).ToArray(), false);
        }

        // ------------------------------------------------------------------ values at the points

        /// <summary>Every how many points of a room a value is written, so that they do not run into each other.</summary>
        public static int ValueStep(PlanSurface surface, double zoom, float unit)
        {
            using (SKPaint text = PlanFonts.Text(PlanFonts.Regular, ValueSize * unit, Ink))
            {
                double widest = surface.Values.Max(v => v.Text.Length) * text.MeasureText("0") + 4 * unit, height = ValueSize * 1.3 * unit;
                return Math.Max(1, (int)Math.Ceiling(Math.Max(widest, height) / Math.Max(surface.Spacing * zoom, 0.01) - 1e-3));
            }
        }

        void DrawValues(SKCanvas canvas, PlanOnCanvas view, float unit, List<KeepClear> clear)
        {
            SKRect seen = canvas.LocalClipBounds;
            seen.Inflate(20 * unit, 10 * unit);
            using (SKPaint text = PlanFonts.Text(PlanFonts.Regular, ValueSize * unit, Ink))
            using (SKPaint bold = PlanFonts.Text(PlanFonts.Bold, ValueSize * unit, Ink))
            using (SKPaint halo = Halo(text, unit))
            using (var back = new SKPaint { Color = SKColors.White.WithAlpha(230), IsAntialias = true })
            using (SKPaint ring = Pen(unit, Ink))
            {
                SKRect Box(FigureValue v)
                {
                    SKPoint at = view.At(v.Position);
                    float half = bold.MeasureText(v.Text) / 2 + 3 * unit, tall = ValueSize * 0.5f * unit + 3 * unit;
                    return new SKRect(at.X - half, at.Y - tall, at.X + half, at.Y + tall);
                }
                // The lowest and the highest of each room are written first, with a ring round them; those of the larger room where two
                // would lie over each other (both show closer up)
                var marked = new List<(FigureValue Value, SKRect Box)>();
                foreach (FigureValue v in _drawn.OrderByDescending(d => d.Surface.Values.Count).SelectMany(d => d.Surface.Values).Where(v => v.Text.Length > 0 && (v.IsMin || v.IsMax)))
                {
                    SKRect box = Box(v);
                    if (box.IntersectsWith(seen) && !marked.Any(m => m.Box.IntersectsWith(box))) marked.Add((v, box));
                }
                // Numbers of one room never meet, those of two rooms can
                var others = marked.Select(m => m.Box).ToList();
                foreach (Drawn d in _drawn)
                {
                    List<FigureValue> values = d.Surface.Values.Where(v => v.Text.Length > 0).ToList();
                    if (values.Count == 0) continue;
                    int step = ValueStep(d.Surface, view.Zoom, unit), c0 = values.Min(v => v.Col), r0 = values.Min(v => v.Row);
                    // As far from the walls on both sides
                    c0 += (values.Max(v => v.Col) - c0) % step / 2;
                    r0 += (values.Max(v => v.Row) - r0) % step / 2;
                    var mine = new List<SKRect>();
                    foreach (FigureValue v in values)
                    {
                        SKPoint at = view.At(v.Position);
                        if (v.IsMin || v.IsMax || (v.Col - c0) % step != 0 || (v.Row - r0) % step != 0 || !seen.Contains(at)) continue;
                        float half = text.MeasureText(v.Text) / 2;
                        var box = new SKRect(at.X - half, at.Y - ValueSize * 0.5f * unit, at.X + half, at.Y + ValueSize * 0.5f * unit);
                        if (others.Any(o => o.IntersectsWith(box))) continue;
                        mine.Add(box);
                        // Over a wall or a speaker
                        if (!Holds(d.Surface, v.Position, new Vec2(half / view.Zoom, 0), 0) || clear.Any(k => Math.Abs(view.At(k.At).X - at.X) < k.HalfWidth + half && Math.Abs(view.At(k.At).Y - at.Y) < k.HalfHeight))
                            canvas.DrawText(v.Text, at.X - half, at.Y + ValueSize * 0.36f * unit, halo);
                        canvas.DrawText(v.Text, at.X - half, at.Y + ValueSize * 0.36f * unit, text);
                    }
                    others.AddRange(mine);
                }
                foreach (var m in marked)
                {
                    canvas.DrawRoundRect(m.Box, m.Box.Height / 2, m.Box.Height / 2, back);
                    canvas.DrawRoundRect(m.Box, m.Box.Height / 2, m.Box.Height / 2, ring);
                    canvas.DrawText(m.Value.Text, m.Box.MidX - bold.MeasureText(m.Value.Text) / 2, m.Box.MidY + ValueSize * 0.36f * unit, bold);
                }
            }
        }

        // ------------------------------------------------------------------ names

        List<Name> PlaceNames(double zoom, float unit, List<KeepClear> clear)
        {
            var names = new List<Name>();
            foreach (Drawn d in _drawn)
            {
                PlanSurface s = d.Surface;
                if (s.Name.Length == 0 || s.NameAt.Count == 0) continue;
                // As much of it as there is place for: all, then the range or verdict, then that in small
                var tries = new List<(List<string> Lines, bool HasTitle, float Size)>();
                void Try(IEnumerable<string> lines, bool title, float size) { tries.Add((lines.ToList(), title, size)); }
                foreach (float size in new[] { NameSize, NameSize * 0.85f })
                    Try(new[] { s.Name }.Concat(s.Notes), true, size);
                if (s.Notes.Count > 1) Try(new[] { s.Name, s.Notes[0] }, true, NameSize * 0.85f);
                Try(s.Notes.Take(1), false, NameSize * 0.85f);
                Name found = null;
                foreach (var t in tries)
                {
                    float w = 0, h = t.Lines.Count * t.Size * 1.25f * unit;
                    for (int i = 0; i < t.Lines.Count; i++)
                        using (SKPaint p = PlanFonts.Text(i == 0 ? PlanFonts.Bold : PlanFonts.Regular, (i == 0 ? t.Size : t.Size * 0.92f) * unit, Ink))
                            w = Math.Max(w, p.MeasureText(t.Lines[i]) + (HasBadge(s.Outcome, t.HasTitle, i) ? t.Size * 1.3f * unit : 0));
                    double halfW = (w / 2 + 3 * unit) / zoom, halfH = (h / 2 + 2 * unit) / zoom;
                    bool Fits(Vec2 at) => new[] { -1.0, 0, 1 }.All(x => new[] { -1.0, 0, 1 }.All(y => PlanPicture.Inside(s.Rings, new Vec2(at.X + x * halfW, at.Y + y * halfH))));
                    bool Clear(Vec2 at) => !clear.Any(k => Math.Abs(k.At.X - at.X) < k.HalfWidth / zoom + halfW && Math.Abs(k.At.Y - at.Y) < k.HalfHeight / zoom + halfH);
                    // Beside a speaker rather than on it, when the room allows
                    List<Vec2> places = s.NameAt.Concat(s.NameAt.Take(1).SelectMany(a => new[] { 1.0, -1, 2, -2 }.Select(n => new Vec2(a.X, a.Y + n * (halfH + 10 * unit / zoom))))).Where(Fits).ToList();
                    if (places.Count == 0) continue;
                    int free = places.FindIndex(Clear);
                    found = new Name { At = places[Math.Max(0, free)], HalfWidth = (float)(halfW * zoom), HalfHeight = (float)(halfH * zoom), Size = t.Size, Lines = t.Lines, Outcome = s.Outcome, HasTitle = t.HasTitle };
                    break;
                }
                if (found == null && s.Outcome.HasValue && s.NameAt.Any(a => PlanPicture.Inside(s.Rings, a)))   // too small for a word: only the mark
                    found = new Name { At = s.NameAt.Last(a => PlanPicture.Inside(s.Rings, a)), HalfWidth = 7 * unit, HalfHeight = 7 * unit, Size = NameSize, Lines = new List<string>(), Outcome = s.Outcome };
                if (found != null) names.Add(found);
            }
            return names;
        }

        static SKPaint Halo(SKPaint text, float unit)
        {
            SKPaint halo = text.Clone();
            halo.Style = SKPaintStyle.Stroke;
            halo.StrokeWidth = 3 * unit;
            halo.StrokeJoin = SKStrokeJoin.Round;
            halo.Color = SKColors.White.WithAlpha(215);
            return halo;
        }

        /// <summary>The verdict's mark stands before the verdict: the line under the name.</summary>
        static bool HasBadge(RoomOutcome? outcome, bool hasTitle, int line) => outcome.HasValue && line == (hasTitle ? 1 : 0);

        void DrawNames(SKCanvas canvas, PlanOnCanvas view, float unit)
        {
            foreach (Name n in _names)
            {
                SKPoint at = view.At(n.At);
                SKColor verdict = n.Outcome == RoomOutcome.Pass ? PassInk : n.Outcome == RoomOutcome.Fail ? FailInk : MutedInk;
                if (n.Lines.Count == 0) { Badge(canvas, n.Outcome.Value, at, 6 * unit, verdict); continue; }
                float row = n.Size * 1.25f * unit, y = at.Y - n.Lines.Count * row / 2;
                for (int i = 0; i < n.Lines.Count; i++, y += row)
                {
                    bool first = i == 0, badge = HasBadge(n.Outcome, n.HasTitle, i);
                    using (SKPaint p = PlanFonts.Text(first || badge ? PlanFonts.Bold : PlanFonts.Regular, (first ? n.Size : n.Size * 0.92f) * unit, badge ? verdict : Ink))
                    using (SKPaint halo = Halo(p, unit))
                    {
                        float w = p.MeasureText(n.Lines[i]), mark = badge ? n.Size * 1.3f * unit : 0, x = at.X - (w + mark) / 2 + mark, baseline = y + row / 2 + p.TextSize * 0.36f;
                        canvas.DrawText(n.Lines[i], x, baseline, halo);
                        canvas.DrawText(n.Lines[i], x, baseline, p);
                        if (badge) Badge(canvas, n.Outcome.Value, new SKPoint(x - mark + n.Size * 0.5f * unit, y + row / 2), n.Size * 0.5f * unit, verdict);
                    }
                }
            }
        }

        /// <summary>A tick, a cross or a dash in a disc, so the verdict can be read without its colour.</summary>
        internal static void Badge(SKCanvas canvas, RoomOutcome outcome, SKPoint c, float r, SKColor colour)
        {
            using (var disc = new SKPaint { Color = colour, IsAntialias = true })
            using (var ring = Pen(r * 0.3f, SKColors.White))
            using (var mark = Pen(r * 0.28f, SKColors.White))
            using (var path = new SKPath())
            {
                canvas.DrawCircle(c, r * 1.1f, ring);
                canvas.DrawCircle(c, r, disc);
                float a = r * 0.42f;
                if (outcome == RoomOutcome.Pass) { path.MoveTo(c.X - a * 1.1f, c.Y); path.LineTo(c.X - a * 0.25f, c.Y + a * 0.85f); path.LineTo(c.X + a * 1.15f, c.Y - a * 0.8f); }
                else if (outcome == RoomOutcome.Fail) { path.MoveTo(c.X - a, c.Y - a); path.LineTo(c.X + a, c.Y + a); path.MoveTo(c.X + a, c.Y - a); path.LineTo(c.X - a, c.Y + a); }
                else { path.MoveTo(c.X - a, c.Y); path.LineTo(c.X + a, c.Y); }
                canvas.DrawPath(path, mark);
            }
        }

        public void Dispose()
        {
            foreach (Drawn d in _drawn)
            {
                d.Outline.Dispose();
                foreach (var b in d.Bands) b.Path.Dispose();
                foreach (var l in d.Lines) l.Path.Dispose();
            }
            _drawn.Clear();
        }
    }
}
