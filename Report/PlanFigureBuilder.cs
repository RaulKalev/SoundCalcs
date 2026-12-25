using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using SoundCalcs.Domain;
using SoundCalcs.UI.ViewModels;
using SoundCalcs.Visualization;

namespace SoundCalcs.Report
{
    /// <summary>Builds the plan figures of a report from a job: the same picture as in the viewer and the Revit view.</summary>
    public static class PlanFigureBuilder
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>The whole area: every room, wall and speaker, rooms labelled, optional contour lines.</summary>
        public static PlanFigure ForArea(AcousticJobInput input, AcousticJobOutput output, VisualizationMode mode, bool isolines, ReportText text = null)
        {
            PlanFigure f = Base(input, PlanPicture.Of(input, output, mode, null, null, text));
            f.ShowsIsolines = isolines;
            var extent = new Extent();
            foreach (RoomPolygon r in output.Rooms ?? new List<RoomPolygon>())
                foreach (Vec2 v in r.Vertices) extent.Add(v);
            foreach (ReceiverResult r in output.Results) extent.Add(new Vec2(r.Position.X, r.Position.Y));
            foreach (ComputeSource s in input.Sources) extent.Add(new Vec2(s.Position.X, s.Position.Y));
            extent.Apply(f, 0.6);
            AddRooms(f, output, -1, text);
            return f;
        }

        /// <summary>
        /// One room, cropped to it with a margin: its colours or (<paramref name="values"/>) its values as numbers, with the
        /// walls and speakers around it. Colours mean the same in every room of the area.
        /// </summary>
        public static PlanFigure ForRoom(AcousticJobInput input, AcousticJobOutput output, RoomStatistics room,
            VisualizationMode mode, bool values, bool isolines, ReportText text = null)
        {
            PlanFigure f = Base(input, PlanPicture.Of(input, output, mode, room.RoomIndex, null, text));
            f.Display = values ? PlanDisplay.Values : PlanDisplay.Colours;
            f.ShowsIsolines = isolines;
            RoomPolygon poly = room.RoomIndex >= 0 && room.RoomIndex < output.Rooms.Count ? output.Rooms[room.RoomIndex] : null;
            var extent = new Extent();
            if (poly != null)
                foreach (Vec2 v in poly.Vertices) extent.Add(v);
            foreach (int i in room.ResultIndices)
                extent.Add(new Vec2(output.Results[i].Position.X, output.Results[i].Position.Y));
            extent.Apply(f, 1.0);
            AddRooms(f, output, room.RoomIndex, text);
            return f;
        }

        static PlanFigure Base(AcousticJobInput input, PlanPicture picture)
        {
            var f = new PlanFigure { Mode = picture.Mode, Picture = picture, LegendTitle = picture.Title, Legend = picture.Legend };

            foreach (ComputeWall w in input.Walls ?? new List<ComputeWall>())
                f.Walls.Add(new FigureWall
                {
                    A = w.Start, B = w.End, IsObstacle = w.IsObstacle,
                    IsOpening = w.AbsorptionByBand != null && w.AbsorptionByBand.All(a => a >= 0.999)
                });

            for (int i = 0; i < input.Sources.Count; i++)
            {
                ComputeSource s = input.Sources[i];
                double hx = s.FacingDirection.X, hy = s.FacingDirection.Y, h = Math.Sqrt(hx * hx + hy * hy);
                f.Speakers.Add(new FigureSpeaker
                {
                    Position = new Vec2(s.Position.X, s.Position.Y),
                    Aim = h > 0.01 ? new Vec2(hx / h, hy / h) : (Vec2?)null,
                    Label = SpeakerLabel(i)
                });
            }
            return f;
        }

        /// <summary>Label of the speaker at index <paramref name="i"/> in the job (S1, S2, ...), used in figures and tables.</summary>
        public static string SpeakerLabel(int i) => "S" + (i + 1).ToString(Inv);

        // How far the walls go round a room, which RoomDetector adds to its name; the report has it in a table
        static readonly Regex Enclosure = new Regex(@" \((enclosed|open|partial [^()]*)\)$", RegexOptions.CultureInvariant);
        // The name RoomDetector gives; one from Revit stays as it is there
        static readonly Regex Numbered = new Regex(@"^Room \d+$", RegexOptions.CultureInvariant);

        /// <summary>
        /// A room name as people read it: "Boundary – Room 1 (enclosed)" → "Room 1", and the floor that no walls divide, "Boundary
        /// (enclosed)" → "Whole area". The number stays in every language, so a room of the window is found in the report.
        /// </summary>
        /// <param name="text">The language; null = English.</param>
        public static string RoomDisplayName(string name, ReportText text = null)
        {
            if (string.IsNullOrEmpty(name)) return "";
            name = Enclosure.Replace(name, "");
            if (name == "Boundary" || name == "Whole area") return text?.WholeFloor ?? "Whole area";
            int k = name.IndexOf(" – ", StringComparison.Ordinal);
            if (k > 0 && k + 3 < name.Length) name = name.Substring(k + 3);
            if (text != null && name == "Open area") return text.OpenArea;
            return text != null && Numbered.IsMatch(name) ? text.Room + name.Substring(4) : name;
        }

        static void AddRooms(PlanFigure f, AcousticJobOutput output, int highlight, ReportText text)
        {
            var rooms = output.Rooms ?? new List<RoomPolygon>();
            for (int i = 0; i < rooms.Count; i++)
            {
                RoomPolygon r = rooms[i];
                if (r.Vertices.Count < 3) continue;
                f.Rooms.Add(new FigureRoom
                {
                    Rings = r.Rings().Select(ring => ring.ToList()).ToList(),
                    Label = RoomDisplayName(r.Name, text),
                    LabelAt = ClearOfSpeakers(LabelPoint(r, output, i), r, f.Speakers),
                    Highlight = i == highlight
                });
            }
        }

        /// <summary>
        /// Moves a label point off speakers: when one is within 1.2 m, the first point up or down the room (at a quarter
        /// and a third of its height) that is inside it and clear of every speaker.
        /// </summary>
        static Vec2 ClearOfSpeakers(Vec2 at, RoomPolygon room, List<FigureSpeaker> speakers)
        {
            bool Clear(Vec2 p) => speakers.All(s => Vec2.Distance(s.Position, p) > 1.2);
            if (Clear(at)) return at;
            double h = room.BoundsMax.Y - room.BoundsMin.Y;
            foreach (double k in new[] { 0.25, -0.25, 0.33, -0.33, 0.15, -0.15 })
            {
                var p = new Vec2(at.X, at.Y + k * h);
                if (room.ContainsPoint(p) && Clear(p)) return p;
            }
            return at;
        }

        /// <summary>Where a room's name goes: its centroid if that lies inside, else the mean of its receivers.</summary>
        public static Vec2 LabelPoint(RoomPolygon r, AcousticJobOutput output, int roomIndex)
        {
            double a = 0, cx = 0, cy = 0;
            var v = r.Vertices;
            for (int i = 0; i < v.Count; i++)
            {
                Vec2 p = v[i], q = v[(i + 1) % v.Count];
                double cr = p.X * q.Y - q.X * p.Y;
                a += cr; cx += (p.X + q.X) * cr; cy += (p.Y + q.Y) * cr;
            }
            if (Math.Abs(a) > 1e-9)
            {
                var c = new Vec2(cx / (3 * a), cy / (3 * a));
                if (r.ContainsPoint(c)) return c;
            }
            var mine = output.Results.Where(x => RoomStatisticsCalculator.RoomOf(x, output.Rooms) == roomIndex).ToList();
            if (mine.Count > 0)
            {
                var m = new Vec2(mine.Average(x => x.Position.X), mine.Average(x => x.Position.Y));
                // The mean of an L-shaped room's points can fall outside it: take the point nearest the mean
                if (r.ContainsPoint(m)) return m;
                ReceiverResult best = mine.OrderBy(x => (x.Position.X - m.X) * (x.Position.X - m.X) + (x.Position.Y - m.Y) * (x.Position.Y - m.Y)).First();
                return new Vec2(best.Position.X, best.Position.Y);
            }
            return v.Count > 0 ? v[0] : Vec2.Zero;
        }

        class Extent
        {
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;

            public void Add(Vec2 p)
            {
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
            }

            public void Apply(PlanFigure f, double margin)
            {
                if (minX > maxX) { minX = minY = 0; maxX = maxY = 1; }
                // At least 2 m across, so a one-point room still reads as a plan
                double cx = (minX + maxX) / 2, cy = (minY + maxY) / 2;
                double hw = Math.Max(1.0, (maxX - minX) / 2 + margin), hh = Math.Max(1.0, (maxY - minY) / 2 + margin);
                f.MinX = cx - hw; f.MaxX = cx + hw; f.MinY = cy - hh; f.MaxY = cy + hh;
            }
        }
    }
}
