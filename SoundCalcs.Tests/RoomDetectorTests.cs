using System;
using System.Collections.Generic;
using System.Linq;
using SoundCalcs.Domain;
using Xunit;

namespace SoundCalcs.Tests
{
    public class RoomDetectorTests
    {
        static WallSegment2D W(double x1, double y1, double x2, double y2) =>
            new WallSegment2D { Start = new Vec2(x1, y1), End = new Vec2(x2, y2), HeightM = 3, ThicknessM = 0.1 };

        static List<WallSegment2D> Rect(double x0, double y0, double x1, double y1) => new List<WallSegment2D>
        {
            W(x0, y0, x1, y0), W(x1, y0, x1, y1), W(x1, y1, x0, y1), W(x0, y1, x0, y0)
        };

        // 20 × 10 m split at x = 12 into 120 m² and 80 m²
        static List<WallSegment2D> TwoRooms()
        {
            var w = Rect(0, 0, 20, 10);
            w.Add(W(12, 0, 12, 10));
            return w;
        }

        static List<WallSegment2D> Transform(List<WallSegment2D> walls, double angleRad, double dx, double dy) =>
            walls.Select(w => new WallSegment2D
            {
                Start = Rot(w.Start, angleRad, dx, dy), End = Rot(w.End, angleRad, dx, dy), HeightM = w.HeightM, ThicknessM = w.ThicknessM
            }).ToList();

        static Vec2 Rot(Vec2 p, double a, double dx, double dy) =>
            new Vec2(Math.Cos(a) * p.X - Math.Sin(a) * p.Y + dx, Math.Sin(a) * p.X + Math.Cos(a) * p.Y + dy);

        static double[] Areas(List<RoomPolygon> rooms) => rooms.Select(r => Math.Round(r.Area, 1)).OrderBy(a => a).ToArray();

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.05)]
        [InlineData(0.3)]
        [InlineData(0.785)]
        [InlineData(2.0)]
        [InlineData(-1.1)]
        public void RotatedLayout_FindsBothRooms(double angle)
        {
            // Any wall direction, far from the origin (project coordinates)
            var rooms = RoomDetector.DetectRooms(Transform(TwoRooms(), angle, 5000.123, -1234.567), 0);
            Assert.Equal(new[] { 80.0, 120.0 }, Areas(rooms));
        }

        [Fact]
        public void PartitionEndSlightlySkewed_StillTwoRooms()
        {
            var w = Rect(0, 0, 20, 10);
            w.Add(W(12, 0, 12.005, 10));
            Assert.Equal(2, RoomDetector.DetectRooms(w, 0).Count);
        }

        [Theory]
        [InlineData(0.3)]
        [InlineData(0.6)]
        [InlineData(0.7)]
        [InlineData(0.9)]
        [InlineData(1.2)]
        public void DoorGapInThePartition_MergesTheRooms(double gap)
        {
            // Partition with a door: two collinear pieces whose ends face each other across the gap
            var w = Rect(0, 0, 20, 10);
            w.Add(W(12, 0, 12, 4));
            w.Add(W(12, 4 + gap, 12, 10));
            var rooms = RoomDetector.DetectRooms(w, 0);
            Assert.Equal(new[] { 200.0 }, Areas(rooms));
        }

        [Theory]
        [InlineData(0.01)]
        [InlineData(0.05)]
        [InlineData(0.1)]
        public void JointBetweenCollinearPanels_DoesNotOpenTheRoom(double joint)
        {
            // The facade of the 80 m² room is two glass panels with a joint between them (an IFC curtain wall)
            var w = Rect(0, 0, 20, 10);
            w.RemoveAt(2);                                   // north side
            w.Add(W(20, 10, 13 + joint, 10));
            w.Add(W(13, 10, 0, 10));
            w.Add(W(12, 0, 12, 10));
            Assert.Equal(new[] { 80.0, 120.0 }, Areas(RoomDetector.DetectRooms(w, 0)));
        }

        [Fact]
        public void CornersThatDoNotQuiteMeet_AreClosed()
        {
            // Detail lines: 10 cm short at one corner, 15 cm overshoot at another, partition 20 cm short of a wall
            var w = new List<WallSegment2D>
            {
                W(0, 0, 19.9, 0), W(20, 0.1, 20, 10.15), W(20, 10, -0.15, 10), W(0, 10, 0, 0),
                W(12, 0.2, 12, 10)
            };
            Assert.Equal(new[] { 80.0, 120.0 }, Areas(RoomDetector.DetectRooms(w, 0)));
        }

        [Fact]
        public void FreeStandingCloset_IsAHoleInTheRoomAroundIt()
        {
            var w = Rect(0, 0, 20, 10);
            w.AddRange(Rect(5, 3, 8, 6));
            var rooms = RoomDetector.DetectRooms(w, 0);
            Assert.Equal(new[] { 9.0, 191.0 }, Areas(rooms));
            RoomPolygon closet = rooms[0], room = rooms[1];
            Assert.True(closet.ContainsPoint(new Vec2(6, 4)));
            Assert.False(room.ContainsPoint(new Vec2(6, 4)));
            Assert.True(room.ContainsPoint(new Vec2(2, 2)));
        }

        [Fact]
        public void GridDrawnAsSeparateRectangles_SharedWallsDuplicated_NineRooms()
        {
            var w = new List<WallSegment2D>();
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    w.AddRange(Rect(i * 6, j * 5, i * 6 + 6, j * 5 + 5));
            var rooms = RoomDetector.DetectRooms(w, 0);
            Assert.Equal(9, rooms.Count);
            Assert.All(rooms, r => Assert.Equal(30, r.Area, 6));
        }

        [Fact]
        public void DoubleStudWall_DrawnAsTwoLines_KeepsBothRooms()
        {
            var w = Rect(0, 0, 20, 10);
            w.Add(W(10, 0, 10, 10));
            w.Add(W(10.12, 0, 10.12, 10));
            var rooms = RoomDetector.DetectRooms(w, 0);
            Assert.Equal(new[] { 98.8, 100.0 }, Areas(rooms));   // the 12 cm gap between the lines is no room
        }

        [Fact]
        public void LShapedRoom_IsOneConcaveRoom()
        {
            var w = new List<WallSegment2D>
            {
                W(0, 0, 16, 0), W(16, 0, 16, 8), W(16, 8, 8, 8), W(8, 8, 8, 16), W(8, 16, 0, 16), W(0, 16, 0, 0)
            };
            Assert.Equal(new[] { 192.0 }, Areas(RoomDetector.DetectRooms(w, 0)));
        }

        [Fact]
        public void Boundary_OfAnLShapedBuilding_IsItsOutline_NotTheHull()
        {
            var w = new List<WallSegment2D>
            {
                W(0, 0, 16, 0), W(16, 0, 16, 8), W(16, 8, 8, 8), W(8, 8, 8, 16), W(8, 16, 0, 16), W(0, 16, 0, 0),
                W(0, 8, 8, 8)
            };
            var boundary = new RoomPolygon { Vertices = JobInputBuilder.BoundaryFromWalls(w) };
            Assert.Equal(192, boundary.Area, 6);
            Assert.False(boundary.ContainsPoint(new Vec2(12, 12)));   // the notch is outside
        }

        [Fact]
        public void Boundary_OfAnOpenLayout_IsTheHull()
        {
            // Three sides only: no closed cycle
            var w = new List<WallSegment2D> { W(0, 0, 10, 0), W(10, 0, 10, 8), W(0, 8, 0, 0) };
            Assert.Equal(80, new RoomPolygon { Vertices = JobInputBuilder.BoundaryFromWalls(w) }.Area, 6);
        }

        /// <summary>
        /// The 192 m² L-shaped building with its outer wall in pieces whose lines don't meet: the top wall in two
        /// layers 0.4 m apart, and an opening of <paramref name="gapM"/> in the bottom wall.
        /// </summary>
        static List<WallSegment2D> OpenLShape(double gapM) => new List<WallSegment2D>
        {
            W(0, 0, 4, 0), W(4 + gapM, 0, 16, 0), W(16, 0, 16, 8), W(16, 8, 8, 8), W(8, 8, 8, 16),
            W(8, 16, 4, 16), W(4, 15.6, 0, 15.6), W(0, 16, 0, 0)
        };

        [Theory]
        [InlineData(0.0)]    // only the wall layers side by side
        [InlineData(0.9)]    // a door
        [InlineData(3.0)]    // a glass front that wasn't detected
        public void Boundary_OfABuildingWithGapsInItsOuterWall_IsStillItsOutline(double gapM)
        {
            foreach (double angle in new[] { 0, 0.6 })
            {
                var walls = Transform(OpenLShape(gapM), angle, 500, -300);
                var b = new RoomPolygon { Vertices = JobInputBuilder.BoundaryFromWalls(walls) };
                Assert.InRange(b.Area, 189, 193);
                Assert.False(b.ContainsPoint(Rot(new Vec2(12, 12), angle, 500, -300)));   // the notch is outside
                Assert.True(b.ContainsPoint(Rot(new Vec2(5, 0.5), angle, 500, -300)));    // behind the opening
            }
        }

        [Fact]
        public void Boundary_BridgedGaps_StayOpenForTheRooms()
        {
            Assert.Empty(RoomDetector.DetectRooms(OpenLShape(3), 0));
        }

        [Fact]
        public void Boundary_IgnoresShortWallsStickingOut()
        {
            var w = OpenLShape(0);
            w.Add(W(16, 4, 17.5, 4));   // a 1.5 m wing wall
            var b = new RoomPolygon { Vertices = JobInputBuilder.BoundaryFromWalls(w) };
            Assert.InRange(b.Area, 189, 194);
            Assert.False(b.ContainsPoint(new Vec2(12, 12)));
        }

        [Theory]
        [InlineData(4.5)]
        [InlineData(6.0)]
        [InlineData(11.5)]   // the whole front from x = 4 to just before the corner
        public void Boundary_WithAWideOpening_IsStillTheBuilding(double gapM)
        {
            foreach (double angle in new[] { 0, 0.6 })
            {
                var b = new RoomPolygon { Vertices = JobInputBuilder.BoundaryFromWalls(Transform(OpenLShape(gapM), angle, 500, -300)) };
                Assert.InRange(b.Area, 189, 193);   // the hull is 224
                Assert.False(b.ContainsPoint(Rot(new Vec2(12, 12), angle, 500, -300)));    // the notch is outside
                Assert.True(b.ContainsPoint(Rot(new Vec2(7, 0.5), angle, 500, -300)));     // behind the opening
            }
        }

        /// <summary>A U-shaped building (912 m²) around a 16 × 18 m courtyard whose right wall is given.</summary>
        static List<WallSegment2D> UShape(WallSegment2D courtyardWall) => new List<WallSegment2D>
        {
            W(0, 0, 40, 0), W(40, 0, 40, 30), W(40, 30, 28, 30), W(28, 12, 12, 12), W(12, 12, 12, 30),
            W(12, 30, 0, 30), W(0, 30, 0, 0), W(12, 0, 12, 12), W(28, 0, 28, 12), courtyardWall
        };

        [Theory]
        [InlineData(20)]
        [InlineData(24)]
        public void Boundary_WithAWideOpeningOnTheCourtyard_LeavesTheCourtyardOutside(double wallEndsAtY)
        {
            // The courtyard's right wall is missing from there up to its corner
            var b = new RoomPolygon { Vertices = JobInputBuilder.BoundaryFromWalls(UShape(W(28, 12, 28, wallEndsAtY))) };
            Assert.InRange(b.Area, 910, 914);
            Assert.False(b.ContainsPoint(new Vec2(20, 20)));
            Assert.True(b.ContainsPoint(new Vec2(29, 28)));   // behind the opening
        }

        [Fact]
        public void Boundary_KeepsTheRoomBehindAWideOpening_WhenWallsInsideCloseBehindIt()
        {
            // A 3.5 m deep lobby whose 10 m glass front is missing: the way round behind it is shorter than the front
            var w = new List<WallSegment2D>
            {
                W(0, 0, 3, 0), W(13, 0, 20, 0), W(20, 0, 20, 12), W(20, 12, 0, 12), W(0, 12, 0, 0), W(0, 3.5, 20, 3.5)
            };
            var b = new RoomPolygon { Vertices = JobInputBuilder.BoundaryFromWalls(w) };
            Assert.Equal(240, b.Area, 6);
        }

        [Fact]
        public void Boundary_KeepsTheRoomsBehindAnOuterWallThatStandsAlone()
        {
            // The left end wall is missing: without it, only the bottom wall itself would be left of the bottom room
            var w = new List<WallSegment2D>
            {
                W(0, 0, 30, 0), W(20, 0, 20, 10), W(30, 0, 30, 20), W(30, 20, 0, 20), W(0, 20, 0, 10), W(0, 10, 30, 10)
            };
            var b = new RoomPolygon { Vertices = JobInputBuilder.BoundaryFromWalls(w) };
            Assert.Equal(600, b.Area, 6);
        }

        [Fact]
        public void Boundary_OfClosedWalls_KeepsALongDoubleLineWallOutside()
        {
            // The closed L with a 3 m screen wall drawn as a thin box standing out of its short side
            var w = new List<WallSegment2D>
            {
                W(0, 0, 16, 0), W(16, 0, 16, 8), W(16, 8, 8, 8), W(8, 8, 8, 16), W(8, 16, 0, 16), W(0, 16, 0, 0),
                W(16, 4, 19, 4), W(19, 4, 19, 4.4), W(19, 4.4, 16, 4.4)
            };
            Assert.Equal(192 + 3 * 0.4, new RoomPolygon { Vertices = JobInputBuilder.BoundaryFromWalls(w) }.Area, 6);
        }

        [Fact]
        public void Boundary_WithAWallStandingFreeOutside_IsNotTheHull()
        {
            // A fence 5 m off the short side of the L: the boundary reaches it, the notch stays outside
            var w = OpenLShape(0);
            w.Add(W(21, 1, 21, 7));
            var b = new RoomPolygon { Vertices = JobInputBuilder.BoundaryFromWalls(w) };
            Assert.False(b.ContainsPoint(new Vec2(12, 12)));
            Assert.True(b.ContainsPoint(new Vec2(1, 1)) && b.ContainsPoint(new Vec2(15, 1)) && b.ContainsPoint(new Vec2(1, 15)));
        }

        [Fact]
        public void BoundaryFromWallGroups_IsTheWallsOutline_OnTheirFloor_IgnoringOpenings()
        {
            var walls = new WallLineGroup { LineStyleName = "Concrete" };
            walls.Segments.AddRange(Rect(0, 0, 20, 10));
            // An "Open (No Wall)" line sticking out of the building doesn't widen the boundary
            var open = new WallLineGroup { LineStyleName = "Door", WallType = WallTypeCatalog.FindByKey("open") };
            open.Segments.Add(W(20, 5, 30, 5));

            RoomPolygon b = JobInputBuilder.BoundaryFromWallGroups(new[] { walls, open }, 31.2);
            Assert.Equal(200, b.Area, 6);
            Assert.Equal(31.2, b.FloorElevationM);
            Assert.Null(JobInputBuilder.BoundaryFromWallGroups(new[] { open }, 0));
        }

        [Theory]
        [InlineData(0.0, 3.0, 1.2, true)]     // a wall of the floor
        [InlineData(3.0, 6.0, 1.2, false)]    // the floor above
        [InlineData(-3.0, 0.0, 1.2, false)]   // the floor below
        [InlineData(0.0, 30.0, 16.2, true)]   // a curtain wall through every storey
        [InlineData(1.2, 3.0, 1.2, true)]     // starting right at the cut plane
        public void StandsAt_KeepsTheWallsTheCutPlanePassesThrough(double baseM, double topM, double cutM, bool expected)
        {
            Assert.Equal(expected, JobInputBuilder.StandsAt(baseM, topM, cutM));
        }

        [Fact]
        public void OpenArea_HasTheRoomsCutOut()
        {
            // 20 × 10 boundary, one closed 5 × 4 room in a corner, the rest open
            var walls = new List<WallSegment2D> { W(0, 4, 5, 4), W(5, 4, 5, 0), W(0, 0, 5, 0), W(0, 0, 0, 4) };
            var boundary = new RoomPolygon { Vertices = { new Vec2(0, 0), new Vec2(20, 0), new Vec2(20, 10), new Vec2(0, 10) } };
            var built = JobInputBuilder.BuildRoomsAndReceivers(new List<RoomPolygon> { boundary }, walls,
                new AnalysisSettings { GridSpacingM = 1, BoundaryOffsetM = 0.3, ReceiverHeightM = 1.2 });
            RoomPolygon open = built.Rooms.Single(r => r.Name.Contains("Open"));
            Assert.Equal(180, open.Area, 6);
            Assert.False(open.ContainsPoint(new Vec2(2, 2)));
            Assert.All(built.Receivers.Where(r => r.Position.X < 5 && r.Position.Y < 4),
                r => Assert.Equal(built.Rooms.FindIndex(x => !x.Name.Contains("Open")), r.RoomIndex));
        }

        [Fact]
        public void Receivers_KeepTheOffsetFromSlantedEdges()
        {
            // A triangle: its bounding box is far from the slanted edge
            var tri = new RoomPolygon { Vertices = { new Vec2(0, 0), new Vec2(20, 0), new Vec2(0, 20) } };
            var pts = ReceiverGrid.GenerateForPolygon(tri, new AnalysisSettings { GridSpacingM = 0.5, BoundaryOffsetM = 0.5, ReceiverHeightM = 1.2 });
            Assert.NotEmpty(pts);
            Assert.All(pts, p => Assert.True((20 - p.Position.X - p.Position.Y) / Math.Sqrt(2) >= 0.5 - 1e-9, p.Position.ToString()));
        }

        [Theory]
        [InlineData("A", "A", true)]
        [InlineData(" a ", "A", true)]
        [InlineData("A-line", "A", true)]
        [InlineData("Line B", "B", true)]
        [InlineData("3-A", "A", true)]
        [InlineData("3-A", "B", false)]
        [InlineData("12-b", "B", true)]
        [InlineData("KÕ-3-B", "B", true)]
        [InlineData("3A", "A", true)]
        [InlineData("Line 3-A", "A", true)]
        [InlineData("A-3-B", "B", false)]
        [InlineData("A-3-B", "A", true)]
        [InlineData("3-AB", "B", false)]
        [InlineData("3-", "A", false)]
        [InlineData("3", "A", false)]
        [InlineData("B", "A", false)]
        [InlineData("AB", "A", false)]
        [InlineData("Bar", "B", false)]
        [InlineData("", "A", false)]
        public void AbLineValues(string value, string line, bool expected) =>
            Assert.Equal(expected, JobInputBuilder.IsOnLine(value, line));

        [Fact]
        public void FreeStandingWallInsideARoom_DoesNotSplitIt()
        {
            var w = Rect(0, 0, 20, 10);
            w.Add(W(5, 5, 15, 5));   // touches nothing
            w.Add(W(0, 7, 4, 7));    // stub off the outer wall
            Assert.Equal(new[] { 200.0 }, Areas(RoomDetector.DetectRooms(w, 0)));
        }

        [Fact]
        public void LShapedRoomAtTheNotchOfTheBuilding_IsARoomOfItsOwn()
        {
            // An L-shaped room beside a 6 × 6 m one: the middle of its corners lies in the notch, outside the building
            var walls = Rect(-6, 0, 0, 6);
            walls.AddRange(new[] { W(0, 0, 8, 0), W(8, 0, 8, 2), W(8, 2, 2, 2), W(2, 2, 2, 6), W(2, 6, 0, 6) });
            var outline = new RoomPolygon { Vertices = JobInputBuilder.BoundaryFromWalls(walls) };
            Assert.Equal(60, outline.Area, 1);
            List<RoomPolygon> rooms = JobInputBuilder.BuildRooms(new[] { outline }, walls);
            Assert.Equal(new[] { 24.0, 36.0 }, Areas(rooms));
            Assert.DoesNotContain(rooms, r => r.Name.EndsWith("Open area"));
        }
    }
}
