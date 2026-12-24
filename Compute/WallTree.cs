using System;
using System.Collections.Generic;
using SoundCalcs.Domain;

namespace SoundCalcs.Compute
{
    /// <summary>
    /// The sound-blocking walls (STC above 0) in a tree of bounding boxes, so a path only looks at the walls near it
    /// instead of every wall of the layout. A query may return a wall that turns out not to block; it never leaves out
    /// one within its half thickness of the path. Immutable once built, so threads can share it.
    /// </summary>
    internal sealed class WallTree
    {
        private const int WallsPerLeaf = 2;

        /// <summary>Boxes are grown by this much (m) beyond the wall's half thickness, against rounding.</summary>
        private const double SlackM = 1e-6;

        /// <summary>A box around some walls. Nodes are stored parent first, each followed by its whole subtree.</summary>
        private struct Node
        {
            public double MinX, MinY, MaxX, MaxY;
            public int Skip;    // the node after this one's subtree
            public int First;   // leaf: its walls are _order[First .. First + Count)
            public int Count;   // 0 = not a leaf
        }

        private readonly List<ComputeWall> _walls;
        private readonly double[][] _lossByBand;
        private readonly int[] _order;
        private readonly Node[] _nodes;

        /// <param name="walls">All walls; queries return indices into this list.</param>
        /// <param name="wallsPerLeaf">Tests only: a huge value makes every query go through all walls.</param>
        public WallTree(List<ComputeWall> walls, int wallsPerLeaf = WallsPerLeaf)
        {
            _walls = walls;
            var blocking = new List<int>();
            for (int i = 0; i < walls.Count; i++)
                if (walls[i].StcRating > 0) blocking.Add(i);
            _order = blocking.ToArray();
            _lossByBand = new double[walls.Count][];
            foreach (int i in blocking) _lossByBand[i] = SPLCalculator.WallLossByBand(walls[i]);

            var nodes = new List<Node>();
            if (_order.Length > 0) Build(nodes, 0, _order.Length, wallsPerLeaf);
            _nodes = nodes.ToArray();
        }

        public ComputeWall this[int index] => _walls[index];

        /// <summary>In-situ transmission loss per band of a sound-blocking wall (one a query returned).</summary>
        public double[] LossByBand(int index) => _lossByBand[index];

        private void Build(List<Node> nodes, int first, int count, int wallsPerLeaf)
        {
            var node = new Node
            {
                MinX = double.MaxValue, MinY = double.MaxValue, MaxX = double.MinValue, MaxY = double.MinValue,
                First = first
            };
            for (int i = first; i < first + count; i++)
            {
                ComputeWall w = _walls[_order[i]];
                double grow = Math.Max(w.HalfThicknessM, 0) + SlackM;
                node.MinX = Math.Min(node.MinX, Math.Min(w.Start.X, w.End.X) - grow);
                node.MinY = Math.Min(node.MinY, Math.Min(w.Start.Y, w.End.Y) - grow);
                node.MaxX = Math.Max(node.MaxX, Math.Max(w.Start.X, w.End.X) + grow);
                node.MaxY = Math.Max(node.MaxY, Math.Max(w.Start.Y, w.End.Y) + grow);
            }

            int me = nodes.Count;
            nodes.Add(node);
            if (count <= wallsPerLeaf)
            {
                node.Count = count;
            }
            else
            {
                // Split at the median along the longer side
                bool alongX = node.MaxX - node.MinX > node.MaxY - node.MinY;
                Array.Sort(_order, first, count, Comparer<int>.Create((a, b) => Middle(a, alongX).CompareTo(Middle(b, alongX))));
                int half = count / 2;
                Build(nodes, first, half, wallsPerLeaf);
                Build(nodes, first + half, count - half, wallsPerLeaf);
            }
            node.Skip = nodes.Count;
            nodes[me] = node;
        }

        private double Middle(int wall, bool alongX)
        {
            ComputeWall w = _walls[wall];
            return alongX ? w.Start.X + w.End.X : w.Start.Y + w.End.Y;
        }

        /// <summary>The walls that may touch the path p→p+d in plan.</summary>
        public Query Along(Vec2 p, Vec2 d) => new Query(this, p, d);

        /// <summary>The walls whose body may contain p.</summary>
        public Query Near(Vec2 p) => new Query(this, p, Vec2.Zero);

        /// <summary>Walks the tree: call <see cref="MoveNext"/>, then read <see cref="Wall"/>. Order is not by index.</summary>
        public struct Query
        {
            private readonly WallTree _tree;
            private readonly Vec2 _p, _d;
            private readonly double _length, _minX, _minY, _maxX, _maxY;
            private int _node, _next, _end;

            internal Query(WallTree tree, Vec2 p, Vec2 d)
            {
                _tree = tree;
                _p = p;
                _d = d;
                _length = d.Length;
                Vec2 q = p + d;
                _minX = Math.Min(p.X, q.X);
                _maxX = Math.Max(p.X, q.X);
                _minY = Math.Min(p.Y, q.Y);
                _maxY = Math.Max(p.Y, q.Y);
                _node = _next = _end = 0;
                Wall = -1;
            }

            /// <summary>Index of the current wall.</summary>
            public int Wall { get; private set; }

            public bool MoveNext()
            {
                while (true)
                {
                    while (_next < _end)
                    {
                        int i = _tree._order[_next++];
                        if (!ClearOfLine(_tree._walls[i])) { Wall = i; return true; }
                    }

                    Node[] nodes = _tree._nodes;
                    while (true)
                    {
                        if (_node >= nodes.Length) return false;
                        ref Node n = ref nodes[_node];
                        if (Misses(ref n)) { _node = n.Skip; continue; }
                        _node++;
                        if (n.Count == 0) continue;
                        _next = n.First;
                        _end = n.First + n.Count;
                        break;
                    }
                }
            }

            /// <summary>Whether the path clears the box: apart in x or y, or the box lies wholly beside the path's line.</summary>
            private bool Misses(ref Node n)
            {
                if (_maxX < n.MinX || _minX > n.MaxX || _maxY < n.MinY || _minY > n.MaxY) return true;
                double cx = (n.MinX + n.MaxX) * 0.5 - _p.X, cy = (n.MinY + n.MaxY) * 0.5 - _p.Y;
                double reach = (Math.Abs(_d.X) * (n.MaxY - n.MinY) + Math.Abs(_d.Y) * (n.MaxX - n.MinX)) * 0.5;
                return Math.Abs(_d.X * cy - _d.Y * cx) > reach;
            }

            /// <summary>Whether both wall ends lie on one side of the path's line, further from it than half the thickness.</summary>
            private bool ClearOfLine(ComputeWall w)
            {
                double a = Vec2.Cross(_d, w.Start - _p), b = Vec2.Cross(_d, w.End - _p);
                double limit = (Math.Max(w.HalfThicknessM, 0) + SlackM) * _length;
                return (a > limit && b > limit) || (a < -limit && b < -limit);
            }
        }
    }
}
