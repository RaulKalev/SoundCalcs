using System;
using System.Collections.Generic;
using System.Linq;

namespace SoundCalcs.Domain
{
    /// <summary>Where a wall, door, window or column of the storey is looked at: see <see cref="FloorCut.At"/>.</summary>
    public struct FloorPlace
    {
        /// <summary>Elevation it is cut at (metres).</summary>
        public double CutM;
        /// <summary>Elevation of the floor it belongs to.</summary>
        public double FloorM;
        /// <summary>It starts above the plan's cut: on a part of the floor that lies higher, or on top of a low wall.</summary>
        public bool IsHigher;
        /// <summary>It only counts as what stands on a low wall: it hangs above the floor otherwise.</summary>
        public bool OnlyOnLowWall;
    }

    /// <summary>
    /// Which elements belong to a storey, and at what height each is looked at. A plan is cut at one height, but a storey can
    /// have parts half a floor up: a plan cut 1.2 m above the main floor passes under a floor that lies 1.6 m higher, and
    /// shows what holds that floor up instead of the walls on it. Those parts are found by their doors, which stand on the
    /// floor they lead to.
    /// </summary>
    public class FloorCut
    {
        /// <summary>
        /// A part this much higher at most belongs to the storey: more leaves room for people under it, so it is a floor of
        /// its own (a gallery).
        /// </summary>
        public const double MaxRaiseM = 2.0;

        // A hatch or a cupboard's door says nothing about a floor
        private const double MinDoorM = 1.8;
        // Doors on one floor, their thresholds aside; walls start up to this far above the floor they stand on
        private const double SameFloorM = 0.15;
        // What ends this far below a higher floor carries it (its slab lies between)
        private const double SlabM = 0.6;
        // A wall that starts this far below or above the floor still stands on it
        private const double StartsOnM = 0.3;

        /// <summary>Elevation of the storey's main floor (metres).</summary>
        public double LevelM { get; }
        /// <summary>Elevation of the plan's cut plane.</summary>
        public double CutM { get; }
        /// <summary>Elevations of the floor's higher parts, lowest first.</summary>
        public IReadOnlyList<double> RaisedM { get; }

        /// <summary>Height of the cut above the floor.</summary>
        public double AboveFloorM => CutM - LevelM;

        /// <param name="doors">Bottom and top of every door in the models, whatever storey they are on.</param>
        public FloorCut(double levelM, double cutM, IEnumerable<(double BaseM, double TopM)> doors = null)
        {
            LevelM = levelM;
            CutM = cutM;
            var raised = new List<double>();
            var floor = new List<double>();
            void Close()
            {
                if (floor.Count > 0) raised.Add(floor[floor.Count / 2]);
                floor.Clear();
            }
            foreach (double z in (doors ?? Enumerable.Empty<(double BaseM, double TopM)>())
                .Where(d => d.TopM - d.BaseM >= MinDoorM && d.BaseM > cutM && d.BaseM <= levelM + MaxRaiseM)
                .Select(d => d.BaseM).OrderBy(z => z))
            {
                if (floor.Count > 0 && z - floor[0] > SameFloorM) Close();
                floor.Add(z);
            }
            Close();
            RaisedM = raised;
        }

        /// <summary>
        /// Where an element from <paramref name="baseM"/> to <paramref name="topM"/> is looked at; null when it is not of this
        /// storey: on another one, or under a higher part of the floor.
        /// </summary>
        /// <param name="isWindow">Windows start above the floor they belong to.</param>
        public FloorPlace? At(double baseM, double topM, bool isWindow = false)
        {
            if (JobInputBuilder.StandsAt(baseM, topM, CutM))
            {
                bool onFloor = Math.Abs(baseM - LevelM) <= StartsOnM;
                foreach (double floor in RaisedM)
                {
                    if (!onFloor && topM >= floor - SlabM && topM <= floor + 0.05) return null;   // carries it
                    if (baseM > (LevelM + floor) / 2 && !isWindow && topM >= floor + AboveFloorM) return Higher(floor);
                }
                return new FloorPlace { CutM = CutM, FloorM = LevelM };
            }
            if (baseM <= CutM) return null;
            foreach (double floor in RaisedM)
                if (topM >= floor + AboveFloorM && baseM <= floor + (isWindow ? AboveFloorM : SameFloorM)) return Higher(floor);
            if (RaisedM.Any(floor => Math.Abs(baseM - floor) <= SameFloorM)) return null;   // a parapet up there
            if (baseM <= LevelM + MaxRaiseM && topM >= LevelM + JobInputBuilder.EnclosingHeightM)
                return new FloorPlace { CutM = Math.Min(topM, baseM + 0.3), FloorM = LevelM, IsHigher = true, OnlyOnLowWall = true };
            return null;
        }

        private FloorPlace Higher(double floor) => new FloorPlace { CutM = floor + AboveFloorM, FloorM = floor, IsHigher = true };
    }
}
