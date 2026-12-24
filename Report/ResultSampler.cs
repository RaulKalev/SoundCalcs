using System;
using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Domain;
using SoundCalcs.Visualization;

namespace SoundCalcs.Report
{
    /// <summary>
    /// Reads one calculation's results at the points of another, so two layouts can be compared point by point. Copies of
    /// an area share their grid and are read exactly; other grids are interpolated, never through a wall. Revit-free.
    /// </summary>
    public class ResultSampler
    {
        /// <summary>Points this close are the same point (metres).</summary>
        public const double SamePointM = 0.001;

        /// <summary>Points further apart in height belong to other floors.</summary>
        public const double MaxHeightDifferenceM = 1.0;

        /// <summary>How far the nearest point may be, in grid steps: half a cell's diagonal.</summary>
        const double MaxDistanceSteps = 0.7072;

        readonly AcousticJobOutput _source;
        readonly IList<RoomPolygon> _rooms;
        readonly double _spacing;
        readonly int[] _roomOf;
        readonly Dictionary<(int, int), List<int>> _cells = new Dictionary<(int, int), List<int>>();

        /// <param name="source">The calculation to read.</param>
        /// <param name="rooms">Its rooms.</param>
        /// <param name="spacing">Its grid step in metres; 0 = work it out from the points.</param>
        public ResultSampler(AcousticJobOutput source, IList<RoomPolygon> rooms, double spacing = 0)
        {
            _source = source;
            _rooms = rooms ?? new List<RoomPolygon>();
            _spacing = Math.Max(0.01, spacing > 0 ? spacing : HeatmapMath.EstimateGridSpacing(source.Results));
            _roomOf = new int[source.Results.Count];
            for (int i = 0; i < source.Results.Count; i++)
            {
                _roomOf[i] = RoomStatisticsCalculator.RoomOf(source.Results[i], _rooms);
                (int, int) cell = CellOf(source.Results[i].Position);
                if (!_cells.TryGetValue(cell, out List<int> list)) _cells[cell] = list = new List<int>();
                list.Add(i);
            }
        }

        public double Spacing => _spacing;

        (int, int) CellOf(Vec3 p) => ((int)Math.Floor(p.X / _spacing), (int)Math.Floor(p.Y / _spacing));

        /// <summary>
        /// The result at <paramref name="p"/>, or null where the calculation has none. Its RoomIndex is the source's own
        /// room. <paramref name="exact"/> tells whether a point was calculated right there.
        /// </summary>
        public ReceiverResult At(Vec3 p, out bool exact)
        {
            exact = false;
            List<int> near = Near(p);
            if (near.Count == 0) return null;

            foreach (int i in near)
                if (Distance(i, p) <= SamePointM) { exact = true; return WithRoom(_source.Results[i], _roomOf[i]); }

            // Only points of the room p lies in: the level on the other side of a wall says nothing about this side
            int room = -1;
            var at = new Vec2(p.X, p.Y);
            for (int i = 0; i < _rooms.Count && room < 0; i++)
                if (_rooms[i].ContainsPoint(at)) room = i;
            near = near.Where(i => _roomOf[i] == room).ToList();
            if (near.Count == 0) return null;
            int nearest = near.OrderBy(i => Distance(i, p)).First();
            if (Distance(nearest, p) > _spacing * MaxDistanceSteps) return null;

            // The grid cell around p, as far as it was calculated: a corner in a wall is left out and the others count more
            Vec3 o = _source.Results[nearest].Position;
            double dx = p.X - o.X, dy = p.Y - o.Y;
            double sx = dx < 0 ? -_spacing : _spacing, sy = dy < 0 ? -_spacing : _spacing;
            double fx = Math.Abs(dx) / _spacing, fy = Math.Abs(dy) / _spacing;
            var weights = new List<(ReceiverResult R, double W)>();
            double sum = 0;
            for (int k = 0; k < 4; k++)
            {
                bool right = (k & 1) == 1, up = (k & 2) == 2;
                double w = (right ? fx : 1 - fx) * (up ? fy : 1 - fy);
                if (w <= 1e-9) continue;
                var corner = new Vec3(o.X + (right ? sx : 0), o.Y + (up ? sy : 0), p.Z);
                int hit = near.FindIndex(i => Distance(i, corner) <= _spacing * 0.05);
                if (hit < 0) continue;
                weights.Add((_source.Results[near[hit]], w));
                sum += w;
            }
            double Mix(Func<ReceiverResult, double> f) => weights.Sum(x => f(x.R) * x.W) / sum;
            bool bands = weights.All(x => x.R.SplDbByBand != null && x.R.SplDbByBand.Length >= OctaveBands.Count);
            return new ReceiverResult
            {
                Position = p, RoomIndex = room,
                SplDb = Mix(r => r.SplDb), SplDbA = Mix(r => r.SplDbA), Sti = Mix(r => r.Sti),
                C80Db = Mix(r => r.C80Db), D50 = Mix(r => r.D50),
                SplDbByBand = bands ? Enumerable.Range(0, OctaveBands.Count).Select(b => Mix(r => r.SplDbByBand[b])).ToArray() : null
            };
        }

        /// <summary>Points in the 5 × 5 cells around p on its floor: everything a neighbour's grid cell can touch.</summary>
        List<int> Near(Vec3 p)
        {
            var near = new List<int>();
            (int cx, int cy) = CellOf(p);
            for (int y = cy - 2; y <= cy + 2; y++)
                for (int x = cx - 2; x <= cx + 2; x++)
                    if (_cells.TryGetValue((x, y), out List<int> list))
                        foreach (int i in list)
                            if (Math.Abs(_source.Results[i].Position.Z - p.Z) <= MaxHeightDifferenceM) near.Add(i);
            return near;
        }

        /// <summary>Distance in plan.</summary>
        double Distance(int i, Vec3 p)
        {
            double dx = _source.Results[i].Position.X - p.X, dy = _source.Results[i].Position.Y - p.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        static ReceiverResult WithRoom(ReceiverResult r, int room) => new ReceiverResult
        {
            ReceiverIndex = r.ReceiverIndex, Position = r.Position, RoomIndex = room,
            SplDb = r.SplDb, SplDbA = r.SplDbA, SplDbByBand = r.SplDbByBand, Sti = r.Sti, C80Db = r.C80Db, D50 = r.D50
        };
    }
}
