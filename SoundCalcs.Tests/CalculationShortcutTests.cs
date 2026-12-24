using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Xunit;
using SoundCalcs.Compute;
using SoundCalcs.Domain;

namespace SoundCalcs.Tests
{
    /// <summary>
    /// The calculator skips reflections that cannot reach a receiver (<see cref="LitRegion"/>) and walls that are
    /// nowhere near a path (<see cref="WallTree"/>). Both may only leave out what the plain checks reject anyway, so
    /// the results must be the very same numbers as with every check done.
    /// </summary>
    public class CalculationShortcutTests
    {
        private static ComputeWall Wall(Vec2 a, Vec2 b, int stc = 45, double halfThickness = 0.05) =>
            new ComputeWall { Start = a, End = b, StcRating = stc, HalfThicknessM = halfThickness };

        private static Vec2 RandomPoint(Random rnd, double size, Vec2 origin) =>
            origin + new Vec2(rnd.NextDouble() * size, rnd.NextDouble() * size);

        /// <summary>Random walls: a third along x, a third along y (so many are parallel or in line), the rest any way.</summary>
        private static List<ComputeWall> RandomWalls(Random rnd, int count, double size, Vec2 origin)
        {
            var walls = new List<ComputeWall>();
            for (int i = 0; i < count; i++)
            {
                Vec2 a = RandomPoint(rnd, size, origin), b = RandomPoint(rnd, size / 3, a - new Vec2(size / 6, size / 6));
                if (i % 3 == 0) b = new Vec2(b.X, a.Y);
                if (i % 3 == 1) b = new Vec2(a.X, b.Y);
                walls.Add(Wall(a, b, i % 11 == 0 ? 0 : 45, 0.05 + 0.1 * rnd.NextDouble()));
            }
            return walls;
        }

        [Theory]
        [InlineData(0)]
        [InlineData(20000)]   // far from the origin, where rounding errors are larger
        public void WallTree_NeverMissesAWallThatBlocks(double offset)
        {
            var rnd = new Random(1);
            var origin = new Vec2(offset, -offset);
            List<ComputeWall> walls = RandomWalls(rnd, 200, 40, origin);
            var tree = new WallTree(walls);
            int blocked = 0, returned = 0;
            const int paths = 5000;
            for (int n = 0; n < paths; n++)
            {
                Vec2 p = RandomPoint(rnd, 40, origin), q = RandomPoint(rnd, 40, origin);
                if (n % 4 == 0) q = new Vec2(q.X, p.Y);                                  // parallel to walls
                if (n % 5 == 0) p = walls[n % walls.Count].End;                          // from a wall's end
                var found = new List<int>();
                WallTree.Query near = tree.Along(p, q - p);
                while (near.MoveNext()) found.Add(near.Wall);
                Assert.Equal(found.Count, found.Distinct().Count());
                returned += found.Count;

                for (int i = 0; i < walls.Count; i++)
                {
                    if (walls[i].StcRating <= 0) { Assert.DoesNotContain(i, found); continue; }
                    if (SPLCalculator.BlockParam(p, q - p, walls[i], 1e-9, 1 - 1e-9) < 0) continue;
                    blocked++;
                    Assert.Contains(i, found);
                }
            }
            Assert.True(blocked > 1000, "the test paths should cross walls");
            Assert.True(returned < paths * walls.Count / 10, "the tree should leave out most walls");
        }

        [Fact]
        public void WallTree_FindsEveryWallAroundAPoint()
        {
            var rnd = new Random(2);
            List<ComputeWall> walls = RandomWalls(rnd, 200, 40, Vec2.Zero);
            var tree = new WallTree(walls);
            for (int i = 0; i < walls.Count; i++)
            {
                if (walls[i].StcRating <= 0) continue;
                // Points in the wall's body, up to its half thickness off the centreline
                Vec2 d = walls[i].End - walls[i].Start, u = d.Normalized();
                Vec2 p = walls[i].Start + d * rnd.NextDouble() + new Vec2(-u.Y, u.X) * (walls[i].HalfThicknessM * 0.999);
                var found = new List<int>();
                WallTree.Query near = tree.Near(p);
                while (near.MoveNext()) found.Add(near.Wall);
                Assert.Contains(i, found);
            }
        }

        [Fact]
        public void WallTree_WithoutBlockingWalls_ReturnsNothing()
        {
            var open = new List<ComputeWall> { Wall(new Vec2(0, 0), new Vec2(5, 0), 0) };
            WallTree.Query none = new WallTree(new List<ComputeWall>()).Along(Vec2.Zero, new Vec2(1, 0));
            WallTree.Query onlyOpen = new WallTree(open).Along(new Vec2(2, -1), new Vec2(0, 2));
            Assert.False(none.MoveNext());
            Assert.False(onlyOpen.MoveNext());
        }

        [Fact]
        public void LitRegion_IsTheWedgeBehindTheWall()
        {
            // Image 1 m below a wall from (0,0) to (2,0): the region opens upwards, 1:1 to the left and right
            LitRegion lit = LitRegion.Through(new Vec2(1, -1), Wall(new Vec2(0, 0), new Vec2(2, 0)));
            bool At(double x, double y) => lit.Touches(new Vec2(x, y), new Vec2(x, y));
            Assert.True(At(1, 5));
            Assert.True(At(-3.99, 4));
            Assert.False(At(-4.01, 4));
            Assert.True(At(5.99, 4));
            Assert.False(At(6.01, 4));
            Assert.False(At(1, -0.01));
            // A box counts as soon as a corner reaches in
            Assert.True(lit.Touches(new Vec2(-6, 3), new Vec2(-3.9, 4)));

            // A wall standing half in the region is lit on that half only
            Assert.True(lit.TryClip(Wall(new Vec2(-6, 4), new Vec2(-2, 4)), out double from, out double to));
            Assert.Equal(0.5, from, 3);
            Assert.Equal(1.0, to, 3);
            Assert.False(lit.TryClip(Wall(new Vec2(-6, 4), new Vec2(-5, 4)), out _, out _));

            // Through the left half of the wall only
            LitRegion half = LitRegion.Through(new Vec2(1, -1), Wall(new Vec2(0, 0), new Vec2(2, 0)), 0, 0.5);
            Assert.True(half.Touches(new Vec2(0, 1), new Vec2(0, 1)));
            Assert.False(half.Touches(new Vec2(1.1, 1), new Vec2(1.1, 1)));

            // An image on the wall's own line rules nothing out
            Assert.True(LitRegion.Through(new Vec2(-3, 0), Wall(new Vec2(0, 0), new Vec2(2, 0))).Touches(new Vec2(9, 9), new Vec2(9, 9)));
        }

        /// <summary>
        /// A floor of rooms with doors, turned and moved in the plan, with everything that has its own rule in the
        /// calculator: low screens, a column, an opening, a curtain, a slanted wall, ceiling speakers, wall speakers
        /// on a wall line, a speaker in a corner.
        /// </summary>
        private static AcousticJobInput Floor(int seed, double angleDeg, Vec2 origin, CalculationQuality quality, bool roomShape)
        {
            var rnd = new Random(seed);
            double ca = Math.Cos(angleDeg * Math.PI / 180), sa = Math.Sin(angleDeg * Math.PI / 180);
            Vec2 At(double x, double y) => origin + new Vec2(x * ca - y * sa, x * sa + y * ca);

            var segments = new List<WallSegment2D>();
            var walls = new List<ComputeWall>();
            void Add(double x0, double y0, double x1, double y1, string type, double height = 0, bool obstacle = false)
            {
                var seg = new WallSegment2D { Start = At(x0, y0), End = At(x1, y1), ThicknessM = 0.1, HeightM = 3 };
                WallTypeInfo t = WallTypeCatalog.FindByKey(type);
                ComputeWall w = JobInputBuilder.ToComputeWall(seg, t, height);
                w.IsObstacle = obstacle;
                walls.Add(w);
                if (JobInputBuilder.IsEnclosing(t, height) && !obstacle) segments.Add(seg);
            }
            void WithDoor(double x0, double y0, double x1, double y1)
            {
                double a = 0.2 + 0.4 * rnd.NextDouble(), b = a + 0.2;
                double X(double t) => x0 + (x1 - x0) * t;
                double Y(double t) => y0 + (y1 - y0) * t;
                Add(x0, y0, X(a), Y(a), "metal_stud_2gwb");
                Add(X(a), Y(a), X(b), Y(b), "door_solid");
                Add(X(b), Y(b), x1, y1, "metal_stud_2gwb");
            }

            const double w0 = 6, d0 = 5;
            Add(0, 0, 3 * w0, 0, "concrete_200");
            Add(0, 2 * d0, 3 * w0, 2 * d0, "glass_double");
            Add(0, 0, 0, 2 * d0, "concrete_200");
            Add(3 * w0, 0, 3 * w0, 2 * d0, "brick_230");
            for (int i = 1; i < 3; i++) for (int j = 0; j < 2; j++) WithDoor(i * w0, j * d0, i * w0, (j + 1) * d0);
            for (int i = 0; i < 3; i++) WithDoor(i * w0, d0, (i + 1) * w0, d0);
            Add(1.5, 2, 3.5, 2.4, "stud_single", 1.5);
            Add(7, 1, 7, 3, "curtain_fabric");
            Add(13, 3, 15, 3, "open");
            foreach (var (x0, y0, x1, y1) in new[] { (9.0, 7.0, 9.4, 7.0), (9.4, 7.0, 9.4, 7.4), (9.4, 7.4, 9.0, 7.4), (9.0, 7.4, 9.0, 7.0) })
                Add(x0, y0, x1, y1, "concrete_200", 0, true);
            Add(13, 6, 13 + 3 * rnd.NextDouble(), 8, "glass_single");

            var sources = new List<ComputeSource>();
            void Speaker(double x, double y, double z, ProfileSourceType type, double facingX = 0, double facingY = 0)
            {
                Vec2 p = At(x, y), f = At(facingX, facingY) - At(0, 0);
                sources.Add(new ComputeSource
                {
                    Position = new Vec3(p.X, p.Y, z),
                    FacingDirection = JobInputBuilder.ResolveFacing(type, new Vec3(f.X, f.Y, 0)),
                    Profile = new SpeakerProfileMapping { ProfileSource = type, OnAxisSplDb = 90 + 5 * rnd.NextDouble() }
                });
            }
            Speaker(3, 2.5, 3, ProfileSourceType.SimpleConical);
            Speaker(6 + 6 * rnd.NextDouble(), 5 * rnd.NextDouble(), 2.6, ProfileSourceType.SimpleOmni);
            Speaker(12, 2.5, 2.2, ProfileSourceType.WallMounted, 1, 0);      // on a wall line
            Speaker(0.05, 7, 2.2, ProfileSourceType.WallMounted, 1, 0);
            Speaker(17.95, 9.95, 2.4, ProfileSourceType.SimpleOmni);         // in a corner

            var boundary = new RoomPolygon { Vertices = new List<Vec2> { At(0, 0), At(3 * w0, 0), At(3 * w0, 2 * d0), At(0, 2 * d0) } };
            var (rooms, receivers) = JobInputBuilder.BuildRoomsAndReceivers(new List<RoomPolygon> { boundary }, segments,
                new AnalysisSettings { GridSpacingM = 0.7, BoundaryOffsetM = 0.05 });
            RoomDetector.ComputeEnclosureRatios(rooms, segments);
            Assert.True(rooms.Count >= 6, "the floor should split into its rooms");

            return new AcousticJobInput
            {
                Sources = sources, Receivers = receivers, Walls = walls, Rooms = rooms, Quality = quality,
                Environment = new EnvironmentSettings { UseRoomShapeModel = roomShape }
            };
        }

        [Theory]
        [InlineData(1, 0, 0, CalculationQuality.Full, false)]
        [InlineData(2, 0, 0, CalculationQuality.Full, true)]
        [InlineData(3, 0, 0, CalculationQuality.Draft, false)]
        [InlineData(4, 27, 0, CalculationQuality.Full, false)]
        [InlineData(5, 45, 5000, CalculationQuality.Full, false)]     // project coordinates far from the origin
        [InlineData(6, 90, -5000, CalculationQuality.Full, true)]
        public void Results_AreTheSameNumbersAsWithEveryCheckDone(int seed, double angleDeg, double offset,
            CalculationQuality quality, bool roomShape)
        {
            AcousticJobInput input = Floor(seed, angleDeg, new Vec2(offset, -offset / 3), quality, roomShape);
            var (fast, fastBands) = new SPLCalculator().Calculate(input, CancellationToken.None, null);
            var (full, fullBands) = new SPLCalculator { CheckEverything = true }.Calculate(input, CancellationToken.None, null);

            Assert.Equal(input.Receivers.Count, fast.Count);
            Assert.Equal(full.Count, fast.Count);
            for (int i = 0; i < full.Count; i++)
            {
                Assert.Equal(full[i].ReceiverIndex, fast[i].ReceiverIndex);
                Assert.Equal(full[i].SplDb, fast[i].SplDb);
                Assert.Equal(full[i].SplDbA, fast[i].SplDbA);
                Assert.Equal(full[i].SplDbByBand, fast[i].SplDbByBand);
                // Unrounded energies: one reflection more or less would show here
                Assert.Equal(fullBands[i].EarlyLinearByBand, fastBands[i].EarlyLinearByBand);
                Assert.Equal(fullBands[i].LateLinearByBand, fastBands[i].LateLinearByBand);
                Assert.Equal(fullBands[i].Early80LinearByBand, fastBands[i].Early80LinearByBand);
                Assert.Equal(fullBands[i].ModulationRe, fastBands[i].ModulationRe);
                Assert.Equal(fullBands[i].ModulationIm, fastBands[i].ModulationIm);
            }
        }
    }
}
